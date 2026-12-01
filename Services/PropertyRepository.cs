using System.Data;
using Locus.Models;
using Microsoft.Data.SqlClient;

namespace Locus.Services
{
    /// <summary>
    /// İlan veri erişimi (SQL Server). Ekleme, listeleme, güncelleme, yayından kaldırma ve silme işlemleri.
    /// </summary>
    public class PropertyRepository
    {
        private const string SelectWithLandlord =
            "SELECT p.*, u.FullName AS LandlordName FROM Properties p LEFT JOIN Users u ON p.LandlordId = u.UserId";

        private readonly LocusDb _db;

        public PropertyRepository(LocusDb db) => _db = db;

        /// <summary>Keşfet filtresi: aktif ilanlar, isteğe bağlı azami kira, oda sayısı ve ilçe (sp_FilterProperties).</summary>
        public Task<List<Property>> GetAsync(decimal? maxPrice, string? roomCount, string? district = null) =>
            _db.RunAsync(async conn =>
            {
                using var cmd = new SqlCommand("sp_FilterProperties", conn) { CommandType = CommandType.StoredProcedure };
                cmd.Parameters.AddWithValue("@MaxPrice", (object?)maxPrice ?? DBNull.Value);
                cmd.Parameters.AddWithValue("@RoomCount", (object?)roomCount ?? DBNull.Value);
                cmd.Parameters.AddWithValue("@District", (object?)district ?? DBNull.Value);
                return await LocusDb.ReadAllAsync(cmd, Map);
            });

        /// <summary>Verilen kimliklerdeki ilanlar (favoriler listesi için).</summary>
        public async Task<List<Property>> GetByIdsAsync(IEnumerable<int> ids)
        {
            var list = ids.Distinct().ToList();
            if (list.Count == 0) return new List<Property>();
            return await _db.RunAsync(async conn =>
            {
                var names = list.Select((_, i) => "@P" + i).ToList();
                using var cmd = new SqlCommand($"{SelectWithLandlord} WHERE p.PropertyId IN ({string.Join(",", names)}) ORDER BY p.CreatedAt DESC", conn);
                for (int i = 0; i < list.Count; i++) cmd.Parameters.AddWithValue(names[i], list[i]);
                return await LocusDb.ReadAllAsync(cmd, Map);
            });
        }

        /// <summary>İlanın kapak fotoğrafı adresini (kartlarda gösterilen) günceller.</summary>
        public Task SetImageUrlAsync(int propertyId, string? url) =>
            _db.RunAsync(async conn =>
            {
                using var cmd = new SqlCommand("UPDATE Properties SET ImageUrl = @Url WHERE PropertyId = @Id;", conn);
                cmd.Parameters.AddWithValue("@Url", (object?)url ?? DBNull.Value);
                cmd.Parameters.AddWithValue("@Id", propertyId);
                return await cmd.ExecuteNonQueryAsync();
            });

        public Task<Property?> GetByIdAsync(int id) =>
            _db.RunAsync(async conn =>
            {
                using var cmd = new SqlCommand(SelectWithLandlord + " WHERE p.PropertyId = @Id", conn);
                cmd.Parameters.AddWithValue("@Id", id);
                return (await LocusDb.ReadAllAsync(cmd, Map)).FirstOrDefault();
            });

        /// <summary>Ev sahibinin aktif ve yayından kaldırılmış tüm ilanları, en yeni önce.</summary>
        public Task<List<Property>> GetByLandlordAsync(int landlordId) =>
            _db.RunAsync(async conn =>
            {
                using var cmd = new SqlCommand(SelectWithLandlord + " WHERE p.LandlordId = @Id ORDER BY p.CreatedAt DESC", conn);
                cmd.Parameters.AddWithValue("@Id", landlordId);
                return await LocusDb.ReadAllAsync(cmd, Map);
            });

        /// <summary>Yeni ilan ekler; İlan No veritabanı dizisinden otomatik atanır. Dönüş: (PropertyId, ListingNumber).</summary>
        public Task<(int Id, long ListingNumber)> AddAsync(Property p)
        {
            var columns = WritableColumns(p).ToList();
            return _db.RunAsync(async conn =>
            {
                var sql = $@"INSERT INTO Properties (LandlordId, {string.Join(", ", columns.Select(c => c.Column))})
                             OUTPUT INSERTED.PropertyId, INSERTED.ListingNumber
                             VALUES (@LandlordId, {string.Join(", ", columns.Select(c => "@" + c.Column))});";
                using var cmd = new SqlCommand(sql, conn);
                cmd.Parameters.AddWithValue("@LandlordId", p.LandlordId);
                foreach (var (column, value) in columns) cmd.Parameters.AddWithValue("@" + column, value ?? DBNull.Value);

                await using var reader = await cmd.ExecuteReaderAsync();
                await reader.ReadAsync();
                return (reader.GetInt32(0), reader.GetInt64(1));
            });
        }

