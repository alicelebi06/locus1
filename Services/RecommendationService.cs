using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Locus.Models;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Options;

namespace Locus.Services
{
    /// <summary>appsettings.json → "Ai" bölümü.</summary>
    public class AiOptions
    {
        /// <summary>
        /// İsteğe bağlı Google Gemini API anahtarı (Google AI Studio'dan ücretsiz alınır). Faturalandırma hesabı bağlı olmayan
        /// bir projenin anahtarı ücretsiz katmanda kalır, ücret çıkmaz. Boşsa yalnızca yerleşik kural tabanlı motor çalışır.
        /// </summary>
        public string? GeminiApiKey { get; set; }
        public string GeminiModel { get; set; } = "gemini-flash-latest";
        public int CacheMinutes { get; set; } = 60;
        public int TimeoutSeconds { get; set; } = 20;
        public bool Enabled => !string.IsNullOrWhiteSpace(GeminiApiKey);
    }

    public record RecommendationPick(int PropertyId, string Title, string Headline, IReadOnlyList<string> Reasons, string? Caution, int Score);

    public record RecommendationResult(string Source, string Summary, IReadOnlyList<RecommendationPick> Picks);

    /// <summary>
    /// "Sana Özel Öneriler": karakter analizindeki kriterlere (sessiz / sosyal / sadece barınma, gece kuşu / erkenci,
    /// ulaşım tercihi, ışık hassasiyeti) ve semt karakter haritasına göre bulunan ilanlardan en uygun 3'ünü seçer, gerekçelendirir.
    /// </summary>
    public class RecommendationService
    {
        private readonly HttpClient _http;
        private readonly IMemoryCache _cache;
        private readonly AiOptions _options;
        private readonly ILogger<RecommendationService> _logger;
        private static readonly CultureInfo Tr = new("tr-TR");

        public RecommendationService(HttpClient http, IMemoryCache cache, IOptions<AiOptions> options, ILogger<RecommendationService> logger)
        {
            _http = http;
            _cache = cache;
            _options = options.Value;
            _logger = logger;
        }

        public bool AiEnabled => _options.Enabled;

        // ------------------------------------------------------------ Kural tabanlı motor (her zaman, ücretsiz)
        /// <summary><paramref name="properties"/> LocusScoring.Enrich ile zenginleştirilmiş olmalıdır.</summary>
        public RecommendationResult Recommend(IReadOnlyList<Property> properties, UserProfile profile, int count = 3)
        {
            if (properties.Count == 0)
                return new RecommendationResult("rules", "Kriterlerine uyan ilan bulunamadı; filtreleri gevşetmeyi dene.", Array.Empty<RecommendationPick>());

            var ranked = Rank(properties, profile);
            var picks = new List<RecommendationPick>();
            var usedAreas = new HashSet<string>();

            // Çeşitlilik: mümkünse aynı semtten iki öneri verme.
            foreach (var (p, score) in ranked)
            {
                if (picks.Count >= count) break;
                if (usedAreas.Contains(p.VibeArea ?? "") && ranked.Count > count * 2) continue;
                usedAreas.Add(p.VibeArea ?? "");
                picks.Add(BuildPick(p, score, profile, properties));
            }
            foreach (var (p, score) in ranked)
            {
                if (picks.Count >= count) break;
                if (picks.All(x => x.PropertyId != p.PropertyId)) picks.Add(BuildPick(p, score, profile, properties));
            }

            return new RecommendationResult("rules", Summarize(profile, properties.Count), picks);
        }

