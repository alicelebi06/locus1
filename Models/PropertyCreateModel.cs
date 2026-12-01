using System.ComponentModel.DataAnnotations;
using Locus.Services;
using Microsoft.AspNetCore.Mvc.ModelBinding;

namespace Locus.Models
{
    /// <summary>
    /// Ev sahibinin ilan formu (Sahibinden standardında). Bilinçli olarak ulaşım süresi ve fatura alanı YOKTUR:
    /// ulaşım canlı hesaplanır, fatura m²'ye göre sistem tarafından atanır. İlan No otomatik verilir.
    /// </summary>
    public class PropertyCreateModel : IValidatableObject
    {
        [Required(ErrorMessage = "İlan başlığı zorunludur.")]
        [StringLength(150)]
        [Display(Name = "İlan Başlığı")]
        public string Title { get; set; } = string.Empty;

        [Required(ErrorMessage = "Adres zorunludur.")]
        [StringLength(250)]
        [Display(Name = "Adres")]
        public string Address { get; set; } = string.Empty;

        [Required(ErrorMessage = "İlçe seçimi zorunludur.")]
        [Display(Name = "İlçe")]
        public string District { get; set; } = string.Empty;

        [StringLength(80)]
        [Display(Name = "Mahalle / Semt")]
        public string? Neighborhood { get; set; }

        [Required(ErrorMessage = "İlan için iletişim telefonu zorunludur.")]
        [StringLength(20)]
        [Display(Name = "İletişim Telefonu")]
        public string ContactPhone { get; set; } = string.Empty;

        [Range(40.5, 41.6, ErrorMessage = "Lütfen haritadan İstanbul içinde bir konum seçin.")]
        public double Latitude { get; set; }

        [Range(27.9, 30.0, ErrorMessage = "Lütfen haritadan İstanbul içinde bir konum seçin.")]
        public double Longitude { get; set; }

        [Range(1000, 1000000, ErrorMessage = "Kira bedeli geçerli bir tutar olmalıdır.")]
        [Display(Name = "Kira Bedeli (TL)")]
        public decimal RentPrice { get; set; }

        [Range(0, 100000, ErrorMessage = "Aidat geçerli bir tutar olmalıdır.")]
        [Display(Name = "Aidat (TL)")]
        public decimal Dues { get; set; }

        [Range(0, 5000000, ErrorMessage = "Depozito geçerli bir tutar olmalıdır.")]
        [Display(Name = "Depozito (TL)")]
        public decimal Deposit { get; set; }

        [StringLength(2000)]
        [Display(Name = "Açıklama")]
        public string? Description { get; set; }

        // ---------------- Genel metrikler
        [Range(10, 1500, ErrorMessage = "Brüt m² 10 ile 1500 arasında olmalıdır.")]
        [Display(Name = "Brüt m²")]
        public int GrossSquareMeters { get; set; }

        [Range(10, 1000, ErrorMessage = "Net m² 10 ile 1000 arasında olmalıdır.")]
        [Display(Name = "Net m²")]
        public int NetSquareMeters { get; set; }

        [Required(ErrorMessage = "Oda sayısı zorunludur.")]
        [RegularExpression(@"^\d\+\d$", ErrorMessage = "Oda sayısı 2+1 biçiminde olmalıdır.")]
        [Display(Name = "Oda Sayısı")]
        public string RoomCount { get; set; } = "1+1";

        [Required(ErrorMessage = "Bina yaşı zorunludur.")]
        [Display(Name = "Bina Yaşı")]
        public string BuildingAge { get; set; } = "6-10";

        [Range(1, 80, ErrorMessage = "Kat sayısı 1 ile 80 arasında olmalıdır.")]
        [Display(Name = "Kat Sayısı")]
        public int TotalFloors { get; set; } = 5;

        [Range(0, 80, ErrorMessage = "Bulunduğu kat 0 (giriş) ile 80 arasında olmalıdır.")]
        [Display(Name = "Bulunduğu Kat")]
        public int FloorNumber { get; set; } = 1;

        // ---------------- Teknik özellikler
        [Required]
        [Display(Name = "Isıtma")]
        public string HeatingType { get; set; } = "Kombi (Doğalgaz)";

        [Range(1, 6, ErrorMessage = "Banyo sayısı 1 ile 6 arasında olmalıdır.")]
        [Display(Name = "Banyo Sayısı")]
        public int BathroomCount { get; set; } = 1;

        [Range(0, 6, ErrorMessage = "Tuvalet (WC) sayısı 0 ile 6 arasında olmalıdır.")]
        [Display(Name = "Ayrı Tuvalet (WC)")]
        public int ToiletCount { get; set; } = 1;

