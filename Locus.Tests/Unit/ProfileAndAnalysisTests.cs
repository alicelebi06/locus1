using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace Locus.Tests.Unit
{
    /// <summary>Karakter analizi (UserProfile), hedef konum, yorum özeti, risk analizi ve öneri motoru.</summary>
    [Trait("Category", "Unit")]
    public class ProfileAndAnalysisTests
    {
        // ------------------------------------------------------------ UserProfile / Campus
        [Fact(DisplayName = "UT-53 · Bilinmeyen anket değerleri güvenli varsayılanlara döner")]
        public void UserProfile_NormalizesUnknownValues()
        {
            var p = UserProfile.From("olmayan-kampus", "Bisiklet", "Bilinmiyor", "Öğlen", "Çok");
            Assert.Equal(Campus.Default.Key, p.TargetKey);
            Assert.Equal(TransportModes.Transit, p.TransportMode);
            Assert.Equal(Lifestyles.Quiet, p.Lifestyle);
            Assert.Equal(Schedules.EarlyBird, p.Schedule);
            Assert.Equal(LightLevels.Medium, p.LightSensitivity);
        }

        [Fact(DisplayName = "UT-54 · Eski \"Transit\" yaşam tarzı \"Sadece Barınma\"ya çevrilir")]
        public void UserProfile_LegacyTransitLifestyle()
        {
            Assert.Equal(Lifestyles.Shelter, UserProfile.From(null, null, "Transit").Lifestyle);
        }

        [Fact(DisplayName = "UT-55 · İstanbul içinden aranan özel hedef kampüs listesinin yerine geçer")]
        public void UserProfile_CustomTargetInsideIstanbul()
        {
            var p = UserProfile.From("itu-ayazaga", null, null, targetName: "Kadıköy Rıhtım", targetLat: 40.9915, targetLng: 29.0240);
            Assert.Equal(Campus.CustomKey, p.TargetKey);
            Assert.Equal("Kadıköy Rıhtım", p.Target.Name);
            Assert.Equal(40.9915, p.Target.Lat, 6);
        }

        [Fact(DisplayName = "UT-56 · İstanbul dışındaki özel hedef reddedilir, kampüs kullanılır")]
        public void UserProfile_CustomTargetOutsideIstanbulRejected()
        {
            var p = UserProfile.From("bogazici-guney", null, null, targetName: "Ankara Kızılay", targetLat: 39.92, targetLng: 32.85);
            Assert.Equal("bogazici-guney", p.TargetKey);
            Assert.Equal("Boğaziçi Üniversitesi Güney Kampüs", p.Target.Name);
        }

        [Fact(DisplayName = "UT-57 · Hedef adı 120 karakterle sınırlanır, boş ad varsayılan metni alır")]
        public void Campus_Custom_NameLimits()
        {
            Assert.Equal(120, Campus.Custom(new string('x', 300), 41.0, 29.0)!.Name.Length);
            Assert.Equal("Seçtiğin hedef", Campus.Custom("  ", 41.0, 29.0)!.Name);
            Assert.Null(Campus.Custom("Eksik", 41.0, null));
        }

        [Fact(DisplayName = "UT-58 · Profil JSON'a yazılıp geri okunabilir; bozuk JSON null döner")]
        public void UserProfile_JsonRoundTrip()
        {
            var original = UserProfile.From("marmara-goztepe", TransportModes.Car, Lifestyles.Social, Schedules.NightOwl, LightLevels.High);
            var back = UserProfile.FromJson(original.ToJson());

            Assert.NotNull(back);
            Assert.Equal(original.TargetKey, back!.TargetKey);
            Assert.Equal(original.TransportMode, back.TransportMode);
            Assert.Equal(original.Lifestyle, back.Lifestyle);
            Assert.Equal(original.Schedule, back.Schedule);
            Assert.Equal(original.LightSensitivity, back.LightSensitivity);
            Assert.Null(UserProfile.FromJson("{bozuk json"));
            Assert.Null(UserProfile.FromJson(null));
        }

        // ------------------------------------------------------------ ReviewSummary
        [Fact(DisplayName = "UT-59 · Ağırlıklı puan: genel %40, ev sahibi %30, ısınma %15, temizlik %15")]
        public void ReviewSummary_WeightedAverage()
        {
            var reviews = new List<PropertyReview>
            {
                new() { Rating = 5, LandlordRating = 4, HeatingRating = 3, CleanlinessRating = 5 }, // 2,0 + 1,2 + 0,45 + 0,75 = 4,4
                new() { Rating = 3, LandlordRating = 3, HeatingRating = 3, CleanlinessRating = 3 }  // 3,0
            };
            var s = ReviewSummary.From(reviews);
            Assert.Equal(2, s.Count);
            Assert.Equal(3.7, s.Weighted, 6);
            Assert.Equal(4.0, s.Overall, 6);
            Assert.Equal(3.5, s.Landlord, 6);
            Assert.Same(ReviewSummary.Empty, ReviewSummary.From(new List<PropertyReview>()));
        }

        // ------------------------------------------------------------ PropertyAnalyzer
        [Fact(DisplayName = "UT-60 · Risk analizi: 4. kat + asansörsüz ilan uyarı alır")]
        public void Analyzer_FlagsNoElevator()
        {
            var text = PropertyAnalyzer.Analyze(TestData.Listing(x => { x.FloorNumber = 4; x.HasElevator = false; }));
            Assert.Contains("asansör bulunmuyor", text);
        }

        [Fact(DisplayName = "UT-61 · Risk analizi: sobalı ısıtma riski, fiber fırsatı")]
        public void Analyzer_StoveAndFiber()
        {
            var text = PropertyAnalyzer.Analyze(TestData.Listing(x => x.HeatingType = "Soba"));
            Assert.Contains("Sobalı ısıtma", text);
            Assert.Contains("fiber internet", text);
        }

        [Fact(DisplayName = "UT-62 · Risk analizi en fazla 5 madde ve en fazla 2 risk üretir")]
        public void Analyzer_AtMostFiveLines()
        {
            var worst = TestData.Listing(x =>
            {
                x.FloorNumber = 4; x.HasElevator = false; x.HasFiberInternet = false; x.HeatingType = "Soba";
                x.BuildingAge = "16+"; x.EnergyRating = "G"; x.Deposit = 100000; x.Description = "Gürültü olabilir, metro yok.";
            });
            var lines = PropertyAnalyzer.Analyze(worst).Split('\n');
            Assert.InRange(lines.Length, 1, 5);
            Assert.True(lines.Count(l => l.Contains("⚠️")) <= 2);
            Assert.All(lines, l => Assert.StartsWith("- ", l));
        }

        [Fact(DisplayName = "UT-63 · Açıklaması boş ilan da analiz edilir (hata vermez)")]
        public void Analyzer_EmptyDescription()
        {
            var text = PropertyAnalyzer.Analyze(TestData.Listing(x => x.Description = ""));
            Assert.False(string.IsNullOrWhiteSpace(text));
        }

        // ------------------------------------------------------------ RecommendationService (kural tabanlı)
        private static RecommendationService Recommender() =>
            new(new HttpClient(), new MemoryCache(new MemoryCacheOptions()), Options.Create(new AiOptions()),
                NullLogger<RecommendationService>.Instance);

        private static List<Property> Candidates(UserProfile profile)
        {
            var list = new List<Property>
            {
                TestData.Listing(x => { x.PropertyId = 1; x.Title = "Moda"; }),
                TestData.Listing(x => { x.PropertyId = 2; x.Title = "Altunizade"; x.District = "Üsküdar"; x.Latitude = TestData.AltunizadeLat; x.Longitude = TestData.AltunizadeLng; }),
                TestData.Listing(x => { x.PropertyId = 3; x.Title = "Kısıklı"; x.District = "Üsküdar"; x.Latitude = TestData.KisikliLat; x.Longitude = TestData.KisikliLng; }),
                TestData.Listing(x => { x.PropertyId = 4; x.Title = "Üsküdar Meydan"; x.District = "Üsküdar"; x.Latitude = TestData.UskudarMeydanLat; x.Longitude = TestData.UskudarMeydanLng; }),
                TestData.Listing(x => { x.PropertyId = 5; x.Title = "Ağva"; x.District = "Şile"; x.Latitude = TestData.AgvaLat; x.Longitude = TestData.AgvaLng; }),
                TestData.Listing(x => { x.PropertyId = 6; x.Title = "Moda 2"; x.RentPrice = 32000; })
            };
            foreach (var p in list) LocusScoring.Enrich(p, profile);
            return list;
        }

        [Fact(DisplayName = "UT-64 · Ücretsiz öneri motoru en fazla 3 farklı ilan önerir")]
        public void Recommend_AtMostThreeDistinct()
        {
            var profile = TestData.Profile();
            var result = Recommender().Recommend(Candidates(profile), profile);

            Assert.Equal("rules", result.Source);
            Assert.Equal(3, result.Picks.Count);
            Assert.Equal(3, result.Picks.Select(p => p.PropertyId).Distinct().Count());
            Assert.All(result.Picks, p => Assert.NotEmpty(p.Reasons));
            Assert.False(Recommender().AiEnabled); // API anahtarı yoksa ücretli servis çağrılmaz
        }

        [Fact(DisplayName = "UT-65 · Sessiz profil sessiz semti, sosyal profil sosyal semti öne çıkarır")]
        public void Recommend_FollowsLifestyle()
        {
            var quietProfile = TestData.Profile(Lifestyles.Quiet);
            var quietTwo = Candidates(quietProfile).Where(p => p.PropertyId is 1 or 2).ToList(); // Moda vs Altunizade
            Assert.Equal(2, Recommender().Recommend(quietTwo, quietProfile).Picks[0].PropertyId);

            var socialProfile = TestData.Profile(Lifestyles.Social);
            var socialTwo = Candidates(socialProfile).Where(p => p.PropertyId is 1 or 2).ToList();
            Assert.Equal(1, Recommender().Recommend(socialTwo, socialProfile).Picks[0].PropertyId);
        }

        [Fact(DisplayName = "UT-66 · İlan yoksa öneri yerine açıklayıcı mesaj döner")]
        public void Recommend_EmptyList()
        {
            var result = Recommender().Recommend(new List<Property>(), TestData.Profile());
            Assert.Empty(result.Picks);
            Assert.Contains("bulunamadı", result.Summary);
        }
    }
}
