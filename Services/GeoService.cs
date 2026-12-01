using System.Globalization;
using System.Text.Json;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Options;

namespace Locus.Services
{
    /// <summary>appsettings.json → "Geo" bölümü.</summary>
    public class GeoOptions
    {
        /// <summary>Photon: OpenStreetMap tabanlı, ücretsiz, anahtarsız ve "yazarken ara" destekli yer arama servisi.</summary>
        public string PhotonUrl { get; set; } = "https://photon.komoot.io/api/";
        public string UserAgent { get; set; } = "Locus/1.0 (student project; contact: change-me@example.com)";
        /// <summary>İstanbul ve çevresi (minLon,minLat,maxLon,maxLat).</summary>
        public string BoundingBox { get; set; } = "27.95,40.75,29.95,41.60";
    }

    public record GeoPlace(string Name, string Detail, double Lat, double Lng, string Kind, string? District);

    /// <summary>
    /// Hedef konumu isimle bulma (ör. "Işık Üniversitesi Şile", "Kadıköy iskele", "Maslak 1453").
    /// Servisi yormamak için sonuçlar 1 gün önbellekte tutulur ve arama kutusu 350 ms beklemeli (debounce) çalışır.
    /// </summary>
    public class GeoService
    {
        private readonly HttpClient _http;
        private readonly IMemoryCache _cache;
        private readonly GeoOptions _options;
        private readonly ILogger<GeoService> _logger;

        public GeoService(HttpClient http, IMemoryCache cache, IOptions<GeoOptions> options, ILogger<GeoService> logger)
        {
            _http = http;
            _cache = cache;
            _options = options.Value;
            _logger = logger;
        }

        public async Task<IReadOnlyList<GeoPlace>?> SearchAsync(string query, CancellationToken ct = default)
        {
            query = query.Trim();
            if (query.Length < 2) return Array.Empty<GeoPlace>();
            if (query.Length > 100) query = query[..100];

            var key = "geo:" + VibeMap.Fold(query);
            if (_cache.TryGetValue(key, out IReadOnlyList<GeoPlace>? cached) && cached != null) return cached;

            // İstanbul merkezine doğru konum eğilimi + kutu sınırı
            var url = $"{_options.PhotonUrl}?q={Uri.EscapeDataString(query)}&limit=8&lat=41.02&lon=29.0&bbox={_options.BoundingBox}";
            try
            {
                using var res = await _http.GetAsync(url, ct);
                if (!res.IsSuccessStatusCode)
                {
                    _logger.LogWarning("Photon {Status} döndü.", (int)res.StatusCode);
                    return null;
                }
                await using var stream = await res.Content.ReadAsStreamAsync(ct);
                using var doc = await JsonDocument.ParseAsync(stream, cancellationToken: ct);
                var list = Parse(doc.RootElement);
                _cache.Set(key, list, TimeSpan.FromDays(1));
                return list;
            }
            catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or JsonException)
            {
                _logger.LogWarning(ex, "Yer araması başarısız: {Query}", query);
                return null;
            }
        }

        private static IReadOnlyList<GeoPlace> Parse(JsonElement root)
        {
            var list = new List<GeoPlace>();
            if (!root.TryGetProperty("features", out var features) || features.ValueKind != JsonValueKind.Array) return list;

            foreach (var f in features.EnumerateArray())
            {
                if (!f.TryGetProperty("geometry", out var g) || !g.TryGetProperty("coordinates", out var c) || c.GetArrayLength() < 2) continue;
                var lng = c[0].GetDouble();
                var lat = c[1].GetDouble();
                if (!f.TryGetProperty("properties", out var p)) continue;

                string? S(string n) => p.TryGetProperty(n, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
                var street = S("street");
                var name = S("name") ?? (street != null ? $"{street} {S("housenumber")}".Trim() : null);
                if (string.IsNullOrWhiteSpace(name)) continue;

                // Photon'da Türkiye için ilçe çoğunlukla "county" ya da "district"/"city" alanında gelir.
                var district = VibeMap.CanonicalDistrict(S("county")) ?? VibeMap.CanonicalDistrict(S("district"))
                               ?? VibeMap.CanonicalDistrict(S("city")) ?? VibeMap.CanonicalDistrict(S("locality"));
                var detailParts = new[] { S("district") ?? S("locality"), district ?? S("county"), S("city") }
                    .Where(x => !string.IsNullOrWhiteSpace(x) && x != name).Distinct().ToList();

                var kind = (S("osm_key"), S("osm_value")) switch
                {
                    ("amenity", "university" or "college" or "school") => "🎓",
                    ("building", "university") => "🎓",
                    ("railway", _) or ("public_transport", _) => "🚉",
                    ("amenity", "ferry_terminal") => "⛴️",
                    ("place", _) => "📍",
                    ("highway", _) => "🛣️",
                    ("amenity", "hospital") => "🏥",
                    ("office", _) or ("building", "office" or "commercial") => "🏢",
                    _ => "📌"
                };
                var item = new GeoPlace(name!, string.Join(", ", detailParts), Math.Round(lat, 6), Math.Round(lng, 6), kind, district);
                if (!list.Any(x => x.Name == item.Name && Math.Abs(x.Lat - item.Lat) < 0.002 && Math.Abs(x.Lng - item.Lng) < 0.002))
                    list.Add(item);
            }
            return list;
        }
    }
}
