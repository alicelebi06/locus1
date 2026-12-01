using System.Globalization;
using System.Text;

namespace Locus.Services
{
    /// <summary>
    /// İstanbul semt karakter haritası: her semt / ilçe için sessizlik, sosyal hareketlilik ve toplu taşıma erişimi (1–10).
    /// Ücretsiz bir "semt karakteri" API'si olmadığı için değerler Locus ekibinin yerel bilgisi ve kiracı yorumlarındaki
    /// izlenimlerle elle derlenmiştir (yaklaşık koordinat + yarıçap). İlanın puanları ilan sahibinden istenmez;
    /// konumdan bu harita ile atanır. Böylece aynı semtteki tüm ilanlar tutarlı değerlendirilir.
    /// </summary>
    public static class VibeMap
    {
        public const string Social = "Sosyal & hareketli";
        public const string Quiet = "Sessiz & sakin";
        public const string Balanced = "Dengeli";

        public record Zone(string Name, string District, double Lat, double Lng, double RadiusKm, int Quiet, int Social, int Transit, string Note);

        public record Vibe(string Area, string District, int Quiet, int Social, int Transit, string Category, string Note);

        /// <summary>Semt düzeyinde bölgeler (önce bunlara bakılır).</summary>
        public static readonly IReadOnlyList<Zone> Zones = new List<Zone>
        {
            // ---- Kadıköy: bütünüyle sosyal / hareketli
            new("Kadıköy Çarşı", "Kadıköy", 40.9905, 29.0270, 0.7, 2, 10, 10, "İskele, çarşı, barlar sokağı; gece geç saate kadar canlı"),
            new("Bahariye / Altıyol", "Kadıköy", 40.9862, 29.0310, 0.5, 2, 10, 9, "Bahariye Caddesi, sinemalar, kafeler"),
            new("Yeldeğirmeni", "Kadıköy", 40.9955, 29.0300, 0.5, 3, 9, 9, "Sanatçı mahallesi, kafeler, duvar resimleri"),
            new("Moda", "Kadıköy", 40.9820, 29.0255, 0.8, 4, 9, 8, "Sahil, kafeler ve barlar; hafta sonu kalabalık"),
            new("Fenerbahçe", "Kadıköy", 40.9735, 29.0400, 0.8, 5, 8, 7, "Park ve sahil yürüyüşü, kafeler"),
            new("Caddebostan", "Kadıköy", 40.9630, 29.0630, 1.0, 4, 9, 8, "Bağdat Caddesi ve sahil; çok hareketli"),
            new("Suadiye", "Kadıköy", 40.9585, 29.0830, 0.8, 5, 8, 8, "Bağdat Caddesi, sahil parkı"),
            new("Bostancı", "Kadıköy", 40.9540, 29.0960, 0.8, 4, 8, 9, "İskele, Marmaray, metro aktarması"),
            new("Göztepe", "Kadıköy", 40.9770, 29.0650, 0.9, 5, 8, 8, "Bağdat Caddesi'ne yakın, canlı"),
            new("Kozyatağı", "Kadıköy", 40.9750, 29.0930, 0.9, 5, 7, 9, "Metro ve iş merkezleri"),
            new("Acıbadem", "Kadıköy", 41.0030, 29.0450, 0.9, 5, 7, 8, "Hastaneler, metro, AVM"),
            new("Hasanpaşa / Fikirtepe", "Kadıköy", 40.9990, 29.0400, 0.7, 4, 7, 8, "Kentsel dönüşüm, merkeze yakın"),

            // ---- Üsküdar: merkez ve sahil hareketli, iç kesim sessiz
            new("Üsküdar Meydan / İskele", "Üsküdar", 41.0265, 29.0150, 0.8, 3, 9, 10, "Merkez, iskele, Marmaray ve metro; çok hareketli"),
            new("Salacak / Harem sahil", "Üsküdar", 41.0170, 29.0085, 0.8, 4, 8, 8, "Sahil şeridi, kafeler, gün batımı"),
            new("Kuzguncuk", "Üsküdar", 41.0360, 29.0310, 0.6, 5, 8, 7, "Boğaz kıyısı, kafeler ve butik mekânlar"),
            new("Beylerbeyi", "Üsküdar", 41.0450, 29.0440, 0.7, 5, 8, 6, "Sahil kafeleri, Boğaz"),
            new("Çengelköy", "Üsküdar", 41.0510, 29.0530, 0.8, 5, 8, 6, "Sahil kahvaltıcıları, hafta sonu kalabalık"),
            new("Altunizade", "Üsküdar", 41.0220, 29.0440, 0.9, 8, 4, 9, "Sessiz konut bölgesi; metrobüs ve metroya yakın"),
            new("Kısıklı", "Üsküdar", 41.0230, 29.0640, 0.9, 8, 3, 8, "Sakin konut bölgesi, metro durağı"),
            new("Burhaniye", "Üsküdar", 41.0370, 29.0520, 0.8, 9, 3, 6, "Yeşil ve sessiz konut bölgesi"),
            new("Bağlarbaşı", "Üsküdar", 41.0235, 29.0300, 0.6, 7, 5, 8, "Merkeze yakın ama sakin sokaklar"),
            new("Ünalan", "Üsküdar", 41.0100, 29.0590, 0.7, 6, 5, 8, "Metro ve metrobüs bağlantısı"),
            new("Çamlıca", "Üsküdar", 41.0275, 29.0700, 1.0, 8, 4, 6, "Yeşil alan, tepe; sakin"),
            new("Kandilli", "Üsküdar", 41.0750, 29.0620, 0.8, 7, 6, 5, "Boğaz kıyısı ama sakin"),

            // ---- Beşiktaş
            new("Beşiktaş Çarşı", "Beşiktaş", 41.0430, 29.0060, 0.7, 2, 10, 10, "Çarşı, iskele, öğrenci mekânları"),
            new("Abbasağa", "Beşiktaş", 41.0460, 29.0020, 0.5, 5, 8, 9, "Park çevresi, çarşıya yürüme mesafesi"),
            new("Ortaköy", "Beşiktaş", 41.0480, 29.0270, 0.6, 3, 10, 7, "Meydan, barlar, Boğaz; hafta sonu çok kalabalık"),
            new("Arnavutköy (Beşiktaş)", "Beşiktaş", 41.0670, 29.0430, 0.6, 6, 8, 6, "Boğaz kıyısı, meyhaneler"),
            new("Bebek", "Beşiktaş", 41.0770, 29.0440, 0.8, 5, 9, 6, "Sahil kafeleri, canlı"),
            new("Etiler", "Beşiktaş", 41.0800, 29.0330, 1.0, 5, 8, 7, "Nispetiye Caddesi, restoranlar"),
            new("Levent", "Beşiktaş", 41.0810, 29.0110, 1.0, 5, 7, 9, "İş merkezleri, metro"),
            new("Ulus / Akatlar", "Beşiktaş", 41.0720, 29.0300, 0.9, 7, 5, 6, "Yeşil ve sakin konut bölgesi"),

            // ---- Beyoğlu / Şişli
            new("Taksim / İstiklal", "Beyoğlu", 41.0350, 28.9810, 0.9, 1, 10, 10, "Kentin en hareketli noktası"),
            new("Cihangir", "Beyoğlu", 41.0320, 28.9840, 0.5, 4, 9, 9, "Kafeler, sanatçılar; Taksim'e yürüme"),
            new("Galata / Karaköy", "Beyoğlu", 41.0250, 28.9750, 0.7, 2, 10, 9, "Turistik, kafe ve galeriler"),
            new("Kasımpaşa", "Beyoğlu", 41.0400, 28.9660, 0.7, 4, 6, 7, "Merkeze yakın, yerel"),
            new("Nişantaşı", "Şişli", 41.0510, 28.9930, 0.8, 4, 9, 9, "Butikler, kafeler"),
            new("Mecidiyeköy", "Şişli", 41.0670, 28.9960, 0.8, 2, 8, 10, "Metro, metrobüs; yoğun trafik"),
            new("Bomonti", "Şişli", 41.0580, 28.9790, 0.6, 5, 8, 8, "Yeni projeler, etkinlik alanları"),
            new("Fulya", "Şişli", 41.0600, 29.0040, 0.6, 6, 6, 8, "Konut ağırlıklı, merkezi"),

            // ---- Sarıyer
            new("Maslak", "Sarıyer", 41.1090, 29.0200, 1.2, 5, 6, 9, "İş merkezleri; gündüz yoğun, akşam sakin"),
            new("Ayazağa", "Sarıyer", 41.1040, 29.0260, 1.0, 6, 5, 8, "Kampüs çevresi, öğrenci yurtları"),
            new("Reşitpaşa", "Sarıyer", 41.0950, 29.0430, 0.8, 7, 5, 6, "Öğrenci evleri, sakin"),
            new("Rumelihisarı", "Sarıyer", 41.0860, 29.0560, 0.7, 7, 6, 6, "Boğaz kıyısı, sakin"),
            new("Emirgan", "Sarıyer", 41.1040, 29.0540, 0.7, 6, 8, 6, "Korusu ve sahil kafeleri"),
            new("İstinye", "Sarıyer", 41.1120, 29.0570, 0.7, 6, 7, 6, "Sahil, AVM"),
            new("Yeniköy / Tarabya", "Sarıyer", 41.1280, 29.0630, 1.0, 7, 7, 5, "Boğaz, restoranlar"),
            new("Sarıyer Merkez", "Sarıyer", 41.1670, 29.0570, 0.9, 6, 7, 6, "Balıkçılar, iskele"),
            new("Zekeriyaköy", "Sarıyer", 41.1950, 29.0310, 1.5, 9, 3, 2, "Orman içi villalar; çok sakin"),

            // ---- Tarihi yarımada / Avrupa yakası diğer
            new("Sultanahmet", "Fatih", 41.0060, 28.9770, 0.8, 4, 8, 9, "Turistik, gündüz kalabalık"),
            new("Balat / Fener", "Fatih", 41.0290, 28.9480, 0.7, 5, 8, 7, "Renkli sokaklar, kafeler"),
            new("Aksaray / Laleli", "Fatih", 41.0100, 28.9550, 0.8, 2, 7, 10, "Çok yoğun ulaşım düğümü"),
            new("Bakırköy Merkez", "Bakırköy", 40.9790, 28.8720, 0.8, 4, 9, 10, "Çarşı, sahil, Marmaray ve metro"),
            new("Ataköy", "Bakırköy", 40.9810, 28.8510, 1.0, 7, 6, 8, "Planlı konut bölgesi, sahil"),
            new("Yeşilköy", "Bakırköy", 40.9610, 28.8220, 0.9, 8, 6, 8, "Sakin, bahçeli evler"),
            new("Florya", "Bakırköy", 40.9760, 28.7890, 0.9, 8, 5, 7, "Sahil, sakin"),

            // ---- Anadolu yakası diğer
            new("Batı Ataşehir", "Ataşehir", 40.9900, 29.1230, 1.0, 5, 7, 8, "Finans merkezi, AVM'ler"),
            new("Maltepe Sahil", "Maltepe", 40.9250, 29.1310, 1.0, 5, 7, 8, "Sahil parkı, Marmaray"),
            new("Kartal Merkez", "Kartal", 40.8890, 29.1870, 0.9, 4, 7, 9, "Metro, Marmaray, çarşı"),
            new("Anadoluhisarı / Kanlıca", "Beykoz", 41.0900, 29.0660, 1.0, 8, 6, 5, "Boğaz kıyısı, yoğurtçular; sakin"),
            new("Kavacık", "Beykoz", 41.0930, 29.0900, 0.9, 6, 5, 6, "Köprü bağlantısı, ofisler"),

            // ---- Şile
            new("Şile Merkez", "Şile", 41.1760, 29.6110, 1.0, 7, 5, 3, "İlçe merkezi, yazın hareketli"),
            new("Kumbaba", "Şile", 41.1800, 29.6040, 0.7, 8, 4, 3, "Sahil, kampüse yakın; kışın sakin"),
            new("Ağva", "Şile", 41.1370, 29.8570, 1.5, 10, 4, 1, "Doğa, nehir ve sahil; çok sakin"),
            new("Ocaklı / Şile köyleri", "Şile", 41.1690, 29.6240, 1.2, 10, 2, 2, "Köy, orman; araç gerekir")
        };

