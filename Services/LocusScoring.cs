using Locus.Models;

namespace Locus.Services
{
    /// <summary>Ulaşım matrisi (toplu taşıma / yürüme / şahsi araç), yaşam maliyeti ve Vibe Match uyum skoru.</summary>
    public static class LocusScoring
    {
        public const decimal DefaultUtilities = 1500;
        public const decimal TransitFare = 35;          // Tek biniş, İstanbulkart (tahmini)
        public const int CommuteDaysPerMonth = 22;
        public const decimal FuelPricePerLiter = 52;    // Benzin, TL/L (tahmini)
        public const double FuelLitersPer100Km = 7.5;   // Şehir içi ortalama tüketim
        public const decimal StreetParkingMonthly = 1800; // Evde otopark yoksa İSPARK aboneliği / sokak parkı (tahmini)
        private const double DetourFactor = 1.3;        // Kuş uçuşu → gerçek yol
        private const double WalkKmh = 4.8;
        private const double TransitKmh = 22;
        private const double TransitWaitMinutes = 8;
        private const double DriveKmh = 26;             // İstanbul trafiğinde ortalama
        private const double DriveOverheadMinutes = 5;  // Araca biniş + kampüste park
        private const double StreetParkingSearchMinutes = 6;

        /// <summary>Tahmini aylık fatura m²'ye göre sistem tarafından atanır (varsayılan 1500 TL).</summary>
        public static decimal EstimateUtilities(int squareMeters) => squareMeters switch
        {
            <= 0 => DefaultUtilities,
            <= 40 => 1000,
            <= 70 => DefaultUtilities,
            <= 100 => 1900,
            _ => 2400
        };

        public static double DistanceKm(double lat1, double lng1, double lat2, double lng2)
        {
            const double r = 6371;
            double dLat = ToRad(lat2 - lat1), dLng = ToRad(lng2 - lng1);
            double a = Math.Sin(dLat / 2) * Math.Sin(dLat / 2) +
                       Math.Cos(ToRad(lat1)) * Math.Cos(ToRad(lat2)) * Math.Sin(dLng / 2) * Math.Sin(dLng / 2);
            return r * 2 * Math.Atan2(Math.Sqrt(a), Math.Sqrt(1 - a));
        }

        public static double RoadKm(Property p, Campus target) =>
            DistanceKm(p.Latitude, p.Longitude, target.Lat, target.Lng) * DetourFactor;

        public static double CommuteMinutes(Property p, UserProfile profile)
        {
            double km = RoadKm(p, profile.Target);

            switch (profile.TransportMode)
            {
                case TransportModes.Walk:
                    return Math.Round(km / WalkKmh * 60);
                case TransportModes.Car:
                    // Evde otopark yoksa her çıkışta park yeri arama süresi eklenir.
                    double parkSearch = p.ParkingType == ParkingTypes.None ? StreetParkingSearchMinutes : 0;
                    return Math.Round(DriveOverheadMinutes + parkSearch + km / DriveKmh * 60);
                default:
                    // Toplu taşıma skoru yüksek olan ilanlarda aktarma/bekleme daha az.
                    double transitFactor = 1.3 - Math.Clamp(p.TransitScore, 1, 10) * 0.04;
                    return Math.Round(TransitWaitMinutes + km / TransitKmh * 60 * transitFactor);
            }
        }

        /// <summary>Aylık yakıt: gidiş-dönüş km × 22 gün × L/100km × TL/L.</summary>
        public static decimal MonthlyFuelCost(double roadKm) =>
            Math.Round((decimal)(roadKm * 2 * CommuteDaysPerMonth * FuelLitersPer100Km / 100) * FuelPricePerLiter, 0);

        public static decimal MonthlyParkingCost(Property p) =>
            p.ParkingType == ParkingTypes.None ? StreetParkingMonthly : 0;

