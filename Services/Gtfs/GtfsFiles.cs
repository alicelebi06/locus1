using System.Globalization;
using System.IO.Compression;
using System.Text;
using System.Text.Json;

namespace Locus.Services.Gtfs
{
    /// <summary>appsettings.json → "Transit:Gtfs" bölümü.</summary>
    public class GtfsOptions
    {
        /// <summary>Yerel rota motoru (İETT otobüs + metro + vapur). Kapatılırsa yalnızca Transitous kullanılır.</summary>
        public bool Enabled { get; set; } = true;

        /// <summary>GTFS dosyalarının klasörü (içerik köküne göre). Her veri seti kendi alt klasöründedir.</summary>
        public string Folder { get; set; } = "App_Data/gtfs";

        /// <summary>İBB Açık Veri Portalı (CKAN). Veri setleri buradan ücretsiz indirilir.</summary>
        public string CkanBaseUrl { get; set; } = "https://data.ibb.gov.tr";

        /// <summary>
        /// İndirilecek veri setleri. Boşsa varsayılanlar kullanılır. (Not: ayar bağlayıcısı dizilere ekleme yaptığı için
        /// varsayılan burada değil <see cref="EffectiveDatasets"/> içinde tutulur.)
        /// </summary>
        public string[] Datasets { get; set; } = Array.Empty<string>();

        /// <summary>İETT GTFS Verisi (otobüs, metrobüs) ve Toplu Ulaşım GTFS Verisi (metro, Marmaray, vapur, minibüs, dolmuş).</summary>
        public static readonly string[] DefaultDatasets = { "iett-gtfs-verisi", "public-transport-gtfs-data" };

        public IEnumerable<string> EffectiveDatasets =>
            (Datasets.Length > 0 ? Datasets : DefaultDatasets).Where(d => !string.IsNullOrWhiteSpace(d)).Select(d => d.Trim()).Distinct();

        /// <summary>Klasör boşsa ya da veri eskiyse uygulama açılışında otomatik indir.</summary>
        public bool AutoDownload { get; set; } = true;

        /// <summary>Bu kadar günden eski veri yeniden indirilir.</summary>
        public int RefreshDays { get; set; } = 14;
    }

    /// <summary>
    /// GTFS CSV okuyucu. İBB portalındaki dosyalar .csv/.txt, virgül ya da noktalı virgül ayraçlı, UTF-8 veya Windows-1254
    /// kodlamalı olabilir; hepsi otomatik algılanır. Büyük stop_times dosyaları satır satır (akış hâlinde) okunur.
    /// </summary>
    public static class GtfsCsv
    {
        static GtfsCsv() => Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);

        public static string? FindFile(string dir, string name)
        {
            foreach (var ext in new[] { ".txt", ".csv" })
            {
                var path = Path.Combine(dir, name + ext);
                if (File.Exists(path)) return path;
            }
            return null;
        }

        /// <summary>Dosyayı okur; her satır için başlık → sütun indeksini ve alanları verir.</summary>
        public static void Read(string path, Action<Func<string, int>, string[]> onRow)
        {
            using var reader = new StreamReader(path, DetectEncoding(path), detectEncodingFromByteOrderMarks: true, bufferSize: 1 << 16);
            var headerLine = reader.ReadLine();
            if (headerLine == null) return;
            var delimiter = headerLine.Count(c => c == ';') > headerLine.Count(c => c == ',') ? ';' : ',';
            var header = Split(headerLine, delimiter).Select(h => h.Trim().Trim('﻿').ToLowerInvariant()).ToArray();
            var index = header.Select((h, i) => (h, i)).GroupBy(x => x.h).ToDictionary(g => g.Key, g => g.First().i);
            int Col(string name) => index.TryGetValue(name, out var i) ? i : -1;

            string? line;
            while ((line = reader.ReadLine()) != null)
            {
                if (line.Length == 0) continue;
                onRow(Col, Split(line, delimiter));
            }
        }

        public static string Get(string[] row, int i) => i >= 0 && i < row.Length ? row[i].Trim() : string.Empty;

        /// <summary>"HH:MM:SS" (24 saati aşabilir) → saniye; boş / geçersizse -1.</summary>
        public static int ParseTime(string s)
        {
            if (string.IsNullOrWhiteSpace(s)) return -1;
            var parts = s.Trim().Split(':');
            if (parts.Length < 2) return -1;
            if (!int.TryParse(parts[0], out var h) || !int.TryParse(parts[1], out var m)) return -1;
            var sec = parts.Length > 2 && int.TryParse(parts[2], out var x) ? x : 0;
            return h * 3600 + m * 60 + sec;
        }

