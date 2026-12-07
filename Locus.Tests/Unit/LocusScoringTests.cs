namespace Locus.Tests.Unit
{
    /// <summary>Ulaşım süresi, aylık maliyet ve uyum skoru hesapları (LocusScoring).</summary>
    [Trait("Category", "Unit")]
    public class LocusScoringTests
    {
        /// <summary>Hedefi ilanla aynı noktaya koyar: mesafe 0 olduğundan süreler yalnızca sabit paylardan oluşur.</summary>
        private static UserProfile SameSpotProfile(string mode) =>
            UserProfile.From(null, mode, Lifestyles.Quiet, targetName: "Test hedefi",
                             targetLat: TestData.ModaLat, targetLng: TestData.ModaLng);

        [Fact(DisplayName = "UT-01 · Aynı nokta arası mesafe 0 km")]
        public void DistanceKm_SamePoint_IsZero()
        {
            Assert.Equal(0, LocusScoring.DistanceKm(41.0, 29.0, 41.0, 29.0), 6);
        }

        [Fact(DisplayName = "UT-02 · 1 derece enlem yaklaşık 111,2 km (Haversine)")]
        public void DistanceKm_OneDegreeLatitude_IsAbout111Km()
        {
            var km = LocusScoring.DistanceKm(41.0, 29.0, 42.0, 29.0);
            Assert.InRange(km, 111.0, 111.4);
        }

        [Fact(DisplayName = "UT-03 · Mesafe simetriktir (A→B = B→A)")]
        public void DistanceKm_IsSymmetric()
        {
            var ab = LocusScoring.DistanceKm(TestData.ModaLat, TestData.ModaLng, TestData.AltunizadeLat, TestData.AltunizadeLng);
            var ba = LocusScoring.DistanceKm(TestData.AltunizadeLat, TestData.AltunizadeLng, TestData.ModaLat, TestData.ModaLng);
            Assert.Equal(ab, ba, 9);
            Assert.InRange(ab, 4.0, 6.0); // Moda – Altunizade kuş uçuşu ~4,8 km
        }

        [Theory(DisplayName = "UT-04 · Tahmini fatura m² aralığına göre atanır")]
        [InlineData(0, 1500)]
        [InlineData(35, 1000)]
        [InlineData(40, 1000)]
        [InlineData(41, 1500)]
        [InlineData(70, 1500)]
        [InlineData(71, 1900)]
        [InlineData(100, 1900)]
        [InlineData(101, 2400)]
        public void EstimateUtilities_UsesSquareMeterBands(int m2, int expected)
        {
            Assert.Equal(expected, LocusScoring.EstimateUtilities(m2));
        }

        [Fact(DisplayName = "UT-05 · Yürüme: mesafe 0 ise süre 0 dk, ulaşım gideri 0 TL")]
        public void Enrich_Walk_ZeroDistance()
        {
            var p = TestData.Listing();
            LocusScoring.Enrich(p, SameSpotProfile(TransportModes.Walk));
            Assert.Equal(0, p.CommuteMinutes);
            Assert.Equal(0, p.MonthlyTransportCost);
        }

        [Fact(DisplayName = "UT-06 · Toplu taşıma: 8 dk bekleme payı, aylık 35 TL × 2 × 22 gün = 1.540 TL")]
        public void Enrich_Transit_AddsWaitAndMonthlyFare()
        {
            var p = TestData.Listing();
            LocusScoring.Enrich(p, SameSpotProfile(TransportModes.Transit));
            Assert.Equal(8, p.CommuteMinutes);
            Assert.Equal(1540m, p.MonthlyTransportCost);
            Assert.Equal(25000m + 500m + 1500m + 1540m, p.TotalMonthlyCost);
        }

        [Fact(DisplayName = "UT-07 · Araç: otopark yoksa park arama süresi ve aylık 1.800 TL park gideri eklenir")]
        public void Enrich_Car_NoParking_AddsParkingTimeAndCost()
        {
            var p = TestData.Listing(x => x.ParkingType = ParkingTypes.None);
            LocusScoring.Enrich(p, SameSpotProfile(TransportModes.Car));
            Assert.Equal(11, p.CommuteMinutes);           // 5 dk biniş/park + 6 dk park yeri arama
            Assert.Equal(1800m, p.MonthlyParkingCost);
            Assert.Equal(0m, p.MonthlyFuelCost);          // mesafe 0
            Assert.Equal(1800m, p.MonthlyTransportCost);
        }

        [Fact(DisplayName = "UT-08 · Araç: kapalı otoparklı ilanda park gideri yok")]
        public void Enrich_Car_ClosedParking_NoParkingCost()
        {
            var p = TestData.Listing(x => x.ParkingType = ParkingTypes.Closed);
            LocusScoring.Enrich(p, SameSpotProfile(TransportModes.Car));
            Assert.Equal(5, p.CommuteMinutes);
            Assert.Equal(0m, p.MonthlyParkingCost);
        }

        [Fact(DisplayName = "UT-09 · Aylık yakıt: 10 km × 2 × 22 gün × 7,5 L/100 km × 52 TL = 1.716 TL")]
        public void MonthlyFuelCost_Formula()
        {
            Assert.Equal(1716m, LocusScoring.MonthlyFuelCost(10));
        }

        [Fact(DisplayName = "UT-10 · Fatura girilmemişse m²'ye göre atanır")]
        public void Enrich_AssignsUtilitiesWhenMissing()
        {
            var p = TestData.Listing(x => { x.EstimatedUtilities = 0; x.NetSquareMeters = 35; });
            LocusScoring.Enrich(p, TestData.Profile());
            Assert.Equal(1000m, p.EstimatedUtilities);
        }

        [Theory(DisplayName = "UT-11 · Uyum skoru her profilde 30–99 aralığında kalır")]
        [InlineData(Lifestyles.Quiet, TransportModes.Transit, Schedules.EarlyBird, LightLevels.High)]
        [InlineData(Lifestyles.Social, TransportModes.Walk, Schedules.NightOwl, LightLevels.Medium)]
        [InlineData(Lifestyles.Shelter, TransportModes.Car, Schedules.EarlyBird, LightLevels.Medium)]
        [InlineData(Lifestyles.Quiet, TransportModes.Walk, Schedules.NightOwl, LightLevels.High)]
        public void MatchScore_IsClamped(string lifestyle, string mode, string schedule, string light)
        {
            var profile = TestData.Profile(lifestyle, mode, schedule, light, target: "isik-sile"); // uzak hedef: düşük skor zorlanır
            foreach (var p in new[]
                     {
                         TestData.Listing(),
                         TestData.Listing(x => { x.Latitude = TestData.AgvaLat; x.Longitude = TestData.AgvaLng; x.District = "Şile"; x.Facade = "North"; x.FloorNumber = 0; })
                     })
            {
                LocusScoring.Enrich(p, profile);
                Assert.InRange(p.MatchScore, 30, 99);
                Assert.True(p.MatchReasons.Count <= 4);
            }
        }

        [Fact(DisplayName = "UT-12 · Araçlı profilde otoparksız ilan uyarı alır ve daha düşük puanlanır")]
        public void MatchScore_CarProfile_PrefersParking()
        {
            var profile = TestData.Profile(mode: TransportModes.Car);
            var withParking = TestData.Listing(x => x.ParkingType = ParkingTypes.Closed);
            var noParking = TestData.Listing(x => x.ParkingType = ParkingTypes.None);
            LocusScoring.Enrich(withParking, profile);
            LocusScoring.Enrich(noParking, profile);

            Assert.True(withParking.MatchScore > noParking.MatchScore);
            Assert.Contains("Dikkat: Otopark yok", noParking.MatchReasons);
        }

        [Fact(DisplayName = "UT-13 · Sessiz profil: sessiz semtteki ilan, sosyal semttekinden yüksek puan alır")]
        public void MatchScore_QuietProfile_PrefersQuietArea()
        {
            var profile = TestData.Profile(Lifestyles.Quiet);
            var quiet = TestData.Listing(x => { x.Latitude = TestData.AltunizadeLat; x.Longitude = TestData.AltunizadeLng; x.District = "Üsküdar"; });
            var social = TestData.Listing(); // Moda
            LocusScoring.Enrich(quiet, profile);
            LocusScoring.Enrich(social, profile);
            Assert.True(quiet.MatchScore > social.MatchScore, $"sessiz={quiet.MatchScore}, sosyal={social.MatchScore}");
        }
    }
}
