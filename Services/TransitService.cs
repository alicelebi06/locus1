using System.Globalization;
using System.Text.Json;
using Locus.Models;
using Locus.Services.Gtfs;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Options;

namespace Locus.Services
{
    /// <summary>appsettings.json → "Transit" bölümü.</summary>
    public class TransitOptions
    {
        /// <summary>MOTIS 2 uyumlu rota sunucusu. Varsayılan: ücretsiz, açık kaynak Transitous.</summary>
        public string BaseUrl { get; set; } = "https://api.transitous.org";

        /// <summary>MOTIS rota uç noktası (sürümlü). Sunucu yeni bir sürüme geçerse buradan değiştirilir.</summary>
        public string PlanPath { get; set; } = "/api/v5/plan";

        /// <summary>
        /// Transitous kullanım koşulu: her istekte uygulama adı, sürüm ve iletişim bilgisi (e-posta / web adresi) içeren
        /// bir User-Agent gönderilmeli. Yalnızca ASCII karakter kullanın.
        /// </summary>
        public string UserAgent { get; set; } = "Locus/1.0 (student project; contact: change-me@example.com)";

        /// <summary>Aynı ilan → kampüs sorgusu bu süre boyunca önbellekten döner (servisi yormamak için).</summary>
        public int CacheMinutes { get; set; } = 30;

        public int TimeoutSeconds { get; set; } = 12;

        /// <summary>Transitous'u da sorgula (metro / vapur için ek kaynak). Yerel İETT verisi yoksa tek kaynak budur.</summary>
        public bool UseTransitous { get; set; } = true;

        /// <summary>Yerel rota motoru (İBB GTFS: İETT otobüs + metro + vapur).</summary>
        public GtfsOptions Gtfs { get; set; } = new();
    }

    public record TransitLeg(
        string Mode,          // WALK, BUS, SUBWAY, TRAM, FERRY, RAIL, ...
        bool IsTransit,
        string? Line,         // 139T, M2, Marmaray ...
        string? Color,        // "#RRGGBB" ya da null
        string? TextColor,
        string? Headsign,     // Hat yönü (ör. "Şile")
        string? Agency,
        string From,
        string To,
        DateTimeOffset Start,
        DateTimeOffset End,
        int Minutes,
        int Stops,            // Ara durak sayısı
        int? DistanceMeters,  // Yürüme bacakları için
        string? Polyline,     // Google encoded polyline (Transitous)
        int Precision,
        IReadOnlyList<double[]>? Points = null);   // Durak koordinatları (yerel motor)

    public record TransitItinerary(
        DateTimeOffset Start,
        DateTimeOffset End,
        int Minutes,
        int Transfers,
        int Boardings,
        decimal EstimatedFare,
        IReadOnlyList<TransitLeg> Legs,
        string Source = "Transitous");

    public record TransitPlan(DateTimeOffset DepartAt, IReadOnlyList<TransitItinerary> Itineraries, GtfsStatus? LocalStatus = null);

    /// <summary>
    /// Toplu taşıma rota alternatifleri (otobüs / metro / vapur / Marmaray …).
    /// Ücretsiz ve açık kaynak Transitous (MOTIS 2) API'sini sunucu tarafında çağırır, sonucu sadeleştirip önbelleğe alır.
    /// Tarayıcı Transitous'a doğrudan gitmez: User-Agent koşulu ve önbellek tek yerde yönetilir.
    /// </summary>
    public class TransitService
    {
        /// <summary>İstanbul 2016'dan beri sabit UTC+3 (yaz saati yok).</summary>
        public static readonly TimeSpan IstanbulOffset = TimeSpan.FromHours(3);

        private static readonly HashSet<string> StreetModes = new(StringComparer.OrdinalIgnoreCase)
        {
            "WALK", "BIKE", "RENTAL", "CAR", "HGV", "CAR_PARKING", "CAR_DROPOFF", "ODM", "RIDE_SHARING", "FLEX"
        };

        private readonly HttpClient _http;
        private readonly IMemoryCache _cache;
        private readonly TransitOptions _options;
        private readonly ILogger<TransitService> _logger;
        private readonly GtfsRouter _router;

        public TransitService(HttpClient http, IMemoryCache cache, IOptions<TransitOptions> options, ILogger<TransitService> logger, GtfsRouter router)
        {
            _http = http;
            _cache = cache;
            _options = options.Value;
            _logger = logger;
            _router = router;
        }

        public GtfsStatus LocalStatus => _router.Status;

        /// <summary>Hafta içi sabah dersine gidiş: bir sonraki iş günü 08:00 (İstanbul saati).</summary>
        public static DateTimeOffset NextWeekdayMorning(DateTimeOffset nowIstanbul)
        {
            var day = nowIstanbul.Date.AddDays(nowIstanbul.Hour >= 8 ? 1 : 0);
            while (day.DayOfWeek is DayOfWeek.Saturday or DayOfWeek.Sunday) day = day.AddDays(1);
            return new DateTimeOffset(day.AddHours(8), IstanbulOffset);
        }