        /// <summary>İlçe varsayılanları (semt bölgesine düşmeyen ilanlar için): merkez koordinatı ve puanlar.</summary>
        public static readonly IReadOnlyList<Zone> Districts = new List<Zone>
        {
            new("Adalar", "Adalar", 40.8740, 29.1290, 0, 9, 3, 3, "Araçsız ada yaşamı"),
            new("Arnavutköy", "Arnavutköy", 41.1850, 28.7390, 0, 8, 2, 2, "Şehir dışı, gelişen bölge"),
            new("Ataşehir", "Ataşehir", 40.9840, 29.1070, 0, 6, 6, 7, "Karma konut ve iş"),
            new("Avcılar", "Avcılar", 40.9790, 28.7210, 0, 5, 6, 6, "Üniversite çevresi, metrobüs"),
            new("Bağcılar", "Bağcılar", 41.0390, 28.8560, 0, 3, 6, 7, "Yoğun yerleşim"),
            new("Bahçelievler", "Bahçelievler", 40.9980, 28.8610, 0, 4, 6, 8, "Yoğun, metrobüs ve metro"),
            new("Bakırköy", "Bakırköy", 40.9800, 28.8720, 0, 5, 8, 9, "Sahil, çarşı"),
            new("Başakşehir", "Başakşehir", 41.0930, 28.8020, 0, 7, 4, 6, "Site yaşamı"),
            new("Bayrampaşa", "Bayrampaşa", 41.0460, 28.9120, 0, 4, 5, 8, "Metro hattı"),
            new("Beşiktaş", "Beşiktaş", 41.0430, 29.0070, 0, 4, 9, 9, "Merkezi ve canlı"),
            new("Beykoz", "Beykoz", 41.1340, 29.0920, 0, 9, 3, 3, "Orman ve Boğaz; sakin"),
            new("Beylikdüzü", "Beylikdüzü", 40.9820, 28.6400, 0, 6, 5, 6, "Site yaşamı, metrobüs"),
            new("Beyoğlu", "Beyoğlu", 41.0370, 28.9770, 0, 2, 10, 9, "Kentin eğlence merkezi"),
            new("Büyükçekmece", "Büyükçekmece", 41.0210, 28.5850, 0, 7, 4, 4, "Göl ve sahil"),
            new("Çatalca", "Çatalca", 41.1430, 28.4610, 0, 9, 2, 2, "Kırsal"),
            new("Çekmeköy", "Çekmeköy", 41.0350, 29.1780, 0, 8, 3, 5, "Yeşil, sakin konut"),
            new("Esenler", "Esenler", 41.0430, 28.8760, 0, 4, 5, 6, "Otogar çevresi"),
            new("Esenyurt", "Esenyurt", 41.0340, 28.6800, 0, 4, 5, 5, "Yoğun yeni yerleşim"),
            new("Eyüpsultan", "Eyüpsultan", 41.0480, 28.9340, 0, 6, 5, 6, "Tarihi merkez ve yeni konutlar"),
            new("Fatih", "Fatih", 41.0190, 28.9400, 0, 3, 8, 9, "Tarihi yarımada"),
            new("Gaziosmanpaşa", "Gaziosmanpaşa", 41.0660, 28.9130, 0, 4, 5, 6, "Yoğun yerleşim"),
            new("Güngören", "Güngören", 41.0220, 28.8720, 0, 4, 5, 7, "Yoğun yerleşim"),
            new("Kadıköy", "Kadıköy", 40.9900, 29.0250, 0, 4, 9, 9, "Anadolu yakasının sosyal merkezi"),
            new("Kağıthane", "Kağıthane", 41.0810, 28.9730, 0, 5, 6, 7, "Merkeze yakın, dönüşen bölge"),
            new("Kartal", "Kartal", 40.8890, 29.1900, 0, 5, 6, 8, "Metro ve Marmaray"),
            new("Küçükçekmece", "Küçükçekmece", 41.0000, 28.7800, 0, 5, 5, 7, "Göl, Marmaray"),
            new("Maltepe", "Maltepe", 40.9350, 29.1300, 0, 6, 6, 8, "Sahil, Marmaray"),
            new("Pendik", "Pendik", 40.8770, 29.2330, 0, 6, 5, 7, "Marmaray, sahil"),
            new("Sancaktepe", "Sancaktepe", 41.0030, 29.2310, 0, 7, 3, 5, "Sakin konut"),
            new("Sarıyer", "Sarıyer", 41.1670, 29.0500, 0, 7, 5, 6, "Boğaz ve orman"),
            new("Silivri", "Silivri", 41.0740, 28.2470, 0, 8, 3, 3, "Şehir dışı sahil"),
            new("Sultanbeyli", "Sultanbeyli", 40.9680, 29.2620, 0, 6, 3, 4, "Konut ağırlıklı"),
            new("Sultangazi", "Sultangazi", 41.1060, 28.8680, 0, 5, 4, 5, "Konut ağırlıklı"),
            new("Şile", "Şile", 41.1760, 29.6130, 0, 9, 3, 2, "Sahil ve orman; şehir dışı"),
            new("Şişli", "Şişli", 41.0600, 28.9870, 0, 4, 8, 9, "Merkezi, iş ve alışveriş"),
            new("Tuzla", "Tuzla", 40.8160, 29.3000, 0, 7, 4, 6, "Sahil, üniversiteler"),
            new("Ümraniye", "Ümraniye", 41.0160, 29.1240, 0, 6, 5, 7, "Konut ve iş merkezleri"),
            new("Üsküdar", "Üsküdar", 41.0230, 29.0300, 0, 6, 6, 8, "Merkez hareketli, iç kesim sakin"),
            new("Zeytinburnu", "Zeytinburnu", 40.9940, 28.9040, 0, 4, 5, 8, "Metrobüs, sahil")
        };