        public static double ParseDouble(string s) =>
            double.TryParse(s.Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out var v) ? v : double.NaN;

        public static DateOnly? ParseDate(string s)
        {
            s = s.Trim();
            if (DateOnly.TryParseExact(s, "yyyyMMdd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d)) return d;
            if (DateOnly.TryParseExact(s, new[] { "yyyy-MM-dd", "dd.MM.yyyy", "d.M.yyyy" }, CultureInfo.InvariantCulture, DateTimeStyles.None, out d)) return d;
            if (DateTime.TryParse(s, CultureInfo.InvariantCulture, DateTimeStyles.None, out var dt)) return DateOnly.FromDateTime(dt);
            return null;
        }

        private static string[] Split(string line, char delimiter)
        {
            if (line.IndexOf('"') < 0) return line.Split(delimiter);
            var result = new List<string>();
            var sb = new StringBuilder();
            bool quoted = false;
            for (int i = 0; i < line.Length; i++)
            {
                var c = line[i];
                if (quoted)
                {
                    if (c == '"' && i + 1 < line.Length && line[i + 1] == '"') { sb.Append('"'); i++; }
                    else if (c == '"') quoted = false;
                    else sb.Append(c);
                }
                else if (c == '"') quoted = true;
                else if (c == delimiter) { result.Add(sb.ToString()); sb.Clear(); }
                else sb.Append(c);
            }
            result.Add(sb.ToString());
            return result.ToArray();
        }

        /// <summary>İlk 256 KB geçerli UTF-8 değilse Türkçe Windows kod sayfası (1254) kabul edilir.</summary>
        internal static Encoding DetectEncoding(string path)
        {
            var buffer = new byte[256 * 1024];
            int read;
            using (var fs = File.OpenRead(path)) read = fs.Read(buffer, 0, buffer.Length);
            if (read == buffer.Length)
            {
                // Tampon sonunda yarım kalmış çok baytlı karakter yanlış alarm vermesin
                int k = read;
                while (k > 0 && (buffer[k - 1] & 0xC0) == 0x80) k--;
                if (k > 0 && buffer[k - 1] >= 0xC0) k--;
                read = k;
            }
            try
            {
                new UTF8Encoding(false, true).GetString(buffer, 0, read);
                return new UTF8Encoding(false);
            }
            catch (DecoderFallbackException)
            {
                return Encoding.GetEncoding(1254);
            }
        }
    }

    /// <summary>
    /// İBB Açık Veri Portalı'ndan (CKAN API) GTFS dosyalarını indirir. Portal dosyaları tek tek (stops, trips, stop_times …)
    /// yayımlar ve büyük dosyaları birden fazla parçaya bölebilir; parçalar birleştirilip "{ad}.txt" olarak kaydedilir.
    /// </summary>
    public class GtfsDownloader
    {
        private static readonly string[] Wanted = { "agency", "calendar", "calendar_dates", "routes", "trips", "stop_times", "stops", "frequencies" };

        private readonly HttpClient _http;
        private readonly ILogger<GtfsDownloader> _logger;

        public GtfsDownloader(HttpClient http, ILogger<GtfsDownloader> logger)
        {
            _http = http;
            _logger = logger;
        }

        public static bool IsComplete(string dir) =>
            new[] { "stops", "routes", "trips", "stop_times" }.All(n => GtfsCsv.FindFile(dir, n) != null);

        public static bool IsFresh(string dir, int refreshDays)
        {
            var stopTimes = GtfsCsv.FindFile(dir, "stop_times");
            return stopTimes != null && File.GetLastWriteTimeUtc(stopTimes) > DateTime.UtcNow.AddDays(-refreshDays);
        }

        public async Task<bool> DownloadAsync(string ckanBaseUrl, string dataset, string dir, CancellationToken ct)
        {
            var api = $"{ckanBaseUrl.TrimEnd('/')}/api/3/action/package_show?id={Uri.EscapeDataString(dataset)}";
            _logger.LogInformation("GTFS indiriliyor: {Dataset}", dataset);

            using var res = await _http.GetAsync(api, ct);
            if (!res.IsSuccessStatusCode)
            {
                _logger.LogWarning("CKAN {Status} döndü: {Dataset}", (int)res.StatusCode, dataset);
                return false;
            }
            using var doc = await JsonDocument.ParseAsync(await res.Content.ReadAsStreamAsync(ct), cancellationToken: ct);
            if (!doc.RootElement.TryGetProperty("result", out var result) || !result.TryGetProperty("resources", out var resources)) return false;

            var tmp = Path.Combine(dir, ".download");
            if (Directory.Exists(tmp)) Directory.Delete(tmp, true);
            Directory.CreateDirectory(tmp);

            var parts = new Dictionary<string, List<string>>();
            int n = 0;
            foreach (var r in resources.EnumerateArray())
            {
                var url = r.TryGetProperty("url", out var u) ? u.GetString() : null;
                var name = r.TryGetProperty("name", out var nm) ? nm.GetString() : null;
                var format = r.TryGetProperty("format", out var f) ? f.GetString()?.ToLowerInvariant() : null;
                if (string.IsNullOrEmpty(url)) continue;

                var file = Path.Combine(tmp, $"part{n++}");
                if (format == "zip" || url.EndsWith(".zip", StringComparison.OrdinalIgnoreCase))
                {
                    await DownloadFileAsync(url, file, ct);
                    using var zip = ZipFile.OpenRead(file);
                    foreach (var entry in zip.Entries)
                    {
                        var key = Normalize(Path.GetFileNameWithoutExtension(entry.Name));
                        if (!Wanted.Contains(key)) continue;
                        var target = Path.Combine(tmp, $"part{n++}");
                        entry.ExtractToFile(target, true);
                        Add(parts, key, target);
                    }
                    continue;
                }

                var keyName = Normalize(name ?? Path.GetFileNameWithoutExtension(new Uri(url).AbsolutePath));
                if (!Wanted.Contains(keyName)) keyName = Normalize(Path.GetFileNameWithoutExtension(new Uri(url).AbsolutePath));
                if (!Wanted.Contains(keyName)) continue;
                await DownloadFileAsync(url, file, ct);
                Add(parts, keyName, file);
            }

            if (!parts.ContainsKey("stop_times") || !parts.ContainsKey("stops") || !parts.ContainsKey("trips"))
            {
                _logger.LogWarning("{Dataset} veri setinde gerekli GTFS dosyaları bulunamadı.", dataset);
                return false;
            }

            // Parçaları birleştir: ilk parçanın başlığı korunur, sonrakilerin başlık satırı atlanır.
            foreach (var (key, files) in parts)
            {
                var target = Path.Combine(dir, key + ".txt");
                await using var output = new StreamWriter(target, false, new UTF8Encoding(false));
                bool first = true;
                foreach (var file in files)
                {
                    var tmpCopy = file;
                    var lines = File.ReadLines(tmpCopy, GtfsCsv.DetectEncoding(tmpCopy));
                    bool header = true;
                    foreach (var line in lines)
                    {
                        if (header) { header = false; if (!first) continue; }
                        await output.WriteLineAsync(line.TrimStart('﻿'));
                    }
                    first = false;
                }
            }
            // Eski kalmış ve bu sefer gelmeyen dosyaları (ör. frequencies) temizle
            foreach (var w in Wanted.Where(w => !parts.ContainsKey(w)))
            {
                var old = GtfsCsv.FindFile(dir, w);
                if (old != null) File.Delete(old);
            }
            Directory.Delete(tmp, true);
            _logger.LogInformation("GTFS indirildi: {Dataset} ({Files})", dataset, string.Join(", ", parts.Keys));
            return true;
        }

        private static void Add(Dictionary<string, List<string>> parts, string key, string file)
        {
            if (!parts.TryGetValue(key, out var list)) parts[key] = list = new List<string>();
            list.Add(file);
        }

        private static string Normalize(string? name)
        {
            var s = (name ?? "").Trim().ToLowerInvariant().Replace(" ", "_").Replace("-", "_");
            foreach (var ext in new[] { ".txt", ".csv" }) if (s.EndsWith(ext)) s = s[..^ext.Length];
            // "stop_times_1", "stop_times (2)" gibi parça adları
            foreach (var w in Wanted.OrderByDescending(x => x.Length))
                if (s == w || s.StartsWith(w + "_") || s.StartsWith(w + "(")) return w;
            return s;
        }

        private async Task DownloadFileAsync(string url, string path, CancellationToken ct)
        {
            using var res = await _http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, ct);
            res.EnsureSuccessStatusCode();
            await using var fs = File.Create(path);
            await res.Content.CopyToAsync(fs, ct);
        }

    }
}