        /// <summary>İlanı günceller. Yalnızca ilanın sahibi güncelleyebilir; dönüş: güncellendi mi?</summary>
        public Task<bool> UpdateAsync(Property p)
        {
            var columns = WritableColumns(p).ToList();
            return _db.RunAsync(async conn =>
            {
                var sql = $@"UPDATE Properties SET {string.Join(", ", columns.Select(c => $"{c.Column} = @{c.Column}"))}
                             WHERE PropertyId = @PropertyId AND LandlordId = @LandlordId;";
                using var cmd = new SqlCommand(sql, conn);
                cmd.Parameters.AddWithValue("@PropertyId", p.PropertyId);
                cmd.Parameters.AddWithValue("@LandlordId", p.LandlordId);
                foreach (var (column, value) in columns) cmd.Parameters.AddWithValue("@" + column, value ?? DBNull.Value);
                return await cmd.ExecuteNonQueryAsync() > 0;
            });
        }

        /// <summary>İlanı yayına alır / yayından kaldırır (IsActive). Yalnızca ilanın sahibi.</summary>
        public Task<bool> SetActiveAsync(int propertyId, int landlordId, bool isActive) =>
            _db.RunAsync(async conn =>
            {
                using var cmd = new SqlCommand(
                    "UPDATE Properties SET IsActive = @Active WHERE PropertyId = @Id AND LandlordId = @LandlordId;", conn);
                cmd.Parameters.AddWithValue("@Active", isActive);
                cmd.Parameters.AddWithValue("@Id", propertyId);
                cmd.Parameters.AddWithValue("@LandlordId", landlordId);
                return await cmd.ExecuteNonQueryAsync() > 0;
            });

