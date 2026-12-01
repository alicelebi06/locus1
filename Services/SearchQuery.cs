using System.Text.RegularExpressions;
using Locus.Models;

namespace Locus.Services
{
    /// <summary>
    /// Keşfet'teki serbest arama kutusunu yorumlar. Örnekler:
    ///   "kadıköy 2+1 eşyalı"   · "üsküdar altunizade balkonlu 30 bin altı" · "stüdyo fiber metro"
    ///   "sessiz 3+1 site içinde otoparklı" · "beşiktaş, şişli 1+1"
    /// Anlaşılan parçalar filtreye çevrilir, kalan kelimeler başlık / açıklama / adres / mahallede aranır.
    /// </summary>
    public partial class SearchQuery
    {
        public HashSet<string> Districts { get; } = new();
        public HashSet<string> Rooms { get; } = new();
        public decimal? MaxPrice { get; private set; }
        public decimal? MinPrice { get; private set; }
        public List<string> Chips { get; } = new();

        private readonly List<Func<Property, bool>> _filters = new();
        private readonly List<string> _words = new();

        public bool IsEmpty => Districts.Count == 0 && Rooms.Count == 0 && MaxPrice == null && MinPrice == null && _filters.Count == 0 && _words.Count == 0;

        private static readonly (string[] Keys, string Chip, Func<Property, bool> Test)[] Features =
        {
            (new[] { "esyali", "mobilyali", "esyalı" }, "Eşyalı", p => p.IsFurnished),
            (new[] { "esyasiz", "bos ev" }, "Eşyasız", p => !p.IsFurnished),
            (new[] { "balkon", "balkonlu", "teras", "terasli" }, "Balkonlu", p => p.HasBalcony),
            (new[] { "asansor", "asansorlu" }, "Asansörlü", p => p.HasElevator || p.FloorNumber <= 1),
            (new[] { "kapali otopark" }, "🅿️ Kapalı otopark", p => p.ParkingType == ParkingTypes.Closed),
            (new[] { "otopark", "otoparkli", "park yeri" }, "🅿️ Otoparklı", p => p.ParkingType != ParkingTypes.None),
            (new[] { "fiber", "internet" }, "Fiber", p => p.HasFiberInternet),
            (new[] { "site", "site icinde", "siteli", "guvenlikli" }, "Site içinde", p => p.IsInComplex),
            (new[] { "dogalgaz", "kombi", "kombili" }, "Kombili", p => p.HeatingType.Contains("Kombi")),
            (new[] { "yerden isitma" }, "Yerden ısıtma", p => p.HeatingType == "Yerden Isıtma"),
            (new[] { "merkezi" }, "Merkezi ısıtma", p => p.HeatingType.StartsWith("Merkezi")),
            (new[] { "yeni bina", "sifir", "yeni" }, "Yeni bina", p => p.BuildingAge is "0" or "1-5"),
            (new[] { "erasmus", "devir", "gecici" }, "Erasmus / devir", p => p.IsSubletAllowed),
            (new[] { "bahce", "bahceli", "bahce kati" }, "Bahçe", p => p.FloorNumber == 0 || VibeMap.Fold(p.Description).Contains("bahce")),
            (new[] { "sessiz", "sakin", "huzurlu" }, "Sessiz semt", p => p.QuietScore >= 7),
            (new[] { "sosyal", "hareketli", "canli", "eglence" }, "Sosyal semt", p => p.SocialScore >= 7),
            (new[] { "metro", "marmaray", "metrobus", "ulasim", "toplu tasima" }, "Ulaşımı güçlü", p => p.TransitScore >= 8),
            (new[] { "guney", "guney cephe", "gunes alan", "gunesli" }, "Güney cephe", p => p.Facade == "South"),
            (new[] { "kuzey cephe" }, "Kuzey cephe", p => p.Facade == "North"),
            (new[] { "dogu cephe" }, "Doğu cephe", p => p.Facade == "East"),
            (new[] { "bati cephe" }, "Batı cephe", p => p.Facade == "West"),
            (new[] { "depozitosuz" }, "Depozitosuz", p => p.Deposit == 0),
            (new[] { "aidatsiz" }, "Aidatsız", p => p.Dues == 0),
            (new[] { "iki banyo", "2 banyo", "cift banyo" }, "2+ banyo", p => p.BathroomCount >= 2)
        };

        private static readonly HashSet<string> StopWords = new()
        {
            "ve", "ile", "de", "da", "bir", "ev", "evi", "daire", "kiralik", "kira", "ilan", "icin", "olan", "en", "cok", "yakin",
            "yakini", "civari", "tarafinda", "mah", "mahallesi", "oda", "odali", "tl", "lira", "bin", "alti", "altinda", "ustu", "ustunde",
            "max", "maksimum", "en fazla", "en az", "istanbul"
        };

