namespace Locus.Tests.Unit
{
    /// <summary>İstanbul semt karakteri haritası (sessiz / sosyal / dengeli) ve ilçe adı eşleştirme.</summary>
    [Trait("Category", "Unit")]
    public class VibeMapTests
    {
        [Theory(DisplayName = "UT-14 · Semt sınıflandırması (gereksinimdeki örnekler)")]
        [InlineData(TestData.ModaLat, TestData.ModaLng, "Kadıköy", VibeMap.Social)]
        [InlineData(TestData.UskudarMeydanLat, TestData.UskudarMeydanLng, "Üsküdar", VibeMap.Social)]
        [InlineData(TestData.AltunizadeLat, TestData.AltunizadeLng, "Üsküdar", VibeMap.Quiet)]
        [InlineData(TestData.KisikliLat, TestData.KisikliLng, "Üsküdar", VibeMap.Quiet)]
        [InlineData(41.0370, 29.0520, "Üsküdar", VibeMap.Quiet)] // Burhaniye
        [InlineData(TestData.AgvaLat, TestData.AgvaLng, "Şile", VibeMap.Quiet)]
        public void Classify_KnownAreas(double lat, double lng, string district, string expectedCategory)
        {
            var v = VibeMap.Classify(lat, lng, district);
            Assert.Equal(expectedCategory, v.Category);
            Assert.Equal(district, v.District);
            Assert.InRange(v.Quiet, 1, 10);
            Assert.InRange(v.Social, 1, 10);
            Assert.InRange(v.Transit, 1, 10);
        }

        [Fact(DisplayName = "UT-15 · Bölge merkezindeki ilan bölge adını alır (Moda)")]
        public void Classify_ZoneCenter_ReturnsZoneName()
        {
            Assert.Equal("Moda", VibeMap.Classify(TestData.ModaLat, TestData.ModaLng, "Kadıköy").Area);
        }

        [Theory(DisplayName = "UT-16 · Kategori kuralı: sosyal ≥ 7 → sosyal, sessiz ≥ 7 → sessiz, aksi dengeli")]
        [InlineData(5, 5, VibeMap.Balanced)]
        [InlineData(8, 4, VibeMap.Quiet)]
        [InlineData(3, 9, VibeMap.Social)]
        [InlineData(7, 7, VibeMap.Social)]
        [InlineData(6, 6, VibeMap.Balanced)]
        public void CategoryOf_Rules(int quiet, int social, string expected)
        {
            Assert.Equal(expected, VibeMap.CategoryOf(quiet, social));
        }

        [Theory(DisplayName = "UT-17 · İlçe adı Türkçe karaktersiz / farklı yazımla da tanınır")]
        [InlineData("kadikoy", "Kadıköy")]
        [InlineData("KADIKÖY", "Kadıköy")]
        [InlineData("  Üsküdar ", "Üsküdar")]
        [InlineData("uskudar", "Üsküdar")]
        [InlineData("sisli", "Şişli")]
        [InlineData("eyup", "Eyüpsultan")]
        [InlineData("Eyüpsultan", "Eyüpsultan")]
        public void CanonicalDistrict_Recognizes(string input, string expected)
        {
            Assert.Equal(expected, VibeMap.CanonicalDistrict(input));
        }

        [Theory(DisplayName = "UT-18 · Listede olmayan ilçe reddedilir")]
        [InlineData("Paris")]
        [InlineData("")]
        [InlineData(null)]
        [InlineData("Kadıköy'; DROP TABLE Users;--")]
        public void CanonicalDistrict_RejectsUnknown(string? input)
        {
            Assert.Null(VibeMap.CanonicalDistrict(input));
        }

        [Theory(DisplayName = "UT-19 · Fold: Türkçe karakter sadeleştirme")]
        [InlineData("Üsküdar", "uskudar")]
        [InlineData("IŞIK", "isik")]
        [InlineData("İstanbul", "istanbul")]
        [InlineData("Çağlayan Göztepe", "caglayan goztepe")]
        [InlineData("   ", "")]
        public void Fold_SimplifiesTurkish(string input, string expected)
        {
            Assert.Equal(expected, VibeMap.Fold(input));
        }

        [Fact(DisplayName = "UT-20 · ApplyVibe ilçe boşsa konumdan ilçe atar")]
        public void ApplyVibe_FillsMissingDistrict()
        {
            var p = TestData.Listing(x => x.District = "");
            LocusScoring.ApplyVibe(p);
            Assert.Equal("Kadıköy", p.District);
            Assert.Equal(VibeMap.Social, p.VibeCategory);
        }
    }
}