        private static List<(Property P, int Score)> Rank(IReadOnlyList<Property> properties, UserProfile profile)
        {
            var costs = properties.Select(p => p.TotalMonthlyCost).OrderBy(c => c).ToList();
            var median = costs[costs.Count / 2];

            return properties.Select(p =>
            {
                double s = p.MatchScore;
                // Toplam maliyet: medyanın altındaysa artı; "sadece barınma" profilinde daha ağırlıklı
                var costRatio = median > 0 ? (double)(p.TotalMonthlyCost / median) : 1;
                s += (1 - costRatio) * (profile.Lifestyle == Lifestyles.Shelter ? 30 : 12);
                // Ev sahibi güveni
                if (p.LandlordRating is { } r && p.LandlordReviewCount > 0) s += (r - 3.5) * 4;
                // Semt karakteri doğrudan tercihle örtüşüyorsa
                if (profile.Lifestyle == Lifestyles.Quiet && p.VibeCategory == VibeMap.Quiet) s += 6;
                if (profile.Lifestyle == Lifestyles.Social && p.VibeCategory == VibeMap.Social) s += 6;
                if (profile.Lifestyle == Lifestyles.Quiet && p.VibeCategory == VibeMap.Social) s -= 6;
                if (profile.Lifestyle == Lifestyles.Social && p.VibeCategory == VibeMap.Quiet) s -= 6;
                // Yürüme profilinde uzun yol ciddi eksi
                if (profile.TransportMode == TransportModes.Walk && p.CommuteMinutes > 35) s -= 15;
                return (p, (int)Math.Round(s));
            })
            .OrderByDescending(x => x.Item2)
            .ToList();
        }

        private static RecommendationPick BuildPick(Property p, int score, UserProfile profile, IReadOnlyList<Property> all)
        {
            var reasons = new List<string>();
            var lifestyleTr = profile.Lifestyle switch { Lifestyles.Social => "sosyal & hareketli", Lifestyles.Shelter => "uygun fiyat / pratiklik", _ => "sessiz" };

            // 1) Semt karakteri ↔ tercih
            if (p.VibeArea != null)
            {
                var fit = (profile.Lifestyle, p.VibeCategory) switch
                {
                    (Lifestyles.Quiet, VibeMap.Quiet) => "tam senin aradığın gibi sessiz bir bölge",
                    (Lifestyles.Social, VibeMap.Social) => "aradığın canlı, sosyal bir bölge",
                    (Lifestyles.Quiet, VibeMap.Social) => "hareketli bir bölge; gece gürültüsüne dikkat",
                    (Lifestyles.Social, VibeMap.Quiet) => "sakin bir bölge; sosyal hayat için merkeze gitmen gerekebilir",
                    _ => p.VibeCategory == VibeMap.Balanced ? "ne çok sessiz ne çok hareketli, dengeli bir bölge" : $"{p.VibeCategory?.ToLower(Tr)} bir bölge"
                };
                reasons.Add($"{p.VibeArea} ({p.District}): {fit}.");
            }

            // 2) Ulaşım
            var modeTr = profile.TransportMode switch { TransportModes.Walk => "yürüyerek", TransportModes.Car => "araçla", _ => "toplu taşımayla" };
            reasons.Add($"{profile.Target.Name} hedefine {modeTr} yaklaşık {p.CommuteMinutes:0} dk.");

            // 3) Maliyet karşılaştırması
            var avg = all.Average(x => x.TotalMonthlyCost);
            var diff = avg > 0 ? (double)((p.TotalMonthlyCost - avg) / avg) : 0;
            reasons.Add(diff <= -0.05
                ? $"Aylık gerçek maliyet {p.TotalMonthlyCost.ToString("N0", Tr)} ₺, listedeki ortalamanın %{Math.Abs(diff) * 100:0} altında."
                : diff >= 0.1
                    ? $"Aylık gerçek maliyet {p.TotalMonthlyCost.ToString("N0", Tr)} ₺ (ortalamanın %{diff * 100:0} üstünde; karşılığında öne çıkan özellikleri var)."
                    : $"Aylık gerçek maliyet {p.TotalMonthlyCost.ToString("N0", Tr)} ₺, ortalama seviyede.");

            // 4) Kişisel kriterler
            if (profile.Schedule == Schedules.NightOwl && p.HasFiberInternet) reasons.Add("Gece çalışmaya uygun fiber internet var.");
            if (profile.Schedule == Schedules.EarlyBird && p.Facade == "East") reasons.Add("Doğu cephe: sabah güneşiyle uyanırsın.");
            if (profile.LightSensitivity == LightLevels.High && p.Facade == "South") reasons.Add("Güney cephe, gün boyu ışık alır.");
            if (profile.TransportMode == TransportModes.Car && p.ParkingType != ParkingTypes.None) reasons.Add($"{p.ParkingType} mevcut.");
            if (p.LandlordRating is { } lr && p.LandlordReviewCount > 0) reasons.Add($"Ev sahibi kiracılarından {lr.ToString("0.0", Tr)} puan almış ({p.LandlordReviewCount} yorum).");

            // Dikkat edilecek nokta: analizdeki ilk risk
            var caution = PropertyAnalyzer.Analyze(p).Split('\n')
                .Select(l => l.Replace("- ", "").Trim())
                .Where(l => l.StartsWith("⚠️"))
                .Select(l => "Dikkat: " + l["⚠️".Length..].Trim())
                .FirstOrDefault();

            var headline = $"%{p.MatchScore} uyum · {lifestyleTr} profiline göre {(score >= 85 ? "çok güçlü" : score >= 70 ? "güçlü" : "makul")} aday";
            return new RecommendationPick(p.PropertyId, p.Title, headline, reasons.Take(5).ToList(), caution, score);
        }

