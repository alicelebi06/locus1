namespace Locus.Models
{
    /// <summary>
    /// Keşfet'teki "Detaylı filtre" paneli (klasik emlak sitesi filtreleri). Sorgu dizesinden bağlanır:
    /// ?rooms=1%2B1&amp;rooms=2%2B1&amp;heating=Yerden%20Isıtma&amp;minM2=60&amp;balcony=true …
    /// Tüm alanlar isteğe bağlıdır; boş bırakılan ölçüt uygulanmaz.
    /// </summary>
    public class ListingFilter
    {
        /// <summary>Oda sayısı (çoklu): "1+0", "1+1", "2+1", "3+1", "4+" (4 ve üzeri).</summary>
        public string[]? Rooms { get; set; }
        public decimal? MinPrice { get; set; }
        public int? MinM2 { get; set; }
        public int? MaxM2 { get; set; }
        /// <summary>Isıtma tipi (çoklu): PropertyOptions.HeatingTypes değerleri.</summary>
        public string[]? Heating { get; set; }
        /// <summary>Bina yaşı (çoklu): "0", "1-5", "6-10", "11-15", "16+".</summary>
        public string[]? Age { get; set; }
        /// <summary>Kat: ground (giriş/bahçe) · notground (giriş katı hariç) · middle (ara kat) · top (en üst kat) · high (3. kat ve üzeri).</summary>
        public string? Floor { get; set; }
        public int? MinBath { get; set; }
        /// <summary>true = eşyalı, false = eşyasız, null = fark etmez.</summary>
        public bool? Furnished { get; set; }
        /// <summary>Otopark: any (herhangi), open, closed.</summary>
        public string? Parking { get; set; }
        public decimal? MaxDues { get; set; }
        public decimal? MaxDeposit { get; set; }
        /// <summary>Cephe (çoklu): North, East, South, West.</summary>
        public string[]? Facade { get; set; }
        /// <summary>Semt karakteri (çoklu): quiet, social, balanced.</summary>
        public string[]? Vibe { get; set; }
        /// <summary>Enerji sınıfı (çoklu): A … G.</summary>
        public string[]? Energy { get; set; }
        public bool Balcony { get; set; }
        public bool Elevator { get; set; }
        public bool Complex { get; set; }
        public bool Fiber { get; set; }
        public bool Sublet { get; set; }
        public bool SeparateWc { get; set; }
        public bool WithPhotos { get; set; }
        public bool Vacant { get; set; }
        public bool OpenKitchen { get; set; }

        /// <summary>Etkin ölçüt sayısı (arayüzdeki "Filtreler (3)" rozeti için).</summary>
        public int ActiveCount =>
            new object?[] { Rooms?.Length > 0 ? Rooms : null, MinPrice, MinM2, MaxM2, Heating?.Length > 0 ? Heating : null,
                            Age?.Length > 0 ? Age : null, Floor, MinBath, Furnished, Parking, MaxDues, MaxDeposit,
                            Facade?.Length > 0 ? Facade : null, Vibe?.Length > 0 ? Vibe : null, Energy?.Length > 0 ? Energy : null }
                .Count(x => x != null && !(x is string s && s.Length == 0))
            + new[] { Balcony, Elevator, Complex, Fiber, Sublet, SeparateWc, WithPhotos, Vacant, OpenKitchen }.Count(b => b);

        /// <summary>İlan bu filtreye uyuyor mu? (Semt puanları ve fotoğraflar yüklendikten sonra çağrılır.)</summary>
        public bool Matches(Property p)
        {
            if (Rooms is { Length: > 0 } && !Rooms.Any(r => RoomMatches(r, p.RoomCount))) return false;
            if (MinPrice is { } minP && p.RentPrice < minP) return false;
            if (MinM2 is { } minM && p.NetSquareMeters < minM) return false;
            if (MaxM2 is { } maxM && p.NetSquareMeters > maxM) return false;
            if (Heating is { Length: > 0 } && !Heating.Contains(p.HeatingType)) return false;
            if (Age is { Length: > 0 } && !Age.Contains(p.BuildingAge)) return false;
            if (MinBath is { } b && p.BathroomCount < b) return false;
            if (Furnished is { } f && p.IsFurnished != f) return false;
            if (MaxDues is { } d && p.Dues > d) return false;
            if (MaxDeposit is { } dep && p.Deposit > dep) return false;
            if (Facade is { Length: > 0 } && !Facade.Contains(p.Facade)) return false;
            if (Energy is { Length: > 0 } && (p.EnergyRating == null || !Energy.Contains(p.EnergyRating))) return false;
            if (Vibe is { Length: > 0 } && !Vibe.Contains(VibeKey(p.VibeCategory))) return false;

            switch (Floor)
            {
                case "ground" when p.FloorNumber > 0: return false;
                case "notground" when p.FloorNumber <= 0: return false;
                case "middle" when p.FloorNumber <= 0 || p.FloorNumber >= p.TotalFloors: return false;
                case "top" when p.FloorNumber < p.TotalFloors: return false;
                case "high" when p.FloorNumber < 3: return false;
            }
            switch (Parking)
            {
                case "any" when p.ParkingType == ParkingTypes.None: return false;
                case "open" when p.ParkingType != ParkingTypes.Open: return false;
                case "closed" when p.ParkingType != ParkingTypes.Closed: return false;
            }

            if (Balcony && !p.HasBalcony) return false;
            if (Elevator && !p.HasElevator) return false;
            if (Complex && !p.IsInComplex) return false;
            if (Fiber && !p.HasFiberInternet) return false;
            if (Sublet && !p.IsSubletAllowed) return false;
            if (SeparateWc && p.ToiletCount < 1) return false;
            if (WithPhotos && p.Photos.Count == 0 && string.IsNullOrEmpty(p.ImageUrl)) return false;
            if (Vacant && p.UsageStatus != "Boş") return false;
            if (OpenKitchen && p.KitchenType != "Açık") return false;
            return true;
        }

        private static bool RoomMatches(string filter, string room) =>
            filter == "4+" ? int.TryParse(room.Split('+')[0], out var n) && n >= 4 : filter == room;

        private static string VibeKey(string? category) => category switch
        {
            Services.VibeMap.Quiet => "quiet",
            Services.VibeMap.Social => "social",
            _ => "balanced"
        };
    }
}