        /// <summary>İlanın konumuna (ve varsa ilçe adına) göre semt karakterini bulur.</summary>
        public static Vibe Classify(double lat, double lng, string? district = null)
        {
            // 1) En yakın semt bölgesi (yarıçap içinde, yarıçapa göre normalize edilmiş en yakın)
            Zone? best = null;
            double bestRatio = double.MaxValue;
            foreach (var z in Zones)
            {
                var ratio = LocusScoring.DistanceKm(lat, lng, z.Lat, z.Lng) / z.RadiusKm;
                if (ratio < bestRatio) { bestRatio = ratio; best = z; }
            }

            var districtZone = FindDistrict(district) ?? NearestDistrict(lat, lng);

            if (best != null && bestRatio <= 1) return ToVibe(best, best.Name);

            // 2) Bölge sınırına yakınsa (1–1.6 yarıçap) ilçe ortalamasıyla harmanla
            if (best != null && bestRatio <= 1.6 && (districtZone == null || Fold(best.District) == Fold(districtZone.District)))
            {
                var w = (1.6 - bestRatio) / 0.6; // 1 → bölge, 0 → ilçe
                var d = districtZone ?? best;
                var blended = best with
                {
                    Quiet = (int)Math.Round(best.Quiet * w + d.Quiet * (1 - w)),
                    Social = (int)Math.Round(best.Social * w + d.Social * (1 - w)),
                    Transit = (int)Math.Round(best.Transit * w + d.Transit * (1 - w))
                };
                return ToVibe(blended, $"{best.Name} çevresi");
            }

            // 3) İlçe varsayılanı
            return districtZone != null
                ? ToVibe(districtZone, districtZone.District)
                : new Vibe("İstanbul", district ?? "", 5, 5, 5, Balanced, "Semt bilgisi bulunamadı");
        }