        private static string Summarize(UserProfile profile, int count)
        {
            var life = profile.Lifestyle switch { Lifestyles.Social => "sosyal & hareketli semtleri", Lifestyles.Shelter => "uygun fiyatlı ve pratik seçenekleri", _ => "sessiz semtleri" };
            var mode = profile.TransportMode switch { TransportModes.Walk => "yürüme", TransportModes.Car => "araç", _ => "toplu taşıma" };
            return $"{count} ilan arasından {life} ve {profile.Target.Name} hedefine {mode} süresini öne çıkararak seçtim.";
        }

        // ------------------------------------------------------------ İsteğe bağlı: Gemini ile yorumlatma
        /// <summary>
        /// Kural motorunun ilk 8 adayını Gemini'ye gönderip seçimi ve gerekçeleri yazdırır.
        /// Anahtar yoksa, kota dolduysa ya da yanıt geçersizse kural tabanlı sonucu döner.
        /// </summary>
        public async Task<RecommendationResult> RecommendWithAiAsync(IReadOnlyList<Property> properties, UserProfile profile, CancellationToken ct)
        {
            var rules = Recommend(properties, profile);
            if (!_options.Enabled || properties.Count == 0) return rules;

            var candidates = Rank(properties, profile).Take(8).Select(x => x.P).ToList();
            var payload = new
            {
                kriterler = new
                {
                    hedef = profile.Target.Name,
                    ulasim = profile.TransportMode,
                    evOrtami = profile.Lifestyle,
                    uykuDuzeni = profile.Schedule,
                    isikHassasiyeti = profile.LightSensitivity
                },
                ilanlar = candidates.Select(p => new
                {
                    id = p.PropertyId,
                    baslik = p.Title,
                    ilce = p.District,
                    semt = p.VibeArea,
                    semtKarakteri = p.VibeCategory,
                    sessizlik = p.QuietScore,
                    sosyallik = p.SocialScore,
                    ulasimPuani = p.TransitScore,
                    uyumSkoru = p.MatchScore,
                    hedefeDakika = Math.Round(p.CommuteMinutes),
                    aylikToplamTl = p.TotalMonthlyCost,
                    kira = p.RentPrice,
                    oda = p.RoomCount,
                    netM2 = p.NetSquareMeters,
                    kat = p.FloorLabel,
                    cephe = p.Facade,
                    esyali = p.IsFurnished,
                    fiber = p.HasFiberInternet,
                    otopark = p.ParkingType,
                    evSahibiPuani = p.LandlordRating,
                    aciklama = p.Description.Length > 280 ? p.Description[..280] : p.Description
                })
            };
            var json = JsonSerializer.Serialize(payload);
            var key = "ai-rec:" + Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(json)));
            if (_cache.TryGetValue(key, out RecommendationResult? cached) && cached != null) return cached;

