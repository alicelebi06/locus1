namespace Locus.Tests.Unit
{
    /// <summary>Serbest metin arama ayrıştırıcısı ("Kadıköy 2+1 eşyalı 30 bin altı" gibi).</summary>
    [Trait("Category", "Unit")]
    public class SearchQueryTests
    {
        /// <summary>Semt puanları atanmış örnek ilan (Matches bunu bekler).</summary>
        private static Property Enriched(Action<Property>? configure = null)
        {
            var p = TestData.Listing(configure);
            LocusScoring.ApplyVibe(p);
            return p;
        }

        [Fact(DisplayName = "UT-21 · Boş arama hiçbir ölçüt üretmez ve her ilanla eşleşir")]
        public void Parse_Empty()
        {
            var q = SearchQuery.Parse("", null);
            Assert.True(q.IsEmpty);
            Assert.True(q.Matches(Enriched()));
        }

        [Fact(DisplayName = "UT-22 · \"Kadıköy 2+1 eşyalı balkonlu 30 bin altı\" doğru ayrıştırılır")]
        public void Parse_FullSentence()
        {
            var q = SearchQuery.Parse("Kadıköy 2+1 eşyalı balkonlu 30 bin altı", null);

            Assert.Contains("Kadıköy", q.Districts);
            Assert.Contains("2+1", q.Rooms);
            Assert.Equal(30000m, q.MaxPrice);
            Assert.Null(q.MinPrice);
            Assert.Equal("d:Kadıköy", q.Chips[0]);
            Assert.Contains("Eşyalı", q.Chips);
            Assert.Contains("Balkonlu", q.Chips);
            Assert.DoesNotContain(q.Chips, c => c.StartsWith("w:"));
        }

        [Fact(DisplayName = "UT-23 · Ayrıştırılan sorgu uygun ilanla eşleşir, uymayanları eler")]
        public void Matches_AppliesAllCriteria()
        {
            var q = SearchQuery.Parse("Kadıköy 2+1 eşyalı balkonlu 30 bin altı", null);

            Assert.True(q.Matches(Enriched()));
            Assert.False(q.Matches(Enriched(x => x.RentPrice = 35000)));
            Assert.False(q.Matches(Enriched(x => x.RoomCount = "3+1")));
            Assert.False(q.Matches(Enriched(x => x.IsFurnished = false)));
            Assert.False(q.Matches(Enriched(x => x.HasBalcony = false)));
            Assert.False(q.Matches(Enriched(x => { x.District = "Üsküdar"; x.Latitude = TestData.AltunizadeLat; x.Longitude = TestData.AltunizadeLng; })));
        }

        [Theory(DisplayName = "UT-24 · Fiyat ifadeleri (üst / alt sınır)")]
        [InlineData("25.000 TL'ye kadar", 25000, null)]
        [InlineData("max 30k", 30000, null)]
        [InlineData("en fazla 18000", 18000, null)]
        [InlineData("20 bin üstü", null, 20000)]
        [InlineData("en az 15 bin", null, 15000)]
        public void Parse_PriceExpressions(string text, int? max, int? min)
        {
            var q = SearchQuery.Parse(text, null);
            Assert.Equal(max, q.MaxPrice is { } a ? (int?)a : null);
            Assert.Equal(min, q.MinPrice is { } b ? (int?)b : null);
        }

        [Fact(DisplayName = "UT-25 · \"stüdyo\" 1+0 olarak anlaşılır")]
        public void Parse_Studio()
        {
            var q = SearchQuery.Parse("stüdyo", null);
            Assert.Contains("1+0", q.Rooms);
            Assert.Contains("Stüdyo", q.Chips);
        }

        [Fact(DisplayName = "UT-26 · İlçe açılır listeden de gelebilir")]
        public void Parse_DistrictParameter()
        {
            var q = SearchQuery.Parse(null, "kadikoy");
            Assert.Contains("Kadıköy", q.Districts);
            Assert.Equal("d:Kadıköy", Assert.Single(q.Chips));
        }

        [Fact(DisplayName = "UT-27 · Geçersiz ilçe parametresi yok sayılır")]
        public void Parse_InvalidDistrictParameterIgnored()
        {
            Assert.True(SearchQuery.Parse(null, "Paris").IsEmpty);
        }

        [Fact(DisplayName = "UT-28 · Özellik kelimeleri filtreye dönüşür (yerden ısıtma)")]
        public void Parse_FeatureKeyword()
        {
            var q = SearchQuery.Parse("yerden ısıtma", null);
            Assert.Contains("Yerden ısıtma", q.Chips);
            Assert.True(q.Matches(Enriched(x => x.HeatingType = "Yerden Isıtma")));
            Assert.False(q.Matches(Enriched(x => x.HeatingType = "Kombi (Doğalgaz)")));
        }

        [Fact(DisplayName = "UT-29 · Serbest kelime ek toleransıyla aranır (\"kampüse\" → \"kampüs\")")]
        public void Parse_FreeWordWithSuffix()
        {
            var q = SearchQuery.Parse("kampüse yakın", null);
            Assert.Contains("w:kampuse", q.Chips);
            Assert.True(q.Matches(Enriched(x => x.Description = "Kampüs yürüme mesafesinde.")));
            Assert.False(q.Matches(Enriched(x => x.Description = "Sahile yakın.")));
        }

        [Theory(DisplayName = "UT-30 · Zararlı girdi (SQL / HTML) hata vermez, yalnızca metin olarak aranır")]
        [InlineData("'; DROP TABLE Properties; --")]
        [InlineData("<script>alert('x')</script>")]
        [InlineData("1+1 OR 1=1")]
        public void Parse_MaliciousInputIsHarmless(string text)
        {
            var q = SearchQuery.Parse(text, null);
            Assert.False(q.Matches(Enriched())); // eşleşen metin yok, istisna da yok
        }
    }
}
