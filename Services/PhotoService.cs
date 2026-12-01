using Locus.Models;
using Microsoft.Data.SqlClient;

namespace Locus.Services
{
    /// <summary>appsettings.json → "Uploads" bölümü.</summary>
    public class UploadOptions
    {
        /// <summary>Yüklenen dosyaların kök klasörü (içerik köküne göre). /uploads adresinden sunulur.</summary>
        public string Root { get; set; } = "App_Data/uploads";
        public long MaxPhotoBytes { get; set; } = 8 * 1024 * 1024;
    }

    /// <summary>
    /// İlan fotoğrafları: dosya doğrulama (uzantı + dosya imzası), diske kaydetme, veritabanı kayıtları, kapak seçimi.
    /// Fotoğraflar tarayıcıda yüklemeden önce en fazla 1600 px JPEG'e sıkıştırılır; sunucu ayrıca boyut ve tür kontrolü yapar.
    /// </summary>
    public class PhotoService
    {
        private static readonly Dictionary<string, byte[][]> Signatures = new()
        {
            [".jpg"] = new[] { new byte[] { 0xFF, 0xD8, 0xFF } },
            [".png"] = new[] { new byte[] { 0x89, 0x50, 0x4E, 0x47 } },
            [".webp"] = new[] { new byte[] { 0x52, 0x49, 0x46, 0x46 } } // "RIFF" (+ "WEBP" 8. bayttan itibaren kontrol edilir)
        };

        private readonly LocusDb _db;
        private readonly UploadOptions _options;
        private readonly ILogger<PhotoService> _logger;

        public string RootPath { get; }

        public PhotoService(LocusDb db, IWebHostEnvironment env, Microsoft.Extensions.Options.IOptions<UploadOptions> options, ILogger<PhotoService> logger)
        {
            _db = db;
            _options = options.Value;
            _logger = logger;
            RootPath = Path.IsPathRooted(_options.Root) ? _options.Root : Path.Combine(env.ContentRootPath, _options.Root);
            Directory.CreateDirectory(Path.Combine(RootPath, "properties"));
        }

        private string PropertyDir(int propertyId) => Path.Combine(RootPath, "properties", propertyId.ToString());

        // ------------------------------------------------------------ Okuma
        public Task<List<PropertyPhoto>> GetForPropertyAsync(int propertyId) =>
            _db.RunAsync(async conn =>
            {
                using var cmd = new SqlCommand("SELECT * FROM PropertyPhotos WHERE PropertyId = @Id ORDER BY IsCover DESC, SortOrder, PhotoId", conn);
                cmd.Parameters.AddWithValue("@Id", propertyId);
                return await LocusDb.ReadAllAsync(cmd, Map);
            });

        /// <summary>Birden çok ilanın fotoğrafları (Keşfet listesi için tek sorgu).</summary>
        public async Task<Dictionary<int, List<PropertyPhoto>>> GetForPropertiesAsync(IReadOnlyCollection<int> ids)
        {
            if (ids.Count == 0) return new();
            var rows = await _db.RunAsync(async conn =>
            {
                // İlan sayısı küçük; tablo değerli parametre yerine ayrı parametreler kullanılır.
                var names = ids.Select((_, i) => "@P" + i).ToList();
                using var cmd = new SqlCommand($"SELECT * FROM PropertyPhotos WHERE PropertyId IN ({string.Join(",", names)}) ORDER BY PropertyId, IsCover DESC, SortOrder, PhotoId", conn);
                int k = 0;
                foreach (var id in ids) cmd.Parameters.AddWithValue(names[k++], id);
                return await LocusDb.ReadAllAsync(cmd, Map);
            });
            return rows.GroupBy(r => r.PropertyId).ToDictionary(g => g.Key, g => g.ToList());
        }

