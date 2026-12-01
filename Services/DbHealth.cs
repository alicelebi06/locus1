using Microsoft.Data.SqlClient;

namespace Locus.Services
{
    /// <summary>
    /// Uygulama açılışında veritabanı şemasını kontrol eder ve eskiyse <b>veri silmeden</b> günceller
    /// (yeni kolonlar, fotoğraf tablosu, güncel stored procedure, uzatılmış yorum kolonu). Böylece LocusDb.sql'in
    /// eski bir sürümüyle kurulmuş veritabanında "İlanı Yayınla" gibi işlemler hata vermez.
    /// Güncelleme yapılamazsa (ör. yetki yok) sayfanın üstünde açık bir uyarı gösterilir.
    /// </summary>
    public class DbHealth : BackgroundService
    {
        private readonly LocusDb _db;
        private readonly ILogger<DbHealth> _logger;

        public DbHealth(LocusDb db, ILogger<DbHealth> logger)
        {
            _db = db;
            _logger = logger;
        }

        /// <summary>Şema sorunu varsa açıklaması; her şey yolundaysa null.</summary>
        public string? Problem { get; private set; }

        /// <summary>Sırayla çalışan, tekrar çalıştırılabilir (idempotent) güncelleme adımları. Her biri ayrı batch'tir.</summary>
        private static readonly (string Name, string Sql)[] Upgrades =
        {
            ("Properties.District", @"
                IF COL_LENGTH('dbo.Properties', 'District') IS NULL
                    ALTER TABLE dbo.Properties ADD District NVARCHAR(40) NOT NULL CONSTRAINT DF_Properties_District DEFAULT N'';"),
            ("Properties.Neighborhood", @"
                IF COL_LENGTH('dbo.Properties', 'Neighborhood') IS NULL
                    ALTER TABLE dbo.Properties ADD Neighborhood NVARCHAR(80) NULL;"),
            ("Properties.ToiletCount", @"
                IF COL_LENGTH('dbo.Properties', 'ToiletCount') IS NULL
                    ALTER TABLE dbo.Properties ADD ToiletCount INT NOT NULL CONSTRAINT DF_Properties_ToiletCount DEFAULT 1;"),
            ("İlçe / mahalle doldurma", @"
                UPDATE dbo.Properties SET
                    Neighborhood = COALESCE(Neighborhood, LTRIM(RTRIM(LEFT(Address, CHARINDEX(',', Address) - 1)))),
                    District = LTRIM(RTRIM(SUBSTRING(Address, CHARINDEX(',', Address) + 1, CHARINDEX('/', Address) - CHARINDEX(',', Address) - 1)))
                WHERE District = N'' AND Address LIKE N'%,%/%' AND CHARINDEX('/', Address) > CHARINDEX(',', Address);"),
            ("PropertyReviews.LandlordComment", @"
                IF COL_LENGTH('dbo.PropertyReviews', 'LandlordComment') IS NULL
                    ALTER TABLE dbo.PropertyReviews ADD LandlordComment NVARCHAR(1000) NULL;
                ELSE IF COL_LENGTH('dbo.PropertyReviews', 'LandlordComment') < 2000
                    ALTER TABLE dbo.PropertyReviews ALTER COLUMN LandlordComment NVARCHAR(1000) NULL;"),
            ("PropertyReviews.Comment varsayılanı", @"
                IF NOT EXISTS (SELECT 1 FROM sys.default_constraints WHERE parent_object_id = OBJECT_ID('dbo.PropertyReviews')
                               AND COL_NAME(parent_object_id, parent_column_id) = 'Comment')
                    ALTER TABLE dbo.PropertyReviews ADD CONSTRAINT DF_Reviews_Comment DEFAULT N'' FOR Comment;"),
            ("PropertyPhotos", @"
                IF OBJECT_ID('dbo.PropertyPhotos') IS NULL
                BEGIN
                    CREATE TABLE dbo.PropertyPhotos (
                        PhotoId INT PRIMARY KEY IDENTITY(1,1),
                        PropertyId INT NOT NULL CONSTRAINT FK_Photos_Properties FOREIGN KEY REFERENCES dbo.Properties(PropertyId) ON DELETE CASCADE,
                        FileName NVARCHAR(200) NOT NULL,
                        RoomType NVARCHAR(30) NOT NULL CONSTRAINT DF_Photos_RoomType DEFAULT N'Diğer',
                        Caption NVARCHAR(100) NULL,
                        IsCover BIT NOT NULL CONSTRAINT DF_Photos_IsCover DEFAULT 0,
                        SortOrder INT NOT NULL CONSTRAINT DF_Photos_Sort DEFAULT 0,
                        CreatedAt DATETIME NOT NULL CONSTRAINT DF_Photos_CreatedAt DEFAULT GETDATE());
                    CREATE INDEX IX_Photos_Property ON dbo.PropertyPhotos(PropertyId, SortOrder);
                    CREATE UNIQUE INDEX UX_Photos_Cover ON dbo.PropertyPhotos(PropertyId) WHERE IsCover = 1;
                END"),
            ("Users: tek hesap tipi", @"
                IF OBJECT_ID('dbo.CK_Users_LandlordPhone') IS NOT NULL
                    ALTER TABLE dbo.Users DROP CONSTRAINT CK_Users_LandlordPhone;"),
            ("sp_FilterProperties", @"
                CREATE OR ALTER PROCEDURE dbo.sp_FilterProperties
                    @MaxPrice DECIMAL(18,2) = NULL,
                    @RoomCount NVARCHAR(10) = NULL,
                    @District NVARCHAR(40) = NULL
                AS
                BEGIN
                    SET NOCOUNT ON;
                    SELECT p.*, u.FullName AS LandlordName
                    FROM Properties p
                    INNER JOIN Users u ON p.LandlordId = u.UserId
                    WHERE p.IsActive = 1
                      AND (@MaxPrice IS NULL OR p.RentPrice <= @MaxPrice)
                      AND (@RoomCount IS NULL OR p.RoomCount = @RoomCount)
                      AND (@District IS NULL OR p.District = @District);
                END"),
        };

        protected override async Task ExecuteAsync(CancellationToken stoppingToken)
        {
            try
            {
                var before = await FindMissingAsync(stoppingToken);
                if (before.Length == 0)
                {
                    _logger.LogInformation("Veritabanı şeması güncel.");
                    return;
                }

                _logger.LogWarning("Veritabanı şeması eski (eksik: {Missing}); veri silinmeden güncelleniyor…", before);
                foreach (var (name, sql) in Upgrades)
                {
                    try
                    {
                        await _db.RunAsync(async conn =>
                        {
                            using var cmd = new SqlCommand("SET QUOTED_IDENTIFIER ON; SET ANSI_NULLS ON;", conn);
                            await cmd.ExecuteNonQueryAsync(stoppingToken);
                            cmd.CommandText = sql;
                            return await cmd.ExecuteNonQueryAsync(stoppingToken);
                        });
                    }
                    catch (SqlException ex)
                    {
                        _logger.LogError(ex, "Şema güncelleme adımı başarısız: {Step} (SQL {Number})", name, ex.Number);
                    }
                }

                var after = await FindMissingAsync(stoppingToken);
                if (after.Length == 0)
                    _logger.LogInformation("Veritabanı şeması güncellendi; mevcut veriler korundu.");
                else
                {
                    Problem = "Veritabanı şeması bu sürümden eski ve otomatik güncellenemedi (eksik: " + after +
                              "). LocusDb.sql dosyasını SSMS'te yeniden çalıştırın.";
                    _logger.LogError("{Problem}", Problem);
                }
            }
            catch (SqlException ex)
            {
                _logger.LogWarning(ex, "Açılışta veritabanına bağlanılamadı (SQL {Number}). Bağlantı dizesini ve SQL Server servisini kontrol edin.", ex.Number);
            }
        }

        private Task<string> FindMissingAsync(CancellationToken ct) =>
            _db.RunAsync(async conn =>
            {
                using var cmd = new SqlCommand(@"
                    SELECT
                      CASE WHEN COL_LENGTH('dbo.Properties', 'District') IS NULL THEN N'Properties.District, ' ELSE N'' END +
                      CASE WHEN COL_LENGTH('dbo.Properties', 'Neighborhood') IS NULL THEN N'Properties.Neighborhood, ' ELSE N'' END +
                      CASE WHEN COL_LENGTH('dbo.Properties', 'ToiletCount') IS NULL THEN N'Properties.ToiletCount, ' ELSE N'' END +
                      CASE WHEN OBJECT_ID('dbo.PropertyPhotos') IS NULL THEN N'PropertyPhotos, ' ELSE N'' END +
                      CASE WHEN COALESCE(COL_LENGTH('dbo.PropertyReviews', 'LandlordComment'), 0) < 2000 THEN N'PropertyReviews.LandlordComment, ' ELSE N'' END +
                      CASE WHEN OBJECT_ID('dbo.CK_Users_LandlordPhone') IS NOT NULL THEN N'Users (eski rol kısıtı), ' ELSE N'' END +
                      CASE WHEN NOT EXISTS (SELECT 1 FROM sys.parameters WHERE object_id = OBJECT_ID('dbo.sp_FilterProperties') AND name = '@District')
                           THEN N'sp_FilterProperties(@District), ' ELSE N'' END;", conn);
                var s = (string)(await cmd.ExecuteScalarAsync(ct) ?? "");
                return s.Trim().TrimEnd(',');
            });
    }
}
