using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.FileProviders;

namespace Locus.Tests
{
    /// <summary>Testlerde kullanılan örnek veriler (veritabanı gerektirmez).</summary>
    public static class TestData
    {
        // Gerçek İstanbul koordinatları (yaklaşık)
        public const double ModaLat = 40.9820, ModaLng = 29.0255;            // Kadıköy · Moda (sosyal)
        public const double AltunizadeLat = 41.0220, AltunizadeLng = 29.0440; // Üsküdar · Altunizade (sessiz)
        public const double KisikliLat = 41.0230, KisikliLng = 29.0640;       // Üsküdar · Kısıklı (sessiz)
        public const double UskudarMeydanLat = 41.0265, UskudarMeydanLng = 29.0150; // Üsküdar merkez (sosyal)
        public const double AgvaLat = 41.1370, AgvaLng = 29.8570;             // Şile · Ağva (çok sessiz)

        /// <summary>Varsayılanları makul, istenen alanları değiştirilebilen örnek ilan.</summary>
        public static Property Listing(Action<Property>? configure = null)
        {
            var p = new Property
            {
                PropertyId = 1,
                LandlordId = 1,
                Title = "Test ilanı",
                Description = "Metroya yakın, aidat dahil.",
                Address = "Caferağa, Kadıköy / İstanbul",
                District = "Kadıköy",
                Neighborhood = "Caferağa",
                RentPrice = 25000,
                Deposit = 25000,
                Dues = 500,
                EstimatedUtilities = 1500,
                Latitude = ModaLat,
                Longitude = ModaLng,
                Facade = "South",
                RoomCount = "2+1",
                GrossSquareMeters = 90,
                NetSquareMeters = 75,
                BuildingAge = "6-10",
                TotalFloors = 5,
                FloorNumber = 2,
                HeatingType = "Kombi (Doğalgaz)",
                BathroomCount = 1,
                ToiletCount = 1,
                KitchenType = "Kapalı",
                HasBalcony = true,
                HasElevator = true,
                ParkingType = ParkingTypes.None,
                IsFurnished = true,
                HasFiberInternet = true,
                UsageStatus = "Boş",
                EnergyRating = "C",
                DeedStatus = "Kat Mülkiyeti",
                CreatedAt = new DateTime(2026, 9, 1)
            };
            configure?.Invoke(p);
            return p;
        }

        /// <summary>Tüm doğrulamalardan geçen ilan formu.</summary>
        public static PropertyCreateModel ValidListingForm(Action<PropertyCreateModel>? configure = null)
        {
            var m = new PropertyCreateModel
            {
                Title = "Moda'da 2+1 test dairesi",
                Address = "Caferağa Mah., Kadıköy / İstanbul",
                District = "Kadıköy",
                Neighborhood = "Caferağa",
                ContactPhone = "0532 418 27 63",
                Latitude = ModaLat,
                Longitude = ModaLng,
                RentPrice = 25000,
                Dues = 500,
                Deposit = 25000,
                Description = "Test açıklaması",
                GrossSquareMeters = 90,
                NetSquareMeters = 75,
                RoomCount = "2+1",
                BuildingAge = "6-10",
                TotalFloors = 5,
                FloorNumber = 2,
                HeatingType = "Kombi (Doğalgaz)",
                BathroomCount = 1,
                ToiletCount = 1,
                KitchenType = "Kapalı",
                ParkingType = ParkingTypes.None,
                Facade = "South",
                UsageStatus = "Boş",
                DeedStatus = "Kat Mülkiyeti",
                EnergyRating = "C"
            };
            configure?.Invoke(m);
            return m;
        }

        public static UserProfile Profile(string lifestyle = Lifestyles.Quiet, string mode = TransportModes.Transit,
                                          string schedule = Schedules.EarlyBird, string light = LightLevels.Medium,
                                          string target = "marmara-goztepe") =>
            UserProfile.From(target, mode, lifestyle, schedule, light);

        // Küçük ama geçerli görsel dosya başlıkları (dosya imzası testleri için)
        public static readonly byte[] PngBytes =
        {
            0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0x00, 0x00, 0x00, 0x0D, 0x49, 0x48, 0x44, 0x52,
            0x00, 0x00, 0x00, 0x01, 0x00, 0x00, 0x00, 0x01, 0x08, 0x02, 0x00, 0x00, 0x00, 0x90, 0x77, 0x53,
            0xDE, 0x00, 0x00, 0x00, 0x0C, 0x49, 0x44, 0x41, 0x54, 0x78, 0x9C, 0x63, 0xF8, 0x62, 0x1F, 0x07,
            0x00, 0x03, 0xBC, 0x01, 0x92, 0x6B, 0xBF, 0xBC, 0x8D, 0x00, 0x00, 0x00, 0x00, 0x49, 0x45, 0x4E,
            0x44, 0xAE, 0x42, 0x60, 0x82
        };
        public static readonly byte[] JpegHeader = { 0xFF, 0xD8, 0xFF, 0xE0, 0x00, 0x10, 0x4A, 0x46, 0x49, 0x46, 0x00, 0x01 };
    }

    /// <summary>Birim testlerinde PhotoService için basit web ortamı.</summary>
    public sealed class FakeWebHostEnvironment : IWebHostEnvironment
    {
        public FakeWebHostEnvironment(string root)
        {
            ContentRootPath = root;
            WebRootPath = root;
            ContentRootFileProvider = new PhysicalFileProvider(root);
            WebRootFileProvider = ContentRootFileProvider;
        }

        public string WebRootPath { get; set; }
        public IFileProvider WebRootFileProvider { get; set; }
        public string ApplicationName { get; set; } = "Locus";
        public IFileProvider ContentRootFileProvider { get; set; }
        public string ContentRootPath { get; set; }
        public string EnvironmentName { get; set; } = "Development";
    }
}