        /// <summary>
        /// İlandan kampüse toplu taşıma alternatifleri. Servise ulaşılamazsa null döner (çağıran 503 verir).
        /// </summary>
        public async Task<TransitPlan?> PlanAsync(double fromLat, double fromLng, Campus target, bool weekdayMorning, CancellationToken ct = default)
        {
            var now = DateTimeOffset.UtcNow.ToOffset(IstanbulOffset);
            var departAt = weekdayMorning ? NextWeekdayMorning(now) : now;

            var mergedKey = FormattableString.Invariant($"transit-all:{CacheKey(fromLat, fromLng, target, weekdayMorning, departAt, now)}:{_router.Status.LoadedAt?.Ticks}");
            if (_cache.TryGetValue(mergedKey, out TransitPlan? mergedCached) && mergedCached != null) return mergedCached;

            // 1) Yerel motor: İETT otobüsleri dahil (veri yüklendiyse)
            var local = new List<TransitItinerary>();
            if (_router.IsReady)
            {
                try { local = _router.Plan(fromLat, fromLng, target.Lat, target.Lng, target.Name, departAt).ToList(); }
                catch (Exception ex) { _logger.LogError(ex, "Yerel rota motoru hata verdi."); }
            }

            // 2) Transitous (isteğe bağlı ek kaynak)
            TransitPlan? remote = null;
            if (_options.UseTransitous) remote = await PlanTransitousAsync(fromLat, fromLng, target, departAt, weekdayMorning, now, ct);

            if (local.Count == 0 && remote == null) return _router.IsReady ? new TransitPlan(departAt, local, _router.Status) : null;

            // Birleştir: aynı kalkış saati + aynı hat zinciri tekrarları ayıklanır, yerel sonuç önceliklidir.
            var merged = local.Concat(remote?.Itineraries ?? Array.Empty<TransitItinerary>())
                .GroupBy(i => $"{i.Start:HHmm}|{string.Join('>', i.Legs.Where(l => l.IsTransit).Select(l => VibeMap.Fold(l.Line)))}")
                .Select(g => g.First())
                .OrderBy(i => i.Minutes).ThenBy(i => i.Start)
                .Take(8)
                .ToList();
            var result = new TransitPlan(departAt, merged, _router.Status);
            _cache.Set(mergedKey, result, TimeSpan.FromMinutes(weekdayMorning ? Math.Max(1, _options.CacheMinutes) : 5));
            return result;
        }

        /// <summary>Önbellek anahtarı: başlangıç + hedef koordinatı (özel hedefler karışmasın) + zaman dilimi.</summary>
        private static string CacheKey(double fromLat, double fromLng, Campus target, bool weekdayMorning, DateTimeOffset departAt, DateTimeOffset now)
        {
            var bucket = weekdayMorning ? departAt.ToString("yyyyMMdd", CultureInfo.InvariantCulture) : $"now-{now.ToUnixTimeSeconds() / 600}";
            return FormattableString.Invariant($"{fromLat:F5},{fromLng:F5}>{target.Lat:F5},{target.Lng:F5}:{bucket}");
        }

        private async Task<TransitPlan?> PlanTransitousAsync(double fromLat, double fromLng, Campus target, DateTimeOffset departAt,
                                                             bool weekdayMorning, DateTimeOffset now, CancellationToken ct)
        {
            // "Şimdi" sorguları 10 dakikalık dilimlerde paylaşılır; sabah sorgusu gün bazında.
            var key = "transit:" + CacheKey(fromLat, fromLng, target, weekdayMorning, departAt, now);
            if (_cache.TryGetValue(key, out TransitPlan? cached) && cached != null) return cached;

            var url = FormattableString.Invariant(
                $"{_options.BaseUrl.TrimEnd('/')}/{_options.PlanPath.TrimStart('/')}?fromPlace={fromLat},{fromLng}&toPlace={target.Lat},{target.Lng}") +
                "&time=" + Uri.EscapeDataString(departAt.ToString("yyyy-MM-dd'T'HH:mm:sszzz", CultureInfo.InvariantCulture)) +
                "&numItineraries=6&detailedTransfers=false&language=tr";

            try
            {
                using var res = await _http.GetAsync(url, ct);
                if (!res.IsSuccessStatusCode)
                {
                    _logger.LogWarning("Transitous {Status} döndü: {Url}", (int)res.StatusCode, url);
                    return null;
                }

                await using var stream = await res.Content.ReadAsStreamAsync(ct);
                using var doc = await JsonDocument.ParseAsync(stream, cancellationToken: ct);
                var plan = new TransitPlan(departAt, Parse(doc.RootElement));

                _cache.Set(key, plan, TimeSpan.FromMinutes(Math.Max(1, _options.CacheMinutes)));
                return plan;
            }
            catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or JsonException)
            {
                _logger.LogWarning(ex, "Toplu taşıma rotası alınamadı ({Url}).", url);
                return null;
            }
        }

