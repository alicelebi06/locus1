namespace Locus.Tests.Unit
{
    /// <summary>Detaylı filtre paneli (klasik emlak sitesi filtreleri).</summary>
    [Trait("Category", "Unit")]
    public class ListingFilterTests
    {
        private static Property Enriched(Action<Property>? configure = null)
        {
            var p = TestData.Listing(configure);
            LocusScoring.ApplyVibe(p);
            return p;
        }

        [Fact(DisplayName = "UT-31 · Boş filtre: etkin ölçüt 0, her ilan geçer")]
        public void EmptyFilter_MatchesEverything()
        {
            var f = new ListingFilter();
            Assert.Equal(0, f.ActiveCount);
            Assert.True(f.Matches(Enriched()));
        }

        [Fact(DisplayName = "UT-32 · Etkin ölçüt sayısı rozet için doğru sayılır")]
        public void ActiveCount_CountsSetCriteria()
        {
            var f = new ListingFilter
            {
                Rooms = new[] { "2+1" },
                MinPrice = 10000,
                Floor = "",                 // boş metin sayılmaz
                Heating = Array.Empty<string>(), // boş dizi sayılmaz
                Balcony = true
            };
            Assert.Equal(3, f.ActiveCount);
        }

        [Theory(DisplayName = "UT-33 · \"4+\" oda seçeneği 4 ve üzerini kapsar")]
        [InlineData("4+1", true)]
        [InlineData("5+1", true)]
        [InlineData("3+1", false)]
        [InlineData("1+0", false)]
        public void Rooms_FourPlus(string room, bool expected)
        {
            var f = new ListingFilter { Rooms = new[] { "4+" } };
            Assert.Equal(expected, f.Matches(Enriched(x => x.RoomCount = room)));
        }

        [Fact(DisplayName = "UT-34 · Isıtma tipi filtresi (yerden ısıtma)")]
        public void Heating_Filter()
        {
            var f = new ListingFilter { Heating = new[] { "Yerden Isıtma" } };
            Assert.True(f.Matches(Enriched(x => x.HeatingType = "Yerden Isıtma")));
            Assert.False(f.Matches(Enriched(x => x.HeatingType = "Soba")));
        }

        [Theory(DisplayName = "UT-35 · Kat filtreleri (giriş, ara, en üst, yüksek)")]
        [InlineData("ground", 0, 5, true)]
        [InlineData("ground", 2, 5, false)]
        [InlineData("notground", 0, 5, false)]
        [InlineData("notground", 1, 5, true)]
        [InlineData("middle", 2, 5, true)]
        [InlineData("middle", 5, 5, false)]
        [InlineData("middle", 0, 5, false)]
        [InlineData("top", 5, 5, true)]
        [InlineData("top", 4, 5, false)]
        [InlineData("high", 3, 5, true)]
        [InlineData("high", 2, 5, false)]
        public void Floor_Filters(string floor, int floorNumber, int totalFloors, bool expected)
        {
            var f = new ListingFilter { Floor = floor };
            Assert.Equal(expected, f.Matches(Enriched(x => { x.FloorNumber = floorNumber; x.TotalFloors = totalFloors; })));
        }

        [Theory(DisplayName = "UT-36 · Otopark filtreleri")]
        [InlineData("any", ParkingTypes.None, false)]
        [InlineData("any", ParkingTypes.Open, true)]
        [InlineData("open", ParkingTypes.Closed, false)]
        [InlineData("closed", ParkingTypes.Closed, true)]
        public void Parking_Filters(string parking, string type, bool expected)
        {
            var f = new ListingFilter { Parking = parking };
            Assert.Equal(expected, f.Matches(Enriched(x => x.ParkingType = type)));
        }

        [Fact(DisplayName = "UT-37 · m², aidat ve depozito aralıkları")]
        public void Ranges()
        {
            var f = new ListingFilter { MinM2 = 60, MaxM2 = 80, MaxDues = 1000, MaxDeposit = 30000 };
            Assert.True(f.Matches(Enriched()));                               // 75 m², 500 TL, 25.000 TL
            Assert.False(f.Matches(Enriched(x => x.NetSquareMeters = 50)));
            Assert.False(f.Matches(Enriched(x => x.NetSquareMeters = 90)));
            Assert.False(f.Matches(Enriched(x => x.Dues = 1500)));
            Assert.False(f.Matches(Enriched(x => x.Deposit = 50000)));
        }

        [Fact(DisplayName = "UT-38 · Semt karakteri filtresi (sessiz / sosyal)")]
        public void Vibe_Filter()
        {
            var quietOnly = new ListingFilter { Vibe = new[] { "quiet" } };
            var altunizade = Enriched(x => { x.Latitude = TestData.AltunizadeLat; x.Longitude = TestData.AltunizadeLng; x.District = "Üsküdar"; });
            Assert.True(quietOnly.Matches(altunizade));
            Assert.False(quietOnly.Matches(Enriched())); // Moda: sosyal
        }

        [Fact(DisplayName = "UT-39 · Enerji sınıfı girilmemiş ilan, enerji filtresinde elenir")]
        public void Energy_MissingRatingExcluded()
        {
            var f = new ListingFilter { Energy = new[] { "A", "B" } };
            Assert.False(f.Matches(Enriched(x => x.EnergyRating = null)));
            Assert.True(f.Matches(Enriched(x => x.EnergyRating = "B")));
        }

        [Fact(DisplayName = "UT-40 · Onay kutuları (balkon, asansör, eşyalı, fotoğraflı, boş)")]
        public void Checkboxes()
        {
            Assert.False(new ListingFilter { Balcony = true }.Matches(Enriched(x => x.HasBalcony = false)));
            Assert.False(new ListingFilter { Elevator = true }.Matches(Enriched(x => x.HasElevator = false)));
            Assert.False(new ListingFilter { Furnished = false }.Matches(Enriched(x => x.IsFurnished = true)));
            Assert.False(new ListingFilter { WithPhotos = true }.Matches(Enriched(x => x.ImageUrl = null)));
            Assert.True(new ListingFilter { WithPhotos = true }.Matches(Enriched(x => x.ImageUrl = "/uploads/properties/1/a.jpg")));
            Assert.False(new ListingFilter { Vacant = true }.Matches(Enriched(x => x.UsageStatus = "Kiracılı")));
        }
    }
}