        public static string CategoryOf(int quiet, int social) =>
            social >= 7 && social >= quiet ? Social : quiet >= 7 && quiet > social ? Quiet : Balanced;

        /// <summary>Kullanıcının yazdığı ilçe adını listedeki resmi yazımına çevirir ("kadikoy" → "Kadıköy").</summary>
        public static string? CanonicalDistrict(string? text)
        {
            var f = Fold(text);
            if (f.Length == 0) return null;
            foreach (var d in Models.PropertyOptions.Districts)
                if (Fold(d) == f) return d;
            if (f == "eyup") return "Eyüpsultan";
            return null;
        }

        private static Zone? FindDistrict(string? district)
        {
            var canonical = CanonicalDistrict(district);
            return canonical == null ? null : Districts.FirstOrDefault(d => d.District == canonical);
        }

        private static Zone? NearestDistrict(double lat, double lng) =>
            Districts.MinBy(d => LocusScoring.DistanceKm(lat, lng, d.Lat, d.Lng));

        private static Vibe ToVibe(Zone z, string area) =>
            new(area, z.District, z.Quiet, z.Social, z.Transit, CategoryOf(z.Quiet, z.Social), z.Note);

        /// <summary>Türkçe karakterleri sadeleştirip küçük harfe çevirir (arama eşleştirmesi için): "Üsküdar" → "uskudar".</summary>
        public static string Fold(string? text)
        {
            if (string.IsNullOrWhiteSpace(text)) return string.Empty;
            var lower = text.Trim().ToLower(new CultureInfo("tr-TR"));
            var sb = new StringBuilder(lower.Length);
            foreach (var ch in lower)
            {
                sb.Append(ch switch
                {
                    'ı' => 'i', 'İ' => 'i', 'ş' => 's', 'ğ' => 'g', 'ü' => 'u', 'ö' => 'o', 'ç' => 'c', 'â' => 'a', 'î' => 'i', 'û' => 'u',
                    _ => ch
                });
            }
            return sb.ToString();
        }
    }
}
