using System.Text;
using Locus.Services.Gtfs;
using Microsoft.Extensions.Logging.Abstractions;

namespace Locus.Tests.Unit
{
    /// <summary>GTFS dosya okuma, yerel RAPTOR rota motoru ve kalkış saati hesabı.</summary>
    [Trait("Category", "Unit")]
    public class TransitTests : IDisposable
    {
        private readonly string _dir = Path.Combine(Path.GetTempPath(), "locus-gtfs-" + Guid.NewGuid().ToString("N"));
        private static readonly TimeSpan Ist = TimeSpan.FromHours(3);

        public TransitTests() => Directory.CreateDirectory(_dir);

        public void Dispose()
        {
            try { Directory.Delete(_dir, recursive: true); } catch (IOException) { }
        }

        private string Write(string name, string content, Encoding? encoding = null)
        {
            var path = Path.Combine(_dir, name);
            File.WriteAllBytes(path, (encoding ?? new UTF8Encoding(false)).GetBytes(content));
            return path;
        }

        private static List<Dictionary<string, string>> ReadAll(string path, params string[] columns)
        {
            var rows = new List<Dictionary<string, string>>();
            GtfsCsv.Read(path, (col, row) => rows.Add(columns.ToDictionary(c => c, c => GtfsCsv.Get(row, col(c)))));
            return rows;
        }

        // ------------------------------------------------------------ GtfsCsv
        [Theory(DisplayName = "UT-67 · GTFS saat biçimi (24 saati aşan seferler dahil)")]
        [InlineData("08:30:00", 30600)]
        [InlineData("25:10:00", 90600)]
        [InlineData("7:05", 25500)]
        [InlineData(" 00:00:59 ", 59)]
        [InlineData("", -1)]
        [InlineData("abc", -1)]
        public void ParseTime(string input, int expected)
        {
            Assert.Equal(expected, GtfsCsv.ParseTime(input));
        }

        [Theory(DisplayName = "UT-68 · GTFS tarih biçimleri (yyyyMMdd, yyyy-MM-dd, dd.MM.yyyy)")]
        [InlineData("20260915")]
        [InlineData("2026-09-15")]
        [InlineData("15.09.2026")]
        public void ParseDate_Formats(string input)
        {
            Assert.Equal(new DateOnly(2026, 9, 15), GtfsCsv.ParseDate(input));
        }

        [Fact(DisplayName = "UT-69 · Geçersiz tarih ve ondalık değerler güvenle reddedilir")]
        public void ParseDate_AndDouble_Invalid()
        {
            Assert.Null(GtfsCsv.ParseDate("tarih-degil"));
            Assert.Equal(41.0123, GtfsCsv.ParseDouble("41,0123"), 6);
            Assert.True(double.IsNaN(GtfsCsv.ParseDouble("x")));
        }

        [Fact(DisplayName = "UT-70 · Noktalı virgül ayraçlı, tırnaklı ve BOM'lu dosya okunur")]
        public void Read_SemicolonQuotedBom()
        {
            var path = Write("stops.txt",
                "﻿STOP_ID;Stop_Name;stop_lat\n" +
                "1;\"Kadıköy; İskele\";40,99\n" +
                "2;\"Moda \"\"Sahil\"\"\";40,98\n");
            var rows = ReadAll(path, "stop_id", "stop_name", "stop_lat");

            Assert.Equal(2, rows.Count);
            Assert.Equal("Kadıköy; İskele", rows[0]["stop_name"]);
            Assert.Equal("Moda \"Sahil\"", rows[1]["stop_name"]);
            Assert.Equal("40,98", rows[1]["stop_lat"]);
        }

        [Fact(DisplayName = "UT-71 · Windows-1254 (Türkçe) kodlamalı dosya doğru okunur")]
        public void Read_Windows1254()
        {
            Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
            var path = Write("stops.csv", "stop_id,stop_name\n1,Kadıköy Şişli Üsküdar\n", Encoding.GetEncoding(1254));
            Assert.Equal("Kadıköy Şişli Üsküdar", ReadAll(path, "stop_name")[0]["stop_name"]);
        }

        [Fact(DisplayName = "UT-72 · Olmayan sütun boş değer döner (hata vermez)")]
        public void Read_MissingColumn()
        {
            var path = Write("routes.txt", "route_id,route_short_name\nR1,500T\n");
            Assert.Equal("", ReadAll(path, "route_color")[0]["route_color"]);
        }

        [Fact(DisplayName = "UT-73 · Veri seti listesi: boş ayar varsayılanları kullanır, tekrarlar ayıklanır")]
        public void GtfsOptions_EffectiveDatasets()
        {
            Assert.Equal(GtfsOptions.DefaultDatasets, new GtfsOptions().EffectiveDatasets.ToArray());
            Assert.Equal(new[] { "a" }, new GtfsOptions { Datasets = new[] { " a ", "a", "" } }.EffectiveDatasets.ToArray());
        }