        // ------------------------------------------------------------ JSON → sade model
        private static List<TransitItinerary> Parse(JsonElement root)
        {
            var list = new List<TransitItinerary>();
            if (!root.TryGetProperty("itineraries", out var its) || its.ValueKind != JsonValueKind.Array) return list;

            foreach (var it in its.EnumerateArray())
            {
                if (!it.TryGetProperty("legs", out var legsEl) || legsEl.ValueKind != JsonValueKind.Array) continue;

                var legs = legsEl.EnumerateArray().Select(ParseLeg).Where(l => l != null).Select(l => l!).ToList();
                var boardings = legs.Count(l => l.IsTransit);
                if (boardings == 0) continue; // Sadece yürüme → toplu taşıma alternatifi değil

                var start = Time(it, "startTime") ?? legs[0].Start;
                var end = Time(it, "endTime") ?? legs[^1].End;
                var minutes = it.TryGetProperty("duration", out var d) && d.TryGetInt32(out var sec)
                    ? (int)Math.Round(sec / 60.0)
                    : (int)Math.Round((end - start).TotalMinutes);
                var transfers = it.TryGetProperty("transfers", out var t) && t.TryGetInt32(out var tr) ? tr : Math.Max(0, boardings - 1);

                list.Add(new TransitItinerary(start, end, minutes, transfers, boardings,
                    // Tahmini ücret: her binişte İstanbulkart tam bilet (aktarma indirimleri hariç).
                    boardings * LocusScoring.TransitFare, legs));
            }

            // Aynı hat zinciri ve kalkış saatine sahip tekrarları ayıkla, en hızlıdan yavaşa sırala.
            return list
                .GroupBy(i => $"{i.Start:HHmm}|{string.Join('>', i.Legs.Where(l => l.IsTransit).Select(l => l.Line))}")
                .Select(g => g.OrderBy(i => i.Minutes).First())
                .OrderBy(i => i.Minutes).ThenBy(i => i.Start)
                .ToList();
        }

        private static TransitLeg? ParseLeg(JsonElement leg)
        {
            var mode = Str(leg, "mode") ?? "WALK";
            var start = Time(leg, "startTime");
            var end = Time(leg, "endTime");
            if (start == null || end == null) return null;

            var isTransit = !StreetModes.Contains(mode);
            var seconds = leg.TryGetProperty("duration", out var d) && d.TryGetInt32(out var s) ? s : (int)(end.Value - start.Value).TotalSeconds;

            string? polyline = null;
            var precision = 6;
            if (leg.TryGetProperty("legGeometry", out var geo) && geo.ValueKind == JsonValueKind.Object)
            {
                polyline = Str(geo, "points");
                if (geo.TryGetProperty("precision", out var p) && p.TryGetInt32(out var pv)) precision = pv;
            }

            var stops = leg.TryGetProperty("intermediateStops", out var st) && st.ValueKind == JsonValueKind.Array ? st.GetArrayLength() : 0;
            int? distance = leg.TryGetProperty("distance", out var dist) && dist.ValueKind == JsonValueKind.Number ? (int)Math.Round(dist.GetDouble()) : null;

            return new TransitLeg(
                Mode: mode.ToUpperInvariant(),
                IsTransit: isTransit,
                Line: isTransit ? (Str(leg, "routeShortName") ?? Str(leg, "displayName")) : null,
                Color: Hex(Str(leg, "routeColor")),
                TextColor: Hex(Str(leg, "routeTextColor")),
                Headsign: Str(leg, "headsign"),
                Agency: Str(leg, "agencyName"),
                From: PlaceName(leg, "from"),
                To: PlaceName(leg, "to"),
                Start: start.Value,
                End: end.Value,
                Minutes: Math.Max(isTransit ? 1 : 0, (int)Math.Round(seconds / 60.0)),
                Stops: stops,
                DistanceMeters: isTransit ? null : distance,
                Polyline: polyline,
                Precision: precision);
        }

        private static string? Str(JsonElement el, string name) =>
            el.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(v.GetString())
                ? v.GetString()!.Trim()
                : null;

        private static DateTimeOffset? Time(JsonElement el, string name) =>
            Str(el, name) is { } s && DateTimeOffset.TryParse(s, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var t)
                ? t.ToOffset(IstanbulOffset)
                : null;

        private static string PlaceName(JsonElement leg, string name)
        {
            if (!leg.TryGetProperty(name, out var place) || place.ValueKind != JsonValueKind.Object) return "";
            var n = Str(place, "name") ?? "";
            // MOTIS koordinat noktalarına "START" / "END" adını verir.
            return n is "START" ? "Ev" : n is "END" ? "Kampüs" : n;
        }

        /// <summary>GTFS renkleri "#" olmadan gelir (ör. "E3051B").</summary>
        private static string? Hex(string? c) =>
            c is { Length: 6 } && c.All(Uri.IsHexDigit) ? "#" + c : null;
    }
}