        /// <summary>
        /// İlanı kalıcı olarak siler (favoriler ON DELETE CASCADE ile silinir). Kiracı yorumu olan ilanlar,
        /// ev sahibinin güven puanı korunsun diye silinmez; bu durumda <see cref="DeleteResult.HasReviews"/> döner.
        /// </summary>
        public Task<DeleteResult> DeleteAsync(int propertyId, int landlordId) =>
            _db.RunAsync(async conn =>
            {
                using var cmd = new SqlCommand(@"
                    IF NOT EXISTS (SELECT 1 FROM Properties WHERE PropertyId = @Id AND LandlordId = @LandlordId)
                        SELECT 0;
                    ELSE IF EXISTS (SELECT 1 FROM PropertyReviews WHERE PropertyId = @Id)
                        SELECT 2;
                    ELSE
                    BEGIN
                        DELETE FROM Properties WHERE PropertyId = @Id AND LandlordId = @LandlordId;
                        SELECT 1;
                    END", conn);
                cmd.Parameters.AddWithValue("@Id", propertyId);
                cmd.Parameters.AddWithValue("@LandlordId", landlordId);
                return (DeleteResult)Convert.ToInt32(await cmd.ExecuteScalarAsync());
            });

        /// <summary>INSERT / UPDATE'te yazılan kolonlar (Identity, LandlordId, ListingNumber, IsActive ve CreatedAt hariç).</summary>
        private static IEnumerable<(string Column, object? Value)> WritableColumns(Property p)
        {
            yield return (nameof(p.Title), p.Title);
            yield return (nameof(p.Description), p.Description);
            yield return (nameof(p.Address), p.Address);
            yield return (nameof(p.District), p.District);
            yield return (nameof(p.Neighborhood), p.Neighborhood);
            yield return (nameof(p.RentPrice), p.RentPrice);
            yield return (nameof(p.Deposit), p.Deposit);
            yield return (nameof(p.Dues), p.Dues);
            yield return (nameof(p.EstimatedUtilities), p.EstimatedUtilities);
            yield return (nameof(p.RoomCount), p.RoomCount);
            yield return (nameof(p.GrossSquareMeters), p.GrossSquareMeters);
            yield return (nameof(p.NetSquareMeters), p.NetSquareMeters);
            yield return (nameof(p.Latitude), p.Latitude);
            yield return (nameof(p.Longitude), p.Longitude);
            yield return (nameof(p.Facade), p.Facade);
            yield return (nameof(p.QuietScore), p.QuietScore);
            yield return (nameof(p.SocialScore), p.SocialScore);
            yield return (nameof(p.TransitScore), p.TransitScore);
            yield return (nameof(p.ImageUrl), p.ImageUrl);
            yield return (nameof(p.BuildingAge), p.BuildingAge);
            yield return (nameof(p.TotalFloors), p.TotalFloors);
            yield return (nameof(p.FloorNumber), p.FloorNumber);
            yield return (nameof(p.HeatingType), p.HeatingType);
            yield return (nameof(p.BathroomCount), p.BathroomCount);
            yield return (nameof(p.ToiletCount), p.ToiletCount);
            yield return (nameof(p.KitchenType), p.KitchenType);
            yield return (nameof(p.HasBalcony), p.HasBalcony);
            yield return (nameof(p.HasElevator), p.HasElevator);
            yield return (nameof(p.ParkingType), p.ParkingType);
            yield return (nameof(p.IsFurnished), p.IsFurnished);
            yield return (nameof(p.HasFiberInternet), p.HasFiberInternet);
            yield return (nameof(p.UsageStatus), p.UsageStatus);
            yield return (nameof(p.IsInComplex), p.IsInComplex);
            yield return (nameof(p.ComplexName), p.ComplexName);
            yield return (nameof(p.EnergyRating), p.EnergyRating);
            yield return (nameof(p.DeedStatus), p.DeedStatus);
            yield return (nameof(p.IsSubletAllowed), p.IsSubletAllowed);
        }

        private static Property Map(LocusDb.Row r) => new()
        {
            PropertyId = r.Get("PropertyId", 0),
            ListingNumber = r.Get("ListingNumber", 0L),
            LandlordId = r.Get("LandlordId", 0),
            Title = r.Get("Title", string.Empty),
            Description = r.Get("Description", string.Empty),
            Address = r.Get<string?>("Address", null),
            District = r.Get("District", string.Empty),
            Neighborhood = r.Get<string?>("Neighborhood", null),
            RentPrice = r.Get("RentPrice", 0m),
            Deposit = r.Get("Deposit", 0m),
            Dues = r.Get("Dues", 0m),
            EstimatedUtilities = r.Get("EstimatedUtilities", LocusScoring.DefaultUtilities),
            RoomCount = r.Get("RoomCount", string.Empty),
            GrossSquareMeters = r.Get("GrossSquareMeters", 0),
            NetSquareMeters = r.Get("NetSquareMeters", 0),
            Latitude = r.Get("Latitude", 0d),
            Longitude = r.Get("Longitude", 0d),
            Facade = r.Get("Facade", "South"),
            QuietScore = r.Get("QuietScore", 5),
            SocialScore = r.Get("SocialScore", 5),
            TransitScore = r.Get("TransitScore", 5),
            ImageUrl = r.Get<string?>("ImageUrl", null),
            BuildingAge = r.Get("BuildingAge", "0"),
            TotalFloors = r.Get("TotalFloors", 0),
            FloorNumber = r.Get("FloorNumber", 0),
            HeatingType = r.Get("HeatingType", "Kombi (Doğalgaz)"),
            BathroomCount = r.Get("BathroomCount", 1),
            ToiletCount = r.Get("ToiletCount", 1),
            KitchenType = r.Get("KitchenType", "Kapalı"),
            HasBalcony = r.Get("HasBalcony", false),
            HasElevator = r.Get("HasElevator", false),
            ParkingType = r.Get("ParkingType", ParkingTypes.None),
            IsFurnished = r.Get("IsFurnished", false),
            HasFiberInternet = r.Get("HasFiberInternet", false),
            UsageStatus = r.Get("UsageStatus", "Boş"),
            IsInComplex = r.Get("IsInComplex", false),
            ComplexName = r.Get<string?>("ComplexName", null),
            EnergyRating = r.Get<string?>("EnergyRating", null),
            DeedStatus = r.Get<string?>("DeedStatus", null),
            IsSubletAllowed = r.Get("IsSubletAllowed", false),
            IsActive = r.Get("IsActive", true),
            CreatedAt = r.Get("CreatedAt", DateTime.MinValue),
            LandlordName = r.Get<string?>("LandlordName", null)
        };
    }

    public enum DeleteResult
    {
        NotFound = 0,
        Deleted = 1,
        HasReviews = 2
    }
}
