using Locus.Models;
using Microsoft.Data.SqlClient;

namespace Locus.Services
{
    /// <summary>Kullanıcı, persona anketi ve favori işlemleri (SQL Server).</summary>
    public class UserRepository
    {
        private readonly LocusDb _db;

        public UserRepository(LocusDb db) => _db = db;

        public Task<AppUser?> FindByEmailAsync(string email) =>
            _db.RunAsync(async conn =>
            {
                using var cmd = new SqlCommand("SELECT * FROM Users WHERE Email = @Email", conn);
                cmd.Parameters.AddWithValue("@Email", email.Trim());
                return (await LocusDb.ReadAllAsync(cmd, Map)).FirstOrDefault();
            });

        public Task<AppUser?> GetByIdAsync(int userId) =>
            _db.RunAsync(async conn =>
            {
                using var cmd = new SqlCommand("SELECT * FROM Users WHERE UserId = @Id", conn);
                cmd.Parameters.AddWithValue("@Id", userId);
                return (await LocusDb.ReadAllAsync(cmd, Map)).FirstOrDefault();
            });

        public Task<int> CreateAsync(AppUser user) =>
            _db.RunAsync(async conn =>
            {
                using var cmd = new SqlCommand(@"
                    INSERT INTO Users (FullName, Email, PhoneNumber, PasswordHash, EmailConfirmed, EmailConfirmationToken)
                    OUTPUT INSERTED.UserId
                    VALUES (@FullName, @Email, @Phone, @Hash, 0, @Token);", conn);
                cmd.Parameters.AddWithValue("@FullName", user.FullName);
                cmd.Parameters.AddWithValue("@Email", user.Email);
                cmd.Parameters.AddWithValue("@Phone", (object?)user.PhoneNumber ?? DBNull.Value);
                cmd.Parameters.AddWithValue("@Hash", user.PasswordHash);
                cmd.Parameters.AddWithValue("@Token", (object?)user.EmailConfirmationToken ?? DBNull.Value);
                return Convert.ToInt32(await cmd.ExecuteScalarAsync());
            });

        /// <summary>Persona anketini kaydeder; hedef kampüs Users.TargetLocation/Lat/Lng kolonlarına da yazılır.</summary>
        public Task SaveQuizAsync(int userId, UserProfile profile)
        {
            profile = profile.Normalize();
            var target = profile.Target;
            return _db.RunAsync(async conn =>
            {
                using var cmd = new SqlCommand(@"
                    UPDATE Users SET QuizAnswersJson = @Json, TargetLocation = @Target, TargetLat = @Lat, TargetLng = @Lng
                    WHERE UserId = @Id;", conn);
                cmd.Parameters.AddWithValue("@Json", profile.ToJson());
                cmd.Parameters.AddWithValue("@Target", target.Name);
                cmd.Parameters.AddWithValue("@Lat", target.Lat);
                cmd.Parameters.AddWithValue("@Lng", target.Lng);
                cmd.Parameters.AddWithValue("@Id", userId);
                return await cmd.ExecuteNonQueryAsync();
            });
        }

        /// <summary>İlan verirken girilen iletişim telefonunu kullanıcı kaydına yazar.</summary>
        public Task UpdatePhoneAsync(int userId, string phone) =>
            _db.RunAsync(async conn =>
            {
                using var cmd = new SqlCommand("UPDATE Users SET PhoneNumber = @Phone WHERE UserId = @Id;", conn);
                cmd.Parameters.AddWithValue("@Phone", phone);
                cmd.Parameters.AddWithValue("@Id", userId);
                return await cmd.ExecuteNonQueryAsync();
            });

        /// <summary>Doğrulama bağlantısındaki belirteci kontrol eder ve e-postayı onaylar.</summary>
        public Task<bool> ConfirmEmailAsync(int userId, string token) =>
            _db.RunAsync(async conn =>
            {
                using var cmd = new SqlCommand(@"
                    UPDATE Users SET EmailConfirmed = 1, EmailConfirmationToken = NULL
                    WHERE UserId = @Id AND EmailConfirmationToken = @Token;", conn);
                cmd.Parameters.AddWithValue("@Id", userId);
                cmd.Parameters.AddWithValue("@Token", token);
                return await cmd.ExecuteNonQueryAsync() > 0;
            });

        public Task<HashSet<int>> GetFavoriteIdsAsync(int userId) =>
            _db.RunAsync(async conn =>
            {
                using var cmd = new SqlCommand("SELECT PropertyId FROM Favorites WHERE UserId = @Id", conn);
                cmd.Parameters.AddWithValue("@Id", userId);
                return (await LocusDb.ReadAllAsync(cmd, r => r.Get("PropertyId", 0))).ToHashSet();
            });

        /// <summary>Favoriye ekler / çıkarır. Dönüş: işlem sonrası favoride mi?</summary>
        public Task<bool> ToggleFavoriteAsync(int userId, int propertyId) =>
            _db.RunAsync(async conn =>
            {
                // UPDLOCK + HOLDLOCK: aynı anda gelen iki tıklama sırayla işlenir; ikinci INSERT birincil anahtara çarpmaz.
                using var cmd = new SqlCommand(@"
                    SET XACT_ABORT ON;
                    BEGIN TRANSACTION;
                    IF EXISTS (SELECT 1 FROM Favorites WITH (UPDLOCK, HOLDLOCK) WHERE UserId = @U AND PropertyId = @P)
                    BEGIN
                        DELETE FROM Favorites WHERE UserId = @U AND PropertyId = @P;
                        SELECT CAST(0 AS BIT);
                    END
                    ELSE
                    BEGIN
                        INSERT INTO Favorites (UserId, PropertyId) VALUES (@U, @P);
                        SELECT CAST(1 AS BIT);
                    END
                    COMMIT TRANSACTION;", conn);
                cmd.Parameters.AddWithValue("@U", userId);
                cmd.Parameters.AddWithValue("@P", propertyId);
                return (bool)(await cmd.ExecuteScalarAsync())!;
            });

        private static AppUser Map(LocusDb.Row r) => new()
        {
            UserId = r.Get("UserId", 0),
            FullName = r.Get("FullName", string.Empty),
            Email = r.Get("Email", string.Empty),
            PhoneNumber = r.Get<string?>("PhoneNumber", null),
            PasswordHash = r.Get("PasswordHash", string.Empty),
            TargetLocation = r.Get<string?>("TargetLocation", null),
            TargetLat = r.Get<double?>("TargetLat", null),
            TargetLng = r.Get<double?>("TargetLng", null),
            QuizAnswersJson = r.Get<string?>("QuizAnswersJson", null),
            EmailConfirmed = r.Get("EmailConfirmed", false),
            EmailConfirmationToken = r.Get<string?>("EmailConfirmationToken", null),
            CreatedAt = r.Get("CreatedAt", DateTime.MinValue)
        };
    }
}
