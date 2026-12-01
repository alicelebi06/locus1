namespace Locus.Models
{
    public class Property
    {
        public int PropertyId { get; set; }
        public long ListingNumber { get; set; }
        public int LandlordId { get; set; }
        public string Title { get; set; } = string.Empty;
        public string Description { get; set; } = string.Empty;
        public string? Address { get; set; }
        /// <summary>İlçe (ör. Kadıköy). Sahibinden tarzı ilçe araması bu alana göre yapılır.</summary>
        public string District { get; set; } = string.Empty;
        /// <summary>Mahalle / semt (ör. Caferağa, Moda).</summary>
        public string? Neighborhood { get; set; }
        public decimal RentPrice { get; set; }
        public decimal Deposit { get; set; }
        public decimal Dues { get; set; }
        public decimal EstimatedUtilities { get; set; } = 1500;
        public double Latitude { get; set; }
        public double Longitude { get; set; }
        public string Facade { get; set; } = "South";
        public int QuietScore { get; set; } = 5;
        public int SocialScore { get; set; } = 5;
        public int TransitScore { get; set; } = 5;
        public string? ImageUrl { get; set; }
        public bool IsActive { get; set; } = true;
        public DateTime CreatedAt { get; set; }

        // ---- Genel metrikler (Sahibinden standardı)
        public string RoomCount { get; set; } = string.Empty;
        public int GrossSquareMeters { get; set; }
        public int NetSquareMeters { get; set; }
        public string BuildingAge { get; set; } = "0";
        public int TotalFloors { get; set; }
        /// <summary>0 = Giriş / Bahçe katı.</summary>
        public int FloorNumber { get; set; }

        // ---- Teknik özellikler
        public string HeatingType { get; set; } = "Kombi (Doğalgaz)";
        public int BathroomCount { get; set; } = 1;
        /// <summary>Banyodan ayrı tuvalet (WC) sayısı.</summary>
        public int ToiletCount { get; set; } = 1;
        public string KitchenType { get; set; } = "Kapalı";
        public bool HasBalcony { get; set; }
        public bool HasElevator { get; set; }
        public string ParkingType { get; set; } = ParkingTypes.None;

        // ---- Durum
        public bool IsFurnished { get; set; }
        public bool HasFiberInternet { get; set; }
        public string UsageStatus { get; set; } = "Boş";
        public bool IsInComplex { get; set; }
        public string? ComplexName { get; set; }
        public string? EnergyRating { get; set; }
        public string? DeedStatus { get; set; }
        public bool IsSubletAllowed { get; set; }

        // ---- Hesaplanan / birleştirilen alanlar
        public string? LandlordName { get; set; }
        public double? LandlordRating { get; set; }
        public int LandlordReviewCount { get; set; }
        public bool IsFavorite { get; set; }
        public int MatchScore { get; set; } = 85;
        public List<string> MatchReasons { get; set; } = new();
        public double CommuteMinutes { get; set; }
        /// <summary>Kapak dahil tüm fotoğraflar (sıralı). Kapak fotoğrafının adresi <see cref="ImageUrl"/> alanındadır.</summary>
        public List<PropertyPhoto> Photos { get; set; } = new();
        /// <summary>Semt karakteri (ör. "Moda · Sosyal & hareketli"), <see cref="Services.VibeMap"/> tarafından atanır.</summary>
        public string? VibeArea { get; set; }
        public string? VibeCategory { get; set; }
        public decimal MonthlyFuelCost { get; set; }
        public decimal MonthlyParkingCost { get; set; }
        public decimal MonthlyTransportCost { get; set; }

        public string FloorLabel => FloorNumber <= 0 ? "Giriş / Bahçe katı" : $"{FloorNumber}. kat";
        public decimal TotalMonthlyCost => RentPrice + Dues + EstimatedUtilities + MonthlyTransportCost;
    }
}
