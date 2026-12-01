using Newtonsoft.Json;

namespace Locus.Models
{
    /// <summary>
    /// Kiracı karakter & yaşam ritmi analizi (Persona Quiz) + hedef konum.
    /// Users.QuizAnswersJson kolonunda JSON olarak saklanır ve Uyum Skoru (Vibe Match) algoritmasını besler.
    /// </summary>
    public class UserProfile
    {
        public string TargetKey { get; set; } = Campus.Default.Key;

        /// <summary>Haritada isimle aranan özel hedef (iş yeri, okul, semt …). Doluysa kampüs listesinin yerine geçer.</summary>
        public string? TargetName { get; set; }
        public double? TargetLat { get; set; }
        public double? TargetLng { get; set; }

        /// <summary>Soru 3 — Ulaşım tercihi.</summary>
        public string TransportMode { get; set; } = TransportModes.Transit;

        /// <summary>Soru 1 — Ev ortamı.</summary>
        public string Lifestyle { get; set; } = Lifestyles.Quiet;

        /// <summary>Soru 2 — Uyku & çalışma saatleri.</summary>
        public string Schedule { get; set; } = Schedules.EarlyBird;

        /// <summary>Soru 4 — Işık & yalıtım hassasiyeti.</summary>
        public string LightSensitivity { get; set; } = LightLevels.Medium;

        [JsonIgnore]
        public Campus Target => Campus.Custom(TargetName, TargetLat, TargetLng) ?? Campus.Find(TargetKey);

        public static UserProfile From(string? target, string? mode, string? lifestyle, string? schedule = null, string? light = null,
                                       string? targetName = null, double? targetLat = null, double? targetLng = null)
        {
            var custom = Campus.Custom(targetName, targetLat, targetLng);
            return new UserProfile
            {
                TargetKey = custom != null ? Campus.CustomKey : Campus.Find(target).Key,
                TargetName = custom?.Name,
                TargetLat = custom?.Lat,
                TargetLng = custom?.Lng,
            TransportMode = mode is TransportModes.Walk or TransportModes.Car ? mode : TransportModes.Transit,
            // "Transit" eski (ulaşım odaklı) seçenekti; yeni ankette "Sadece Barınma"ya karşılık gelir.
            Lifestyle = lifestyle switch
            {
                Lifestyles.Social => Lifestyles.Social,
                Lifestyles.Shelter or "Transit" => Lifestyles.Shelter,
                _ => Lifestyles.Quiet
            },
            Schedule = schedule == Schedules.NightOwl ? Schedules.NightOwl : Schedules.EarlyBird,
            LightSensitivity = light == LightLevels.High ? LightLevels.High : LightLevels.Medium
            };
        }

        public UserProfile Normalize() => From(TargetKey, TransportMode, Lifestyle, Schedule, LightSensitivity, TargetName, TargetLat, TargetLng);

        public string ToJson() => JsonConvert.SerializeObject(Normalize());

        public static UserProfile? FromJson(string? json)
        {
            if (string.IsNullOrWhiteSpace(json)) return null;
            try { return JsonConvert.DeserializeObject<UserProfile>(json)?.Normalize(); }
            catch (JsonException) { return null; }
        }
    }

    public static class TransportModes
    {
        public const string Transit = "Transit";
        public const string Walk = "Walk";
        public const string Car = "Car";

        /// <summary>Google Maps Directions travelmode karşılığı.</summary>
        public static string GoogleTravelMode(string mode) => mode switch
        {
            Walk => "WALKING",
            Car => "DRIVING",
            _ => "TRANSIT"
        };
    }

    public static class Lifestyles
    {
        public const string Quiet = "Quiet";      // Sessiz Kütüphane
        public const string Social = "Social";    // Sosyal & Hareketli
        public const string Shelter = "Shelter";  // Sadece Barınma (fiyat / pratiklik odaklı)
    }

    public static class Schedules
    {
        public const string NightOwl = "NightOwl";
        public const string EarlyBird = "EarlyBird";
    }

    public static class LightLevels
    {
        public const string High = "High";
        public const string Medium = "Medium";
    }

    public record Campus(string Key, string Name, double Lat, double Lng)
    {
        public static readonly IReadOnlyList<Campus> All = new List<Campus>
        {
            new("itu-ayazaga", "İTÜ Ayazağa Kampüsü", 41.1055, 29.0225),
            new("isik-sile", "Işık Üniversitesi Şile Kampüsü", 41.1700, 29.5640),
            new("isik-maslak", "Işık Üniversitesi Maslak", 41.1085, 29.0205),
            new("bogazici-guney", "Boğaziçi Üniversitesi Güney Kampüs", 41.0833, 29.0503),
            new("marmara-goztepe", "Marmara Üniversitesi Göztepe", 40.9875, 29.0575)
        };

        public const string CustomKey = "custom";

        public static Campus Default => All[0];

        public static Campus Find(string? key) => All.FirstOrDefault(c => c.Key == key) ?? Default;

        /// <summary>Haritadan aranan özel hedef. İstanbul ve çevresi dışındaki ya da eksik koordinatlarda null.</summary>
        public static Campus? Custom(string? name, double? lat, double? lng)
        {
            if (lat is not (>= 40.6 and <= 41.7) || lng is not (>= 27.8 and <= 30.2)) return null;
            var n = string.IsNullOrWhiteSpace(name) ? "Seçtiğin hedef" : name.Trim();
            if (n.Length > 120) n = n[..120];
            return new Campus(CustomKey, n, Math.Round(lat.Value, 6), Math.Round(lng.Value, 6));
        }
    }
}
