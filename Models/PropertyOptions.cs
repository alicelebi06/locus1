namespace Locus.Models
{
    /// <summary>İlan formundaki seçim listeleri (Sahibinden kategorileriyle uyumlu).</summary>
    public static class PropertyOptions
    {
        public static readonly string[] RoomCounts = { "1+0", "1+1", "2+0", "2+1", "3+1", "4+1", "5+1" };

        /// <summary>İstanbul'un 39 ilçesi (alfabetik).</summary>
        public static readonly string[] Districts =
        {
            "Adalar", "Arnavutköy", "Ataşehir", "Avcılar", "Bağcılar", "Bahçelievler", "Bakırköy", "Başakşehir", "Bayrampaşa",
            "Beşiktaş", "Beykoz", "Beylikdüzü", "Beyoğlu", "Büyükçekmece", "Çatalca", "Çekmeköy", "Esenler", "Esenyurt",
            "Eyüpsultan", "Fatih", "Gaziosmanpaşa", "Güngören", "Kadıköy", "Kağıthane", "Kartal", "Küçükçekmece", "Maltepe",
            "Pendik", "Sancaktepe", "Sarıyer", "Silivri", "Sultanbeyli", "Sultangazi", "Şile", "Şişli", "Tuzla", "Ümraniye",
            "Üsküdar", "Zeytinburnu"
        };

        /// <summary>Fotoğraflara verilebilecek oda etiketleri.</summary>
        public static readonly string[] PhotoRoomTypes =
        {
            "Salon", "Yatak Odası", "Çocuk / Çalışma Odası", "Mutfak", "Banyo", "Tuvalet (WC)", "Balkon / Teras",
            "Antre / Koridor", "Bina / Dış Cephe", "Manzara", "Bahçe", "Diğer"
        };

        public const int MaxPhotos = 20;
        public static readonly string[] BuildingAges = { "0", "1-5", "6-10", "11-15", "16+" };
        public static readonly string[] HeatingTypes = { "Kombi (Doğalgaz)", "Merkezi", "Merkezi (Pay Ölçer)", "Klima", "Yerden Isıtma", "Soba" };
        public static readonly string[] KitchenTypes = { "Kapalı", "Açık" };
        public static readonly string[] ParkingTypeList = { ParkingTypes.Open, ParkingTypes.Closed, ParkingTypes.None };
        public static readonly string[] UsageStatuses = { "Boş", "Kiracılı", "Mülk Sahibi Oturuyor" };
        public static readonly string[] EnergyRatings = { "A", "B", "C", "D", "E", "F", "G" };
        public static readonly string[] DeedStatuses = { "Kat Mülkiyeti", "Kat İrtifakı", "Hisseli Tapu", "Müstakil Tapulu", "Arsa Tapulu" };
        public static readonly string[] Facades = { "North", "East", "South", "West" };

        public static string FacadeTr(string facade) => facade switch
        {
            "North" => "Kuzey",
            "East" => "Doğu",
            "West" => "Batı",
            _ => "Güney"
        };
    }

    public static class ParkingTypes
    {
        public const string Open = "Açık Otopark";
        public const string Closed = "Kapalı Otopark";
        public const string None = "Yok";
    }
}