        public static SearchQuery Parse(string? text, string? district)
        {
            var q = new SearchQuery();
            if (VibeMap.CanonicalDistrict(district) is { } d) q.AddDistrict(d);
            var f = " " + Regex.Replace(VibeMap.Fold(text), @"[,;/]+", " ") + " ";
            if (f.Trim().Length == 0) return q;

            // Oda: "2+1", "3 + 1", "stüdyo", "1+0"
            foreach (Match m in RoomRegex().Matches(f))
            {
                var room = $"{m.Groups[1].Value}+{m.Groups[2].Value}";
                if (q.Rooms.Add(room)) q.Chips.Add(room);
                f = f.Replace(m.Value, " ");
            }
            if (Regex.IsMatch(f, @"\bstudyo\b|\bstudio\b|\b1\s*\+\s*0\b"))
            {
                if (q.Rooms.Add("1+0")) q.Chips.Add("Stüdyo");
                f = Regex.Replace(f, @"\bstudyo\b|\bstudio\b", " ");
            }

            // Fiyat: "25 bin altı", "25000 tl'ye kadar", "max 30k", "20 bin üstü"
            foreach (Match m in PriceRegex().Matches(f))
            {
                var amount = decimal.Parse(m.Groups["n"].Value.Replace(".", ""), System.Globalization.CultureInfo.InvariantCulture);
                if (m.Groups["k"].Success && m.Groups["k"].Value.Length > 0) amount *= 1000;
                if (amount < 500) continue;
                var dir = m.Groups["dir"].Value;
                var pre = m.Groups["pre"].Value;
                if (dir.StartsWith("ust") || pre.StartsWith("en az") || pre.StartsWith("min"))
                {
                    q.MinPrice = amount; q.Chips.Add($"{Tl(amount)} ₺ üstü");
                }
                else
                {
                    q.MaxPrice = amount; q.Chips.Add($"En fazla {Tl(amount)} ₺");
                }
                f = f.Replace(m.Value, " ");
            }

            // İlçeler (çok kelimeli olanlar dahil) ve semt bölgeleri
            foreach (var dist in PropertyOptions.Districts.OrderByDescending(x => x.Length))
            {
                var key = " " + VibeMap.Fold(dist) + " ";
                if (f.Contains(key)) { q.AddDistrict(dist); f = f.Replace(key, " "); }
            }
            if (f.Contains(" eyup ")) { q.AddDistrict("Eyüpsultan"); f = f.Replace(" eyup ", " "); }

            // Özellikler (uzun ifadeler önce)
            foreach (var (keys, chip, test) in Features)
            {
                foreach (var k in keys.OrderByDescending(k => k.Length))
                {
                    var key = " " + k + " ";
                    if (!f.Contains(key)) continue;
                    q._filters.Add(test);
                    if (!q.Chips.Contains(chip)) q.Chips.Add(chip);
                    f = f.Replace(key, " ");
                    break;
                }
            }

            // Kalan kelimeler: serbest metin (mahalle adı, "metroya", "kampüs", "deniz" …)
            foreach (var w in f.Split(' ', StringSplitOptions.RemoveEmptyEntries))
            {
                if (w.Length < 3 || StopWords.Contains(w) || w.All(char.IsDigit)) continue;
                q._words.Add(w);
                q.Chips.Add("w:" + w);
            }
            return q;
        }

        private static string Tl(decimal v) => v.ToString("N0", new System.Globalization.CultureInfo("tr-TR"));

        private void AddDistrict(string d)
        {
            if (Districts.Add(d)) Chips.Insert(0, "d:" + d);
        }

        /// <summary>Semt puanları (VibeMap) uygulandıktan sonra çağrılmalıdır.</summary>
        public bool Matches(Property p)
        {
            if (Districts.Count > 0 && !Districts.Contains(p.District)) return false;
            if (Rooms.Count > 0 && !Rooms.Contains(p.RoomCount)) return false;
            if (MaxPrice is { } max && p.RentPrice > max) return false;
            if (MinPrice is { } min && p.RentPrice < min) return false;
            foreach (var test in _filters) if (!test(p)) return false;
            if (_words.Count > 0)
            {
                var hay = VibeMap.Fold($"{p.Title} {p.Description} {p.Address} {p.District} {p.Neighborhood} {p.VibeArea} {p.ComplexName}");
                foreach (var w in _words)
                {
                    // Basit Türkçe ek toleransı: "metroya" → "metro", "kampüse" → "kampus"
                    var stem = w.Length > 5 ? w[..^2] : w;
                    if (!hay.Contains(w) && !hay.Contains(stem)) return false;
                }
            }
            return true;
        }

        [GeneratedRegex(@"\b([1-9])\s*\+\s*([0-9])\b")]
        private static partial Regex RoomRegex();

        [GeneratedRegex(@"(?<pre>max\s*|maks\s*|en fazla\s*|en az\s*|min\s*)?(?<n>\d{1,3}(?:\.\d{3})+|\d+)\s*(?<k>bin|k)?\s*(?:tl|₺)?(?:'?ye|'?ya)?\s*(?<dir>altinda|alti|kadar|ustu|ustunde)?\b")]
        private static partial Regex PriceRegex();
    }
}
