using Locus.Models;

namespace Locus.Services
{
    /// <summary>
    /// "Risk &amp; Fırsat Dedektörü": ilan verilerinden kural tabanlı analiz üretir.
    /// Sonuç, ilan detayındaki "AI Analiz" butonuyla Ajax üzerinden istenir.
    /// </summary>
    public static class PropertyAnalyzer
    {
        /// <summary>
        /// İlanın yapısal verileri (kat/asansör, ısıtma, bina yaşı, fiber, m², depozito, aidat) ile açıklama
        /// metnindeki anahtar kelimeleri harmanlayıp en fazla 5 maddelik risk (⚠️) / fırsat (✅) listesi üretir.
        /// </summary>
        public static string Analyze(Property p)
        {
            var d = p.Description.ToLowerInvariant();
            var risks = new List<string>();
            var opps = new List<string>();

            // ---- Yapısal veriler
            if (p.FloorNumber >= 3 && !p.HasElevator) risks.Add($"{p.FloorNumber}. kat fakat asansör bulunmuyor; taşınma ve günlük kullanım yorucu olabilir.");
            if (p.HasFiberInternet) opps.Add("Yüksek hızlı fiber internet altyapısı mevcut; uzaktan ders/çalışma için ideal.");
            else risks.Add("Fiber altyapı yok; internet hızı online ders ve oyun için yetersiz kalabilir.");

            var isKombi = p.HeatingType.Contains("Kombi");
            if (isKombi && p.NetSquareMeters >= 60) opps.Add($"Kombili ve net {p.NetSquareMeters} m² geniş kullanım alanı.");
            else if (isKombi) opps.Add("Kombili; ısınmayı kendi saatine göre ayarlayabilirsin.");
            else if (p.HeatingType == "Soba") risks.Add("Sobalı ısıtma; kışın yakıt temini ve maliyeti yüksek, karbonmonoksit riskine dikkat.");
            else if (p.HeatingType == "Klima") risks.Add("Klima ile ısınma kışın elektrik faturasını ciddi artırabilir.");
            else if (p.HeatingType.Contains("Pay Ölçer")) opps.Add("Merkezi sistem + pay ölçer: yalnızca kullandığın kadar ödersin.");
            else if (p.HeatingType == "Merkezi") risks.Add("Pay ölçersiz merkezi ısıtma; kullanmasan da ortak gidere ortak olursun.");
            else if (p.HeatingType == "Yerden Isıtma") opps.Add("Yerden ısıtma: homojen ve konforlu ısı dağılımı.");

            if (p.BuildingAge == "16+") risks.Add("Bina 16 yaşın üzerinde; deprem yönetmeliği uygunluğu ve tesisatı sorgulayın.");
            else if (p.BuildingAge is "0" or "1-5") opps.Add("Yeni bina (0-5 yaş): güncel deprem yönetmeliği ve modern tesisat.");

            if (p.HasBalcony) opps.Add("Balkonlu; çamaşır kurutma ve havalandırma için avantaj.");
            if (p.FloorNumber == 0) risks.Add("Giriş/bahçe katı: nem, güvenlik ve gün ışığı açısından kontrol edin.");
            if (p.EnergyRating is "E" or "F" or "G") risks.Add($"Enerji sınıfı {p.EnergyRating}; ısınma faturaları ortalamanın üzerinde olabilir.");
            if (p.IsSubletAllowed) opps.Add("Geçici devir / Erasmus izni var; dönem değişimlerinde esneklik sağlar.");
            if (p.GrossSquareMeters > 0 && p.NetSquareMeters < p.GrossSquareMeters * 0.75)
                risks.Add($"Net alan brütün %{p.NetSquareMeters * 100 / p.GrossSquareMeters}'i; ortak alan payı yüksek.");

            // ---- Açıklama metni ve maliyetler
            if (p.Deposit >= p.RentPrice * 2 && p.RentPrice > 0) risks.Add($"Depozito {p.Deposit / p.RentPrice:0} kira bedeli; giriş maliyeti yüksek, pazarlık edilebilir.");
            if (d.Contains("gürültü") || d.Contains("hareketli")) risks.Add("Gürültü riski belirtilmiş; gece saatlerinde ziyaret ederek kontrol edin.");
            if (d.Contains("sınırlı") || d.Contains("metro yok") || d.Contains("araç önerilir")) risks.Add("Toplu taşıma kısıtlı; aylık yol süresi ve masrafı artabilir.");
            if (d.Contains("evcil hayvan yasak")) risks.Add("Evcil hayvan kabul edilmiyor.");
            if (d.Contains("aidat bilgisi") || (p.Dues == 0 && !d.Contains("aidat"))) risks.Add("Aidat net belirtilmemiş; sözleşmeden önce yazılı teyit alın.");
            if (p.Dues > p.RentPrice * 0.06m) risks.Add($"Aidat ({p.Dues:N0} TL) kiraya oranla yüksek.");
            if (d.Contains("metro") || d.Contains("marmaray") || d.Contains("iskele")) opps.Add("Raylı sistem / iskele yakınlığı ulaşım masrafını düşürür.");
            if (p.IsFurnished) opps.Add("Eşyalı teslim; ilk kurulum maliyeti olmaz.");
            if (p.Deposit == 0) opps.Add("Depozito istenmiyor; giriş maliyeti düşük.");
            if (p.NetSquareMeters > 0 && p.RentPrice / p.NetSquareMeters < 500) opps.Add($"m² başına {p.RentPrice / p.NetSquareMeters:N0} TL ile bölge ortalamasının altında.");

            var lines = risks.Take(2).Select(r => "⚠️ " + r)
                .Concat(opps.Take(5 - Math.Min(2, risks.Count)).Select(o => "✅ " + o))
                .ToList();
            if (lines.Count == 0) lines.Add("✅ İlan verilerinde belirgin bir risk sinyali bulunmadı.");

            return string.Join("\n", lines.Take(5).Select(l => "- " + l));
        }
    }
}
