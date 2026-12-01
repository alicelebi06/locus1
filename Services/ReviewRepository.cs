using Locus.Models;
using Microsoft.Data.SqlClient;

namespace Locus.Services
{
    /// <summary>Önceki kiracı yorumları (PropertyReviews) — ekleme, listeleme ve silme.</summary>
    public class ReviewRepository
    {
        private const string SelectJoined = @"
            SELECT r.*, u.FullName AS ReviewerName, p.Title AS PropertyTitle
            FROM PropertyReviews r
            JOIN Users u ON u.UserId = r.UserId
            JOIN Properties p ON p.PropertyId = r.PropertyId";

        private readonly LocusDb _db;

        public ReviewRepository(LocusDb db) => _db = db;

        public Task<List<PropertyReview>> GetForPropertyAsync(int propertyId) => QueryAsync("r.PropertyId = @Id", propertyId);

        public Task<List<PropertyReview>> GetForLandlordAsync(int landlordId) => QueryAsync("r.LandlordId = @Id", landlordId);

        /// <summary>Tüm ev sahiplerinin yorum özetleri (ilan kartlarındaki ⭐ puanı için).</summary>
        public async Task<Dictionary<int, ReviewSummary>> GetLandlordSummariesAsync()
        {
            var reviews = await _db.RunAsync(async conn =>
            {
                using var cmd = new SqlCommand("SELECT * FROM PropertyReviews", conn);
                return await LocusDb.ReadAllAsync(cmd, Map);
            });
            return reviews.GroupBy(r => r.LandlordId).ToDictionary(g => g.Key, g => ReviewSummary.From(g.ToList()));
        }

        public Task<bool> HasReviewedAsync(int userId, int propertyId) =>
            _db.RunAsync(async conn =>
            {
                using var cmd = new SqlCommand("SELECT COUNT(*) FROM PropertyReviews WHERE UserId = @U AND PropertyId = @P", conn);
                cmd.Parameters.AddWithValue("@U", userId);
                cmd.Parameters.AddWithValue("@P", propertyId);
                return Convert.ToInt32(await cmd.ExecuteScalarAsync()) > 0;
            });

        /// <summary>Yeni yorum ekler. Dönüş: (ReviewId, CreatedAt).</summary>
        public Task<(int Id, DateTime CreatedAt)> AddAsync(PropertyReview review) =>
            _db.RunAsync(async conn =>
            {
                using var cmd = new SqlCommand(@"
                    INSERT INTO PropertyReviews (PropertyId, UserId, LandlordId, Rating, HeatingRating, LandlordRating, CleanlinessRating, Comment, LandlordComment)
                    OUTPUT INSERTED.ReviewId, INSERTED.CreatedAt
                    VALUES (@PropertyId, @UserId, @LandlordId, @Rating, @Heating, @Landlord, @Cleanliness, @Comment, @LandlordComment);", conn);
                cmd.Parameters.AddWithValue("@PropertyId", review.PropertyId);
                cmd.Parameters.AddWithValue("@UserId", review.UserId);
                cmd.Parameters.AddWithValue("@LandlordId", review.LandlordId);
                cmd.Parameters.AddWithValue("@Rating", review.Rating);
                cmd.Parameters.AddWithValue("@Heating", review.HeatingRating);
                cmd.Parameters.AddWithValue("@Landlord", review.LandlordRating);
                cmd.Parameters.AddWithValue("@Cleanliness", review.CleanlinessRating);
                cmd.Parameters.AddWithValue("@Comment", review.Comment);
                cmd.Parameters.AddWithValue("@LandlordComment", (object?)review.LandlordComment ?? DBNull.Value);

                await using var reader = await cmd.ExecuteReaderAsync();
                await reader.ReadAsync();
                return (reader.GetInt32(0), reader.GetDateTime(1));
            });

        /// <summary>Kiracı yalnızca kendi yorumunu silebilir. Dönüş: silindi mi?</summary>
        public Task<bool> DeleteAsync(int reviewId, int userId) =>
            _db.RunAsync(async conn =>
            {
                using var cmd = new SqlCommand("DELETE FROM PropertyReviews WHERE ReviewId = @Id AND UserId = @U;", conn);
                cmd.Parameters.AddWithValue("@Id", reviewId);
                cmd.Parameters.AddWithValue("@U", userId);
                return await cmd.ExecuteNonQueryAsync() > 0;
            });

        private Task<List<PropertyReview>> QueryAsync(string where, int id) =>
            _db.RunAsync(async conn =>
            {
                using var cmd = new SqlCommand($"{SelectJoined} WHERE {where} ORDER BY r.CreatedAt DESC", conn);
                cmd.Parameters.AddWithValue("@Id", id);
                return await LocusDb.ReadAllAsync(cmd, Map);
            });

        private static PropertyReview Map(LocusDb.Row r) => new()
        {
            ReviewId = r.Get("ReviewId", 0),
            PropertyId = r.Get("PropertyId", 0),
            UserId = r.Get("UserId", 0),
            LandlordId = r.Get("LandlordId", 0),
            Rating = r.Get("Rating", 0),
            HeatingRating = r.Get("HeatingRating", 0),
            LandlordRating = r.Get("LandlordRating", 0),
            CleanlinessRating = r.Get("CleanlinessRating", 0),
            Comment = r.Get("Comment", string.Empty),
            LandlordComment = r.Get<string?>("LandlordComment", null),
            CreatedAt = r.Get("CreatedAt", DateTime.MinValue),
            ReviewerName = r.Get<string?>("ReviewerName", null),
            PropertyTitle = r.Get<string?>("PropertyTitle", null)
        };
    }
}