        // ------------------------------------------------------------ Doğrulama
        /// <summary>Dosya hatası varsa Türkçe mesaj, geçerliyse null döner.</summary>
        public string? Validate(IFormFile file)
        {
            if (file.Length == 0) return $"{file.FileName}: dosya boş.";
            if (file.Length > _options.MaxPhotoBytes) return $"{file.FileName}: dosya {_options.MaxPhotoBytes / 1024 / 1024} MB sınırını aşıyor.";
            var ext = NormalizeExtension(file.FileName, file.ContentType);
            if (ext == null) return $"{file.FileName}: yalnızca JPG, PNG veya WEBP yüklenebilir.";

            var head = new byte[12];
            using var s = file.OpenReadStream();
            var read = s.Read(head, 0, head.Length);
            var ok = Signatures[ext].Any(sig => read >= sig.Length && head.AsSpan(0, sig.Length).SequenceEqual(sig));
            if (ok && ext == ".webp") ok = read >= 12 && head[8] == 'W' && head[9] == 'E' && head[10] == 'B' && head[11] == 'P';
            return ok ? null : $"{file.FileName}: dosya içeriği bir görsel değil.";
        }

        private static string? NormalizeExtension(string fileName, string? contentType)
        {
            var ext = Path.GetExtension(fileName).ToLowerInvariant();
            if (ext is ".jpeg" or ".jpg" || contentType == "image/jpeg") return ".jpg";
            if (ext == ".png" || contentType == "image/png") return ".png";
            if (ext == ".webp" || contentType == "image/webp") return ".webp";
            return null;
        }

        // ------------------------------------------------------------ Yazma
        /// <summary>
        /// Fotoğraf düzenlemesini uygular: silinecekleri kaldırır, mevcutların etiket / sırasını günceller, yenileri kaydeder,
        /// kapağı belirler. Dönüş: kapak fotoğrafının adresi (yoksa null).
        /// </summary>
        public async Task<string?> ApplyAsync(int propertyId, PhotoEdit edit)
        {
            var existing = await GetForPropertyAsync(propertyId);

            // 1) Silinecekler
            foreach (var ph in existing.Where(e => edit.DeleteIds.Contains(e.PhotoId)).ToList())
            {
                await ExecAsync("DELETE FROM PropertyPhotos WHERE PhotoId = @Id AND PropertyId = @P", ("@Id", ph.PhotoId), ("@P", propertyId));
                TryDelete(Path.Combine(PropertyDir(propertyId), ph.FileName));
                existing.Remove(ph);
            }

            // 2) Mevcutların etiket / açıklama / sırası
            int order = 0;
            foreach (var (id, room, caption) in edit.Existing)
            {
                var ph = existing.FirstOrDefault(e => e.PhotoId == id);
                if (ph == null) continue;
                ph.RoomType = CleanRoom(room);
                ph.Caption = CleanCaption(caption);
                ph.SortOrder = order++;
                await ExecAsync("UPDATE PropertyPhotos SET RoomType = @R, Caption = @C, SortOrder = @S, IsCover = 0 WHERE PhotoId = @Id",
                    ("@R", ph.RoomType), ("@C", (object?)ph.Caption ?? DBNull.Value), ("@S", ph.SortOrder), ("@Id", ph.PhotoId));
            }

            // 3) Yeni dosyalar (en fazla MaxPhotos)
            var newIds = new List<int>();
            Directory.CreateDirectory(PropertyDir(propertyId));
            for (int i = 0; i < edit.NewFiles.Count; i++)
            {
                if (existing.Count + newIds.Count >= PropertyOptions.MaxPhotos) break;
                var file = edit.NewFiles[i];
                if (Validate(file) != null) { newIds.Add(0); continue; }

                var name = $"{Guid.NewGuid():N}{NormalizeExtension(file.FileName, file.ContentType)}";
                var path = Path.Combine(PropertyDir(propertyId), name);
                await using (var fs = new FileStream(path, FileMode.CreateNew))
                    await file.CopyToAsync(fs);

                var room = CleanRoom(i < edit.NewRooms.Count ? edit.NewRooms[i] : null);
                var caption = CleanCaption(i < edit.NewCaptions.Count ? edit.NewCaptions[i] : null);
                var id = await _db.RunAsync(async conn =>
                {
                    using var cmd = new SqlCommand(@"INSERT INTO PropertyPhotos (PropertyId, FileName, RoomType, Caption, SortOrder)
                                                     OUTPUT INSERTED.PhotoId VALUES (@P, @F, @R, @C, @S);", conn);
                    cmd.Parameters.AddWithValue("@P", propertyId);
                    cmd.Parameters.AddWithValue("@F", name);
                    cmd.Parameters.AddWithValue("@R", room);
                    cmd.Parameters.AddWithValue("@C", (object?)caption ?? DBNull.Value);
                    cmd.Parameters.AddWithValue("@S", order++);
                    return Convert.ToInt32(await cmd.ExecuteScalarAsync());
                });
                newIds.Add(id);
            }

            // 4) Kapak: "e:{PhotoId}" mevcut fotoğraf, "n:{sıra}" yeni yüklenen; geçersizse ilk fotoğraf.
            int? coverId = null;
            if (edit.CoverKey is { Length: > 2 } key && int.TryParse(key[2..], out var n))
            {
                if (key.StartsWith("e:") && existing.Any(e => e.PhotoId == n)) coverId = n;
                else if (key.StartsWith("n:") && n >= 0 && n < newIds.Count && newIds[n] > 0) coverId = newIds[n];
            }
            var all = await GetForPropertyAsync(propertyId);
            coverId ??= all.OrderBy(p => p.SortOrder).FirstOrDefault()?.PhotoId;
            await ExecAsync("UPDATE PropertyPhotos SET IsCover = 0 WHERE PropertyId = @P", ("@P", propertyId));
            if (coverId == null) return null;
            await ExecAsync("UPDATE PropertyPhotos SET IsCover = 1 WHERE PhotoId = @Id AND PropertyId = @P", ("@Id", coverId.Value), ("@P", propertyId));
            return all.First(p => p.PhotoId == coverId).Url;
        }

        /// <summary>İlan silinince klasörü temizler (satırlar ON DELETE CASCADE ile silinir).</summary>
        public void DeleteFolder(int propertyId)
        {
            try
            {
                var dir = PropertyDir(propertyId);
                if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true);
            }
            catch (IOException ex) { _logger.LogWarning(ex, "Fotoğraf klasörü silinemedi: {Id}", propertyId); }
        }