        // ------------------------------------------------------------ GtfsRouter (RAPTOR)
        /// <summary>
        /// Küçük test ağı: A (41.0000, 29.0000) → B (41.0000, 29.0300) tek yönlü TST otobüsü, 08:10 ve 08:40 seferleri (15 dk).
        /// Ev A'ya ~250 m, hedef B'ye ~250 m uzaklıktadır.
        /// </summary>
        private GtfsRouter LoadTinyNetwork()
        {
            Write("stops.txt", "stop_id,stop_name,stop_lat,stop_lon\nA,Durak A,41.0000,29.0000\nB,Durak B,41.0000,29.0300\n");
            Write("routes.txt", "route_id,agency_id,route_short_name,route_long_name,route_type\nR1,,TST,Test Hattı,3\n");
            Write("trips.txt", "route_id,service_id,trip_id,trip_headsign\nR1,S1,T1,Durak B\nR1,S1,T2,Durak B\n");
            Write("calendar.txt",
                "service_id,monday,tuesday,wednesday,thursday,friday,saturday,sunday,start_date,end_date\n" +
                "S1,1,1,1,1,1,1,1,20260101,20301231\n");
            Write("stop_times.txt",
                "trip_id,arrival_time,departure_time,stop_id,stop_sequence\n" +
                "T1,08:10:00,08:10:00,A,1\nT1,08:25:00,08:25:00,B,2\n" +
                "T2,08:40:00,08:40:00,A,1\nT2,08:55:00,08:55:00,B,2\n");

            var router = new GtfsRouter(NullLogger<GtfsRouter>.Instance);
            router.Load(new[] { _dir });
            return router;
        }

        [Fact(DisplayName = "UT-74 · Rota motoru küçük ağı yükler (2 durak, 1 hat, 2 sefer)")]
        public void Router_Loads()
        {
            var router = LoadTinyNetwork();
            Assert.True(router.IsReady);
            Assert.Equal("ready", router.Status.State);
            Assert.Equal(2, router.Status.Stops);
            Assert.Equal(1, router.Status.Routes);
            Assert.Equal(2, router.Status.Trips);
        }

        [Fact(DisplayName = "UT-75 · 08:00 çıkışta ilk uygun sefer (08:10 → 08:25) bulunur, varış ≈ 08:29")]
        public void Router_FindsEarliestTrip()
        {
            var router = LoadTinyNetwork();
            var depart = new DateTimeOffset(2026, 12, 8, 8, 0, 0, Ist); // Salı
            var plans = router.Plan(41.0000, 29.0030, 41.0000, 29.0330, "Hedef", depart);

            Assert.NotEmpty(plans);
            var best = plans[0];
            var bus = Assert.Single(best.Legs, l => l.IsTransit);
            Assert.Equal("TST", bus.Line);
            Assert.Equal("BUS", bus.Mode);
            Assert.Equal(new TimeSpan(8, 10, 0), bus.Start.ToOffset(Ist).TimeOfDay);
            Assert.Equal(new TimeSpan(8, 25, 0), bus.End.ToOffset(Ist).TimeOfDay);
            Assert.InRange(best.End.ToOffset(Ist).TimeOfDay, new TimeSpan(8, 26, 0), new TimeSpan(8, 31, 0));
            Assert.Equal(0, best.Transfers);
            Assert.Equal("WALK", best.Legs[0].Mode);   // evden durağa yürüme
            Assert.Equal("WALK", best.Legs[^1].Mode);  // duraktan hedefe yürüme
        }

        [Fact(DisplayName = "UT-76 · Kaçırılan sefer yerine bir sonraki (08:40) önerilir")]
        public void Router_NextTripAfterMissed()
        {
            var router = LoadTinyNetwork();
            var depart = new DateTimeOffset(2026, 12, 8, 8, 15, 0, Ist);
            var plans = router.Plan(41.0000, 29.0030, 41.0000, 29.0330, "Hedef", depart);

            Assert.NotEmpty(plans);
            var bus = plans[0].Legs.First(l => l.IsTransit);
            Assert.Equal(new TimeSpan(8, 40, 0), bus.Start.ToOffset(Ist).TimeOfDay);
        }

        [Fact(DisplayName = "UT-77 · Veri yüklenmemişse rota motoru boş liste döner")]
        public void Router_NotLoaded_ReturnsEmpty()
        {
            var router = new GtfsRouter(NullLogger<GtfsRouter>.Instance);
            Assert.False(router.IsReady);
            Assert.Empty(router.Plan(41, 29, 41.01, 29.01, "Hedef", DateTimeOffset.UtcNow));
        }

        [Fact(DisplayName = "UT-78 · Yakında durak yoksa (1,2 km dışı) rota üretilmez")]
        public void Router_NoNearbyStop()
        {
            var router = LoadTinyNetwork();
            var plans = router.Plan(41.2000, 29.5000, 41.0000, 29.0330, "Hedef", new DateTimeOffset(2026, 12, 8, 8, 0, 0, Ist));
            Assert.Empty(plans);
        }

        // ------------------------------------------------------------ Kalkış saati
        [Theory(DisplayName = "UT-79 · \"Sabah dersine\" kalkış: bir sonraki iş günü 08:00")]
        [InlineData("2026-12-07T07:00:00+03:00", "2026-12-07T08:00:00+03:00")] // Pazartesi sabah → aynı gün
        [InlineData("2026-12-07T09:00:00+03:00", "2026-12-08T08:00:00+03:00")] // Pazartesi 09:00 → Salı
        [InlineData("2026-12-11T09:00:00+03:00", "2026-12-14T08:00:00+03:00")] // Cuma 09:00 → Pazartesi
        [InlineData("2026-12-12T10:00:00+03:00", "2026-12-14T08:00:00+03:00")] // Cumartesi → Pazartesi
        [InlineData("2026-12-13T07:00:00+03:00", "2026-12-14T08:00:00+03:00")] // Pazar → Pazartesi
        public void NextWeekdayMorning(string now, string expected)
        {
            var result = TransitService.NextWeekdayMorning(DateTimeOffset.Parse(now, System.Globalization.CultureInfo.InvariantCulture));
            Assert.Equal(DateTimeOffset.Parse(expected, System.Globalization.CultureInfo.InvariantCulture), result);
            Assert.Equal(Ist, result.Offset);
        }
    }
}