        public static int MatchScore(Property p, double commuteMinutes, UserProfile profile, List<string>? reasons = null)
        {
            reasons ??= new List<string>();
            double q = Math.Clamp(p.QuietScore, 1, 10), s = Math.Clamp(p.SocialScore, 1, 10), t = Math.Clamp(p.TransitScore, 1, 10);

            // --- Soru 1: Ev ortamı
            double vibe;
            switch (profile.Lifestyle)
            {
                case Lifestyles.Social:
                    vibe = s * 0.7 + t * 0.2 + q * 0.1;
                    if (s >= 8) reasons.Add($"{p.VibeArea ?? "Çevre"}: sosyal ve hareketli");
                    else if (s <= 4) reasons.Add($"Dikkat: {p.VibeArea ?? "Çevre"} sakin, sosyal hayat sınırlı");
                    break;
                case Lifestyles.Shelter:
                    // Sadece barınma: m² başına kira ve ulaşım pratikliği öne çıkar.
                    var perM2 = p.NetSquareMeters > 0 ? (double)p.RentPrice / p.NetSquareMeters : 600;
                    double affordability = Math.Clamp(10 - (perM2 - 250) / 80, 1, 10);
                    vibe = affordability * 0.5 + t * 0.3 + q * 0.2;
                    if (affordability >= 7) reasons.Add("m² başına kira avantajlı");
                    break;
                default:
                    vibe = q * 0.7 + t * 0.2 + s * 0.1;
                    if (q >= 8) reasons.Add($"{p.VibeArea ?? "Çevre"}: sessiz, kütüphane modu");
                    else if (s >= 9) reasons.Add($"Dikkat: {p.VibeArea ?? "Çevre"} hareketli, gürültülü olabilir");
                    break;
            }
            vibe *= 10;

            double commuteScore = Math.Clamp(100 - (commuteMinutes - 10) * 1.6, 0, 100);
            if (profile.TransportMode == TransportModes.Walk && commuteMinutes > 40) commuteScore *= 0.5;
            if (commuteMinutes <= 20) reasons.Add($"Hedefe {commuteMinutes:0} dk");

            double bonus = 0;

            // --- Soru 2: Uyku & çalışma saatleri
            if (profile.Schedule == Schedules.NightOwl)
            {
                if (p.HasFiberInternet) { bonus += 4; reasons.Add("Gece çalışmaya uygun fiber internet"); }
                if (s >= 8) bonus += 2;
                if (q >= 9 && s <= 3) bonus -= 3;
            }
            else
            {
                if (p.Facade == "East") { bonus += 4; reasons.Add("Doğu cephe: sabah güneşi"); }
                if (q >= 8) bonus += 2;
                if (s >= 9) { bonus -= 4; reasons.Add("Dikkat: Geceleri gürültülü olabilir"); }
            }

            // --- Soru 3: Ulaşım tercihi
            if (profile.TransportMode == TransportModes.Car)
            {
                switch (p.ParkingType)
                {
                    case ParkingTypes.Closed: bonus += 6; reasons.Add("Kapalı otopark"); break;
                    case ParkingTypes.Open: bonus += 3; reasons.Add("Açık otopark"); break;
                    default: bonus -= 8; reasons.Add("Dikkat: Otopark yok"); break;
                }
            }

            // --- Soru 4: Işık & yalıtım hassasiyeti
            double lightWeight = profile.LightSensitivity == LightLevels.High ? 1 : 0.5;
            double light = p.Facade switch { "South" => 6, "East" or "West" => 2, _ => -6 };
            if (p.FloorNumber == 0) light -= 4;
            else if (p.FloorNumber >= 3) light += 2;
            if (p.EnergyRating is "A" or "B") light += 3;
            else if (p.EnergyRating is "E" or "F" or "G") light -= 3;
            bonus += light * lightWeight;
            if (profile.LightSensitivity == LightLevels.High)
            {
                if (p.Facade == "South") reasons.Add("Güney cephe, bol gün ışığı");
                if (p.Facade == "North") reasons.Add("Dikkat: Kuzey cephe, az direkt güneş");
                if (p.EnergyRating is "A" or "B") reasons.Add($"{p.EnergyRating} enerji sınıfı, iyi yalıtım");
            }

            return (int)Math.Round(Math.Clamp(vibe * 0.65 + commuteScore * 0.35 + bonus, 30, 99));
        }

        /// <summary>Sessizlik / sosyallik / ulaşım puanlarını ilanın konumundan semt haritasıyla atar.</summary>
        public static void ApplyVibe(Property p)
        {
            var v = VibeMap.Classify(p.Latitude, p.Longitude, p.District);
            p.QuietScore = v.Quiet;
            p.SocialScore = v.Social;
            p.TransitScore = v.Transit;
            p.VibeArea = v.Area;
            p.VibeCategory = v.Category;
            if (string.IsNullOrEmpty(p.District)) p.District = v.District;
        }

        public static void Enrich(Property p, UserProfile profile)
        {
            ApplyVibe(p);
            if (p.EstimatedUtilities <= 0) p.EstimatedUtilities = EstimateUtilities(p.NetSquareMeters);
            p.CommuteMinutes = CommuteMinutes(p, profile);

            p.MonthlyFuelCost = 0;
            p.MonthlyParkingCost = 0;
            switch (profile.TransportMode)
            {
                case TransportModes.Walk:
                    p.MonthlyTransportCost = 0;
                    break;
                case TransportModes.Car:
                    p.MonthlyFuelCost = MonthlyFuelCost(RoadKm(p, profile.Target));
                    p.MonthlyParkingCost = MonthlyParkingCost(p);
                    p.MonthlyTransportCost = p.MonthlyFuelCost + p.MonthlyParkingCost;
                    break;
                default:
                    p.MonthlyTransportCost = TransitFare * 2 * CommuteDaysPerMonth;
                    break;
            }

            var reasons = new List<string>();
            p.MatchScore = MatchScore(p, p.CommuteMinutes, profile, reasons);
            p.MatchReasons = reasons.Take(4).ToList();
        }

        private static double ToRad(double deg) => deg * Math.PI / 180;
    }
}