        [Required]
        [Display(Name = "Mutfak")]
        public string KitchenType { get; set; } = "Kapalı";

        [Display(Name = "Balkon")]
        public bool HasBalcony { get; set; }

        [Display(Name = "Asansör")]
        public bool HasElevator { get; set; }

        [Required]
        [Display(Name = "Otopark")]
        public string ParkingType { get; set; } = ParkingTypes.None;

        [Required]
        [Display(Name = "Cephe")]
        public string Facade { get; set; } = "South";

        // ---------------- Durum
        [Display(Name = "Eşyalı")]
        public bool IsFurnished { get; set; }

        [Display(Name = "Fiber İnternet Altyapısı")]
        public bool HasFiberInternet { get; set; }

        [Required]
        [Display(Name = "Kullanım Durumu")]
        public string UsageStatus { get; set; } = "Boş";

        [Display(Name = "Site İçerisinde")]
        public bool IsInComplex { get; set; }

        [StringLength(100)]
        [Display(Name = "Site Adı")]
        public string? ComplexName { get; set; }

        [Display(Name = "Enerji Sınıfı")]
        public string? EnergyRating { get; set; }

        [Required]
        [Display(Name = "Tapu Durumu")]
        public string DeedStatus { get; set; } = "Kat Mülkiyeti";

        [Display(Name = "Geçici Devir / Erasmus İzni")]
        public bool IsSubletAllowed { get; set; }

        // ---------------- Fotoğraflar (çok parçalı form; sıra önemlidir)
        /// <summary>Yeni yüklenen dosyalar. Aynı sıradaki NewPhotoRooms / NewPhotoCaptions bunlara aittir.</summary>
        public List<IFormFile> NewPhotos { get; set; } = new();
        public List<string?> NewPhotoRooms { get; set; } = new();
        public List<string?> NewPhotoCaptions { get; set; } = new();
        public List<int> ExistingPhotoIds { get; set; } = new();
        public List<string?> ExistingPhotoRooms { get; set; } = new();
        public List<string?> ExistingPhotoCaptions { get; set; } = new();
        public List<int> DeletePhotoIds { get; set; } = new();
        /// <summary>"e:{PhotoId}" (mevcut) ya da "n:{sıra}" (yeni).</summary>
        public string? CoverKey { get; set; }

        /// <summary>Düzenleme ekranında gösterilen mevcut fotoğraflar (formdan bağlanmaz).</summary>
        [BindNever]
        public List<PropertyPhoto> ExistingPhotos { get; set; } = new();

        public PhotoEdit ToPhotoEdit() => new()
        {
            NewFiles = NewPhotos ?? new(),
            NewRooms = NewPhotoRooms ?? new(),
            NewCaptions = NewPhotoCaptions ?? new(),
            Existing = (ExistingPhotoIds ?? new()).Select((id, i) => (id,
                i < ExistingPhotoRooms.Count ? ExistingPhotoRooms[i] : null,
                i < ExistingPhotoCaptions.Count ? ExistingPhotoCaptions[i] : null)).ToList(),
            DeleteIds = (DeletePhotoIds ?? new()).ToHashSet(),
            CoverKey = CoverKey
        };

        /// <summary>Düzenleme formu için mevcut ilandan model oluşturur.</summary>
        public static PropertyCreateModel FromProperty(Property p) => new()
        {
            Title = p.Title,
            Address = p.Address ?? string.Empty,
            District = p.District,
            Neighborhood = p.Neighborhood,
            Latitude = p.Latitude,
            Longitude = p.Longitude,
            RentPrice = p.RentPrice,
            Dues = p.Dues,
            Deposit = p.Deposit,
            Description = p.Description,
            GrossSquareMeters = p.GrossSquareMeters,
            NetSquareMeters = p.NetSquareMeters,
            RoomCount = p.RoomCount,
            BuildingAge = p.BuildingAge,
            TotalFloors = p.TotalFloors,
            FloorNumber = p.FloorNumber,
            HeatingType = p.HeatingType,
            BathroomCount = p.BathroomCount,
            ToiletCount = p.ToiletCount,
            KitchenType = p.KitchenType,
            HasBalcony = p.HasBalcony,
            HasElevator = p.HasElevator,
            ParkingType = p.ParkingType,
            Facade = p.Facade,
            IsFurnished = p.IsFurnished,
            HasFiberInternet = p.HasFiberInternet,
            UsageStatus = p.UsageStatus,
            IsInComplex = p.IsInComplex,
            ComplexName = p.ComplexName,
            EnergyRating = p.EnergyRating,
            DeedStatus = p.DeedStatus ?? "Kat Mülkiyeti",
            IsSubletAllowed = p.IsSubletAllowed
        };