            var prompt = """
                Sen İstanbul'da öğrencilere ve genç çalışanlara ev öneren Locus asistanısın.
                Aşağıdaki JSON'da kullanıcının karakter analizi kriterleri ve aday ilanlar var.
                Semt karakterini (sessiz / sosyal & hareketli) kullanıcının ev ortamı tercihiyle eşleştir; ulaşım süresini,
                aylık toplam maliyeti ve kişisel kriterleri (gece kuşu → fiber/sessizlik, erkenci → doğu cephe, ışık hassasiyeti → güney cephe,
                araç → otopark) dikkate al. En uygun 3 ilanı seç.
                Yalnızca verilen bilgileri kullan, uydurma. Türkçe, samimi ve kısa yaz.
                Yanıtı şu JSON şemasında ver:
                {"ozet": string, "secimler": [{"id": number, "baslik": string, "gerekceler": [string, string, string], "dikkat": string}]}

                """ + json;

            try
            {
                var url = $"https://generativelanguage.googleapis.com/v1beta/models/{Uri.EscapeDataString(_options.GeminiModel)}:generateContent";
                using var req = new HttpRequestMessage(HttpMethod.Post, url);
                req.Headers.TryAddWithoutValidation("x-goog-api-key", _options.GeminiApiKey);
                req.Content = JsonContent.Create(new
                {
                    contents = new[] { new { role = "user", parts = new[] { new { text = prompt } } } },
                    generationConfig = new { responseMimeType = "application/json", temperature = 0.4 }
                });
                using var res = await _http.SendAsync(req, ct);
                if (!res.IsSuccessStatusCode)
                {
                    _logger.LogWarning("Gemini {Status} döndü (kota dolmuş olabilir); kural tabanlı öneri kullanılıyor.", (int)res.StatusCode);
                    return rules;
                }

                using var doc = await JsonDocument.ParseAsync(await res.Content.ReadAsStreamAsync(ct), cancellationToken: ct);
                var text = doc.RootElement.GetProperty("candidates")[0].GetProperty("content").GetProperty("parts")[0].GetProperty("text").GetString() ?? "";
                text = text.Trim().TrimStart('`');
                if (text.StartsWith("json", StringComparison.OrdinalIgnoreCase)) text = text[4..];
                text = text.TrimEnd('`').Trim();

                using var answer = JsonDocument.Parse(text);
                var picks = new List<RecommendationPick>();
                foreach (var s in answer.RootElement.GetProperty("secimler").EnumerateArray())
                {
                    if (!s.TryGetProperty("id", out var idEl) || !idEl.TryGetInt32(out var id)) continue;
                    var p = candidates.FirstOrDefault(c => c.PropertyId == id);
                    if (p == null || picks.Any(x => x.PropertyId == id)) continue; // listede olmayan ilan uydurulmuşsa yok say
                    var reasons = s.TryGetProperty("gerekceler", out var g) && g.ValueKind == JsonValueKind.Array
                        ? g.EnumerateArray().Select(x => x.GetString() ?? "").Where(x => x.Length > 0).Take(5).ToList()
                        : new List<string>();
                    var caution = s.TryGetProperty("dikkat", out var d) ? d.GetString() : null;
                    picks.Add(new RecommendationPick(p.PropertyId, p.Title, $"%{p.MatchScore} uyum · yapay zekâ seçimi", reasons, caution, p.MatchScore));
                    if (picks.Count == 3) break;
                }
                if (picks.Count == 0) return rules;

                var summary = answer.RootElement.TryGetProperty("ozet", out var o) ? o.GetString() ?? rules.Summary : rules.Summary;
                var result = new RecommendationResult("gemini", summary, picks);
                _cache.Set(key, result, TimeSpan.FromMinutes(Math.Max(5, _options.CacheMinutes)));
                return result;
            }
            catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or JsonException or KeyNotFoundException or InvalidOperationException or IndexOutOfRangeException)
            {
                _logger.LogWarning(ex, "Gemini önerisi alınamadı; kural tabanlı öneri kullanılıyor.");
                return rules;
            }
        }
    }
}