        private static string CleanRoom(string? room) =>
            room != null && PropertyOptions.PhotoRoomTypes.Contains(room) ? room : "Diğer";

        private static string? CleanCaption(string? caption)
        {
            if (string.IsNullOrWhiteSpace(caption)) return null;
            caption = caption.Trim();
            return caption.Length > 100 ? caption[..100] : caption;
        }

        private void TryDelete(string path)
        {
            try { if (File.Exists(path)) File.Delete(path); }
            catch (IOException ex) { _logger.LogWarning(ex, "Fotoğraf silinemedi: {Path}", path); }
        }

        private Task<int> ExecAsync(string sql, params (string Name, object Value)[] ps) =>
            _db.RunAsync(async conn =>
            {
                using var cmd = new SqlCommand(sql, conn);
                foreach (var (n, v) in ps) cmd.Parameters.AddWithValue(n, v);
                return await cmd.ExecuteNonQueryAsync();
            });

        private static PropertyPhoto Map(LocusDb.Row r) => new()
        {
            PhotoId = r.Get("PhotoId", 0),
            PropertyId = r.Get("PropertyId", 0),
            FileName = r.Get("FileName", string.Empty),
            RoomType = r.Get("RoomType", "Diğer"),
            Caption = r.Get<string?>("Caption", null),
            IsCover = r.Get("IsCover", false),
            SortOrder = r.Get("SortOrder", 0)
        };
    }

    /// <summary>Formdan gelen fotoğraf düzenlemesi.</summary>
    public class PhotoEdit
    {
        public List<IFormFile> NewFiles { get; init; } = new();
        public List<string?> NewRooms { get; init; } = new();
        public List<string?> NewCaptions { get; init; } = new();
        public List<(int Id, string? Room, string? Caption)> Existing { get; init; } = new();
        public HashSet<int> DeleteIds { get; init; } = new();
        public string? CoverKey { get; init; }
    }
}