        /// <summary>Formdaki değerleri ilana uygular (ekleme ve güncellemede ortak). Sistem alanlarına dokunmaz.</summary>
        public void ApplyTo(Property p)
        {
            p.Title = Title.Trim();
            p.Address = Address.Trim();
            p.District = VibeMap.CanonicalDistrict(District) ?? District.Trim();
            p.Neighborhood = string.IsNullOrWhiteSpace(Neighborhood) ? null : Neighborhood.Trim();
            p.Description = string.IsNullOrWhiteSpace(Description) ? Title.Trim() : Description.Trim();
            p.RentPrice = RentPrice;
            p.Dues = Dues;
            p.Deposit = Deposit;
            p.Latitude = Latitude;
            p.Longitude = Longitude;
            p.RoomCount = RoomCount;
            p.GrossSquareMeters = GrossSquareMeters;
            p.NetSquareMeters = NetSquareMeters;
            p.BuildingAge = BuildingAge;
            p.TotalFloors = TotalFloors;
            p.FloorNumber = FloorNumber;
            p.HeatingType = HeatingType;
            p.BathroomCount = BathroomCount;
            p.ToiletCount = ToiletCount;
            p.KitchenType = KitchenType;
            p.HasBalcony = HasBalcony;
            p.HasElevator = HasElevator;
            p.ParkingType = ParkingType;
            p.Facade = Facade;
            p.IsFurnished = IsFurnished;
            p.HasFiberInternet = HasFiberInternet;
            p.UsageStatus = UsageStatus;
            p.IsInComplex = IsInComplex;
            p.ComplexName = IsInComplex ? ComplexName?.Trim() : null;
            p.EnergyRating = string.IsNullOrEmpty(EnergyRating) ? null : EnergyRating;
            p.DeedStatus = DeedStatus;
            p.IsSubletAllowed = IsSubletAllowed;
        }

        public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
        {
            if (NetSquareMeters > GrossSquareMeters && GrossSquareMeters > 0)
                yield return new ValidationResult("Net m², brüt m²'den büyük olamaz.", new[] { nameof(NetSquareMeters) });
            if (FloorNumber > TotalFloors)
                yield return new ValidationResult("Bulunduğu kat, binanın kat sayısından büyük olamaz.", new[] { nameof(FloorNumber) });
            if (VibeMap.CanonicalDistrict(District) == null)
                yield return new ValidationResult("Lütfen listeden bir İstanbul ilçesi seçin.", new[] { nameof(District) });
            if (Phone.Normalize(ContactPhone) == null)
                yield return new ValidationResult("Telefon numarası 05XX XXX XX XX biçiminde olmalıdır.", new[] { nameof(ContactPhone) });
            if ((NewPhotos?.Count ?? 0) + (ExistingPhotoIds?.Count ?? 0) - (DeletePhotoIds?.Count ?? 0) > PropertyOptions.MaxPhotos)
                yield return new ValidationResult($"Bir ilana en fazla {PropertyOptions.MaxPhotos} fotoğraf eklenebilir.", new[] { nameof(NewPhotos) });
            if (IsInComplex && string.IsNullOrWhiteSpace(ComplexName))
                yield return new ValidationResult("Site içindeki ilanlar için site adı zorunludur.", new[] { nameof(ComplexName) });

            foreach (var (value, options, field) in new[]
            {
                (BuildingAge, PropertyOptions.BuildingAges, nameof(BuildingAge)),
                (HeatingType, PropertyOptions.HeatingTypes, nameof(HeatingType)),
                (KitchenType, PropertyOptions.KitchenTypes, nameof(KitchenType)),
                (ParkingType, PropertyOptions.ParkingTypeList, nameof(ParkingType)),
                (UsageStatus, PropertyOptions.UsageStatuses, nameof(UsageStatus)),
                (DeedStatus, PropertyOptions.DeedStatuses, nameof(DeedStatus)),
                (Facade, PropertyOptions.Facades, nameof(Facade))
            })
            {
                if (!options.Contains(value))
                    yield return new ValidationResult("Lütfen listeden geçerli bir seçim yapın.", new[] { field });
            }

            if (!string.IsNullOrEmpty(EnergyRating) && !PropertyOptions.EnergyRatings.Contains(EnergyRating))
                yield return new ValidationResult("Geçersiz enerji sınıfı.", new[] { nameof(EnergyRating) });
        }
    }
}
