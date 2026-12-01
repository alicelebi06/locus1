using Locus.Models;

namespace Locus.Services.Gtfs
{
    public record GtfsStatus(string State, string Message, int Stops, int Routes, int Trips, bool Stale, DateOnly? ValidFrom, DateOnly? ValidTo, DateTime? LoadedAt);

    /// <summary>
    /// Locus'un kendi toplu taşıma rota motoru. İBB'nin açık GTFS verilerini (İETT otobüs + metrobüs, metro, Marmaray,
    /// vapur, minibüs, dolmuş) bellekte tek bir ağda birleştirir ve RAPTOR algoritmasıyla en fazla 3 aktarmalı,
    /// gerçek sefer saatlerine dayalı rotalar bulur. Duraklar arası yürüme aktarmaları (≤ 400 m) otomatik eklenir.
    /// Dış servise bağlı değildir; tamamen ücretsizdir.
    /// </summary>
    public class GtfsRouter
    {
        private const double WalkSpeed = 1.25;          // m/s (~4.5 km/s, merdiven ve ışıklar dahil)
        private const double WalkDetour = 1.25;         // kuş uçuşu → yürüme yolu
        private const int MaxTransferWalkM = 400;
        private const int MaxAccessWalkM = 1200;
        private const int MinTransferSec = 90;          // aynı durakta araç değiştirme payı
        private const int Rounds = 4;                   // en fazla 4 biniş (3 aktarma)
        private const int Inf = int.MaxValue / 2;

        private volatile Network? _net;
        private volatile GtfsStatus _status = new("idle", "Toplu taşıma verisi henüz yüklenmedi.", 0, 0, 0, false, null, null, null);
        private readonly ILogger<GtfsRouter> _logger;

        public GtfsRouter(ILogger<GtfsRouter> logger) => _logger = logger;

        public GtfsStatus Status => _status;
        public bool IsReady => _net != null;

        public void SetStatus(string state, string message) =>
            _status = _status with { State = state, Message = message };

        // =====================================================================================================
        // Ağ modeli
        // =====================================================================================================
        private sealed class Network
        {
            public string[] StopNames = Array.Empty<string>();
            public double[] StopLat = Array.Empty<double>();
            public double[] StopLon = Array.Empty<double>();
            public RouteInfo[] Routes = Array.Empty<RouteInfo>();
            public TripInfo[] Trips = Array.Empty<TripInfo>();
            public Pattern[] Patterns = Array.Empty<Pattern>();
            public (int Pattern, int Pos)[][] StopPatterns = Array.Empty<(int, int)[]>();
            public (int Stop, int Sec)[][] Footpaths = Array.Empty<(int, int)[]>();
            public ServiceCal[] Services = Array.Empty<ServiceCal>();
            public Dictionary<long, List<int>> Grid = new();
            public bool AnyCalendar;
        }

        private sealed record RouteInfo(string ShortName, string LongName, string Mode, string? Color, string? TextColor, string? Agency);

        private readonly record struct TripInfo(int Route, int Service, string? Headsign);

        private sealed class Pattern
        {
            public int Route;
            public int[] Stops = Array.Empty<int>();
            // Seferler ilk duraktan kalkışa göre sıralı. Frekanslı seferler aynı zaman dizisini Shift ile paylaşır.
            public int[] TripIdx = Array.Empty<int>();
            public int[] Shift = Array.Empty<int>();
            public int[][] Arr = Array.Empty<int[]>();
            public int[][] Dep = Array.Empty<int[]>();
            public int DepAt(int t, int pos) => Dep[t][pos] + Shift[t];
            public int ArrAt(int t, int pos) => Arr[t][pos] + Shift[t];
        }

        private sealed class ServiceCal
        {
            public bool[] Days = new bool[7]; // Pazartesi = 0
            public DateOnly? Start, End;
            public HashSet<DateOnly> Added = new(), Removed = new();
            public bool HasCalendar;
        }

        // =====================================================================================================
        // Yükleme
        // =====================================================================================================
        /// <summary>Verilen klasörlerdeki GTFS veri setlerini tek ağda birleştirip yükler.</summary>
        public void Load(IReadOnlyList<string> datasetDirs)
        {
            var started = DateTime.UtcNow;
            SetStatus("loading", "Toplu taşıma verisi yükleniyor…");
            try
            {
                var net = Build(datasetDirs, out var validFrom, out var validTo);
                _net = net;
                var today = DateOnly.FromDateTime(DateTime.UtcNow.AddHours(3));
                var stale = validTo != null && validTo < today;
                _status = new GtfsStatus("ready",
                    stale ? $"Tarife verisi {validTo:dd.MM.yyyy} tarihine kadar geçerli; güncel olmayabilir, haftanın gününe göre kullanılıyor."
                          : "Toplu taşıma verisi hazır.",
                    net.StopNames.Length, net.Routes.Length, net.Trips.Length, stale, validFrom, validTo, DateTime.UtcNow);
                _logger.LogInformation("GTFS ağı yüklendi: {Stops} durak, {Routes} hat, {Trips} sefer, {Patterns} güzergâh ({Sec:0.0} sn)",
                    net.StopNames.Length, net.Routes.Length, net.Trips.Length, net.Patterns.Length, (DateTime.UtcNow - started).TotalSeconds);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "GTFS verisi yüklenemedi.");
                _status = _status with { State = "error", Message = "Toplu taşıma verisi okunamadı: " + ex.Message };
            }
        }

        private Network Build(IReadOnlyList<string> dirs, out DateOnly? validFrom, out DateOnly? validTo)
        {
            var stopIndex = new Dictionary<string, int>();
            var stopNames = new List<string>(); var stopLat = new List<double>(); var stopLon = new List<double>();
            var routeIndex = new Dictionary<string, int>(); var routes = new List<RouteInfo>();
            var serviceIndex = new Dictionary<string, int>(); var services = new List<ServiceCal>();
            var tripIndex = new Dictionary<string, int>(); var trips = new List<TripInfo>();
            var tripTimes = new List<List<(int Seq, int Stop, int Arr, int Dep)>?>();
            var frequencies = new Dictionary<int, List<(int Start, int End, int Headway)>>();
            validFrom = null; validTo = null;

            int Service(string key)
            {
                if (!serviceIndex.TryGetValue(key, out var i)) { i = services.Count; serviceIndex[key] = i; services.Add(new ServiceCal()); }
                return i;
            }

            for (int d = 0; d < dirs.Count; d++)
            {
                var dir = dirs[d];
                var pre = d + ":";
                if (!GtfsDownloader.IsComplete(dir)) continue;

                // agency
                var agencies = new Dictionary<string, string>();
                string? defaultAgency = null;
                if (GtfsCsv.FindFile(dir, "agency") is { } agencyFile)
                    GtfsCsv.Read(agencyFile, (col, row) =>
                    {
                        var name = GtfsCsv.Get(row, col("agency_name"));
                        agencies[GtfsCsv.Get(row, col("agency_id"))] = name;
                        defaultAgency ??= name;
                    });

                // stops
                GtfsCsv.Read(GtfsCsv.FindFile(dir, "stops")!, (col, row) =>
                {
                    var lat = GtfsCsv.ParseDouble(GtfsCsv.Get(row, col("stop_lat")));
                    var lon = GtfsCsv.ParseDouble(GtfsCsv.Get(row, col("stop_lon")));
                    if (double.IsNaN(lat) || double.IsNaN(lon) || lat is < 39 or > 43 || lon is < 26 or > 32) return;
                    var id = pre + GtfsCsv.Get(row, col("stop_id"));
                    if (stopIndex.ContainsKey(id)) return;
                    stopIndex[id] = stopNames.Count;
                    var name = GtfsCsv.Get(row, col("stop_name"));
                    stopNames.Add(string.IsNullOrEmpty(name) ? "Durak" : TitleCase(name));
                    stopLat.Add(lat); stopLon.Add(lon);
                });

                // routes
                GtfsCsv.Read(GtfsCsv.FindFile(dir, "routes")!, (col, row) =>
                {
                    var id = pre + GtfsCsv.Get(row, col("route_id"));
                    if (routeIndex.ContainsKey(id)) return;
                    var shortName = GtfsCsv.Get(row, col("route_short_name"));
                    var longName = TitleCase(GtfsCsv.Get(row, col("route_long_name")));
                    int.TryParse(GtfsCsv.Get(row, col("route_type")), out var type);
                    var agencyId = GtfsCsv.Get(row, col("agency_id"));
                    var agency = agencies.TryGetValue(agencyId, out var an) ? an : defaultAgency;
                    var mode = ModeOf(type);
                    var color = Hex(GtfsCsv.Get(row, col("route_color"))) ?? KnownColor(shortName, longName, mode);
                    var text = Hex(GtfsCsv.Get(row, col("route_text_color"))) ?? (color != null && color != "#f5b301" ? "#ffffff" : null);
                    if (type == 9) longName = string.IsNullOrEmpty(longName) ? "Minibüs" : "Minibüs · " + longName;
                    if (type == 10) longName = string.IsNullOrEmpty(longName) ? "Dolmuş" : "Dolmuş · " + longName;
                    routeIndex[id] = routes.Count;
                    routes.Add(new RouteInfo(string.IsNullOrEmpty(shortName) ? Shorten(longName) : shortName, longName, mode, color, text, agency));
                });

                // calendar
                if (GtfsCsv.FindFile(dir, "calendar") is { } calFile)
                    GtfsCsv.Read(calFile, (col, row) =>
                    {
                        var s = services[Service(pre + GtfsCsv.Get(row, col("service_id")))];
                        var names = new[] { "monday", "tuesday", "wednesday", "thursday", "friday", "saturday", "sunday" };
                        for (int i = 0; i < 7; i++) s.Days[i] = GtfsCsv.Get(row, col(names[i])) == "1";
                        s.Start = GtfsCsv.ParseDate(GtfsCsv.Get(row, col("start_date")));
                        s.End = GtfsCsv.ParseDate(GtfsCsv.Get(row, col("end_date")));
                        s.HasCalendar = true;
                    });
                if (GtfsCsv.FindFile(dir, "calendar_dates") is { } cdFile)
                    GtfsCsv.Read(cdFile, (col, row) =>
                    {
                        var s = services[Service(pre + GtfsCsv.Get(row, col("service_id")))];
                        if (GtfsCsv.ParseDate(GtfsCsv.Get(row, col("date"))) is not { } date) return;
                        if (GtfsCsv.Get(row, col("exception_type")) == "2") s.Removed.Add(date); else s.Added.Add(date);
                    });

                // trips
                GtfsCsv.Read(GtfsCsv.FindFile(dir, "trips")!, (col, row) =>
                {
                    var id = pre + GtfsCsv.Get(row, col("trip_id"));
                    if (tripIndex.ContainsKey(id)) return;
                    if (!routeIndex.TryGetValue(pre + GtfsCsv.Get(row, col("route_id")), out var route)) return;
                    var service = Service(pre + GtfsCsv.Get(row, col("service_id")));
                    var head = GtfsCsv.Get(row, col("trip_headsign"));
                    tripIndex[id] = trips.Count;
                    trips.Add(new TripInfo(route, service, string.IsNullOrEmpty(head) ? null : TitleCase(head)));
                    tripTimes.Add(null);
                });

                // stop_times (en büyük dosya — akış hâlinde)
                GtfsCsv.Read(GtfsCsv.FindFile(dir, "stop_times")!, (col, row) =>
                {
                    if (!tripIndex.TryGetValue(pre + GtfsCsv.Get(row, col("trip_id")), out var t)) return;
                    if (!stopIndex.TryGetValue(pre + GtfsCsv.Get(row, col("stop_id")), out var stop)) return;
                    int.TryParse(GtfsCsv.Get(row, col("stop_sequence")), out var seq);
                    var arr = GtfsCsv.ParseTime(GtfsCsv.Get(row, col("arrival_time")));
                    var dep = GtfsCsv.ParseTime(GtfsCsv.Get(row, col("departure_time")));
                    (tripTimes[t] ??= new List<(int, int, int, int)>()).Add((seq, stop, arr, dep));
                });

                // frequencies (metro gibi "X dakikada bir" hatlar)
                if (GtfsCsv.FindFile(dir, "frequencies") is { } freqFile)
                    GtfsCsv.Read(freqFile, (col, row) =>
                    {
                        if (!tripIndex.TryGetValue(pre + GtfsCsv.Get(row, col("trip_id")), out var t)) return;
                        var start = GtfsCsv.ParseTime(GtfsCsv.Get(row, col("start_time")));
                        var end = GtfsCsv.ParseTime(GtfsCsv.Get(row, col("end_time")));
                        int.TryParse(GtfsCsv.Get(row, col("headway_secs")), out var headway);
                        if (start < 0 || end <= start || headway < 60) return;
                        if (!frequencies.TryGetValue(t, out var list)) frequencies[t] = list = new();
                        list.Add((start, end, headway));
                    });
            }

            if (stopNames.Count == 0 || trips.Count == 0) throw new InvalidOperationException("GTFS klasörlerinde kullanılabilir veri yok.");

            // ---- Güzergâh desenleri (aynı hat + aynı durak dizisi)
            var patternIndex = new Dictionary<string, int>();
            var builders = new List<(int Route, int[] Stops, List<(int Trip, int Shift, int[] Arr, int[] Dep)> Runs)>();
            for (int t = 0; t < trips.Count; t++)
            {
                var times = tripTimes[t];
                tripTimes[t] = null;
                if (times == null || times.Count < 2) continue;
                times.Sort((a, b) => a.Seq.CompareTo(b.Seq));
                var stops = times.Select(x => x.Stop).ToArray();
                var arr = times.Select(x => x.Arr >= 0 ? x.Arr : x.Dep).ToArray();
                var dep = times.Select(x => x.Dep >= 0 ? x.Dep : x.Arr).ToArray();
                if (!Interpolate(arr, dep, stops, stopLat, stopLon)) continue;

                var key = trips[t].Route + "|" + string.Join(",", stops);
                if (!patternIndex.TryGetValue(key, out var pi))
                {
                    pi = builders.Count;
                    patternIndex[key] = pi;
                    builders.Add((trips[t].Route, stops, new List<(int Trip, int Shift, int[] Arr, int[] Dep)>()));
                }
                if (frequencies.TryGetValue(t, out var freq))
                {
                    var baseDep = dep[0];
                    foreach (var (start, end, headway) in freq)
                        for (int s = start; s < end; s += headway)
                            builders[pi].Runs.Add((t, s - baseDep, arr, dep));
                }
                else builders[pi].Runs.Add((t, 0, arr, dep));
            }

            var patterns = new Pattern[builders.Count];
            var stopPatterns = new List<(int, int)>[stopNames.Count];
            for (int p = 0; p < builders.Count; p++)
            {
                var b = builders[p];
                var runs = b.Runs.OrderBy(r => r.Dep[0] + r.Shift).ToList();
                patterns[p] = new Pattern
                {
                    Route = b.Route,
                    Stops = b.Stops,
                    TripIdx = runs.Select(r => r.Trip).ToArray(),
                    Shift = runs.Select(r => r.Shift).ToArray(),
                    Arr = runs.Select(r => r.Arr).ToArray(),
                    Dep = runs.Select(r => r.Dep).ToArray()
                };
                for (int pos = 0; pos < b.Stops.Length; pos++)
                    (stopPatterns[b.Stops[pos]] ??= new()).Add((p, pos));
            }

            // ---- Mekânsal ızgara ve yürüme aktarmaları
            var grid = new Dictionary<long, List<int>>();
            for (int s = 0; s < stopNames.Count; s++)
                (grid.TryGetValue(Cell(stopLat[s], stopLon[s]), out var l) ? l : grid[Cell(stopLat[s], stopLon[s])] = new List<int>()).Add(s);

            var footpaths = new (int, int)[stopNames.Count][];
            for (int s = 0; s < stopNames.Count; s++)
            {
                if (stopPatterns[s] == null) { footpaths[s] = Array.Empty<(int, int)>(); continue; }
                var list = new List<(int, int)>();
                foreach (var n in Near(grid, stopLat[s], stopLon[s]))
                {
                    if (n == s || stopPatterns[n] == null) continue;
                    var m = LocusScoring.DistanceKm(stopLat[s], stopLon[s], stopLat[n], stopLon[n]) * 1000;
                    if (m <= MaxTransferWalkM) list.Add((n, WalkSec(m)));
                }
                footpaths[s] = list.ToArray();
            }

            foreach (var s in services.Where(s => s.HasCalendar))
            {
                if (s.Start is { } st && (validFrom == null || st < validFrom)) validFrom = st;
                if (s.End is { } en && (validTo == null || en > validTo)) validTo = en;
            }

            return new Network
            {
                StopNames = stopNames.ToArray(),
                StopLat = stopLat.ToArray(),
                StopLon = stopLon.ToArray(),
                Routes = routes.ToArray(),
                Trips = trips.ToArray(),
                Patterns = patterns,
                StopPatterns = stopPatterns.Select(l => l?.ToArray() ?? Array.Empty<(int, int)>()).ToArray(),
                Footpaths = footpaths,
                Services = services.ToArray(),
                Grid = grid,
                AnyCalendar = services.Any(s => s.HasCalendar || s.Added.Count > 0)
            };
        }

        /// <summary>
        /// Eksik saatleri doldurur. Yalnızca ilk durağın saati varsa (bazı İETT seferlerinde olduğu gibi) ara duraklar
        /// mesafeye göre ortalama 20 km/sa hızla tahmin edilir. Saatler geriye gidiyorsa düzeltilir.
        /// </summary>
        private static bool Interpolate(int[] arr, int[] dep, int[] stops, List<double> lat, List<double> lon)
        {
            int n = arr.Length;
            if (dep[0] < 0) return false;
            if (arr[0] < 0) arr[0] = dep[0];

            var cum = new double[n];
            for (int i = 1; i < n; i++)
                cum[i] = cum[i - 1] + LocusScoring.DistanceKm(lat[stops[i - 1]], lon[stops[i - 1]], lat[stops[i]], lon[stops[i]]) * 1.2;

            int last = 0;
            for (int i = 1; i < n; i++)
            {
                if (arr[i] < 0) continue;
                FillGap(last, i);
                last = i;
            }
            if (last < n - 1)
            {
                // Son bilinen noktadan sonrası: 20 km/sa
                for (int i = last + 1; i < n; i++)
                {
                    arr[i] = dep[last] + (int)((cum[i] - cum[last]) / 20.0 * 3600) + (i - last) * 20;
                    dep[i] = arr[i];
                }
            }
            for (int i = 0; i < n; i++)
            {
                if (dep[i] < arr[i]) dep[i] = arr[i];
                if (i > 0 && arr[i] < dep[i - 1]) { arr[i] = dep[i - 1]; if (dep[i] < arr[i]) dep[i] = arr[i]; }
            }
            return dep[n - 1] - dep[0] < 6 * 3600; // 6 saatten uzun seferler hatalı kabul edilir

            void FillGap(int a, int b)
            {
                if (b - a < 2) return;
                var span = cum[b] - cum[a];
                for (int k = a + 1; k < b; k++)
                {
                    var f = span > 0 ? (cum[k] - cum[a]) / span : (double)(k - a) / (b - a);
                    arr[k] = dep[a] + (int)Math.Round((arr[b] - dep[a]) * f);
                    dep[k] = arr[k];
                }
            }
        }

        // =====================================================================================================
        // Rota arama (RAPTOR)
        // =====================================================================================================
        private sealed class Labels
        {
            public int[][] Tau = null!;
            public byte[][] Kind = null!;     // 0 = önceki turdan devralındı, 1 = evden yürüme, 2 = araç, 3 = aktarma yürüyüşü
            public int[][] From = null!;      // yürüme: kaynak durak · araç: desen
            public int[][] Trip = null!;      // araç: desendeki sefer sırası
            public int[][] Board = null!;     // araç: biniş konumu
            public int[][] Alight = null!;    // araç: iniş konumu
        }

        /// <summary>
        /// Evden (from) hedefe (to) kalkış anından itibaren alternatif rotalar. Farklı kalkış saatleri için tekrarlanarak
        /// Martı / Moovit tarzı bir seçenek listesi üretilir. Veri yüklenmemişse boş liste döner.
        /// </summary>
        public IReadOnlyList<TransitItinerary> Plan(double fromLat, double fromLng, double toLat, double toLng, string toName,
                                                   DateTimeOffset departAt, int maxResults = 6)
        {
            var net = _net;
            if (net == null) return Array.Empty<TransitItinerary>();

            var local = departAt.ToOffset(TransitService.IstanbulOffset);
            var date = DateOnly.FromDateTime(local.DateTime);
            var active = ActiveServices(net, date);
            var access = NearStops(net, fromLat, fromLng, MaxAccessWalkM);
            var egress = NearStops(net, toLat, toLng, MaxAccessWalkM).ToDictionary(x => x.Stop, x => x.Sec);
            if (access.Count == 0 || egress.Count == 0) return Array.Empty<TransitItinerary>();

            var results = new List<TransitItinerary>();
            var seen = new HashSet<string>();
            int t0 = (int)local.TimeOfDay.TotalSeconds, t = t0;

            for (int iter = 0; iter < 6 && t < t0 + 3 * 3600 && results.Count < maxResults * 2; iter++)
            {
                var journeys = Raptor(net, active, access, egress, t);
                if (journeys.Count == 0) break;
                int nextT = int.MaxValue;
                foreach (var j in journeys)
                {
                    var it = ToItinerary(net, j, date, fromLat, fromLng, toLat, toLng, toName);
                    if (it == null) continue;
                    var firstDep = (int)(it.Legs.First(l => l.IsTransit).Start.TimeOfDay.TotalSeconds);
                    nextT = Math.Min(nextT, firstDep - j.AccessSec + 60);
                    var key = $"{it.Start:HHmm}|{string.Join(">", it.Legs.Where(l => l.IsTransit).Select(l => l.Line))}";
                    if (seen.Add(key)) results.Add(it);
                }
                if (nextT == int.MaxValue || nextT <= t) break;
                t = nextT;
            }

            return results.OrderBy(r => r.Minutes).ThenBy(r => r.Start).Take(maxResults).ToList();
        }

        private sealed record Journey(int Round, int LastStop, int Arrival, int AccessSec, Labels L);

        private static List<Journey> Raptor(Network net, bool[] active, List<(int Stop, int Sec)> access, Dictionary<int, int> egress, int depart)
        {
            int n = net.StopNames.Length;
            var L = new Labels
            {
                Tau = new int[Rounds + 1][], Kind = new byte[Rounds + 1][], From = new int[Rounds + 1][],
                Trip = new int[Rounds + 1][], Board = new int[Rounds + 1][], Alight = new int[Rounds + 1][]
            };
            for (int k = 0; k <= Rounds; k++)
            {
                L.Tau[k] = new int[n]; Array.Fill(L.Tau[k], Inf);
                L.Kind[k] = new byte[n]; L.From[k] = new int[n]; L.Trip[k] = new int[n]; L.Board[k] = new int[n]; L.Alight[k] = new int[n];
            }
            var tauStar = new int[n]; Array.Fill(tauStar, Inf);
            var marked = new HashSet<int>();
            var accessSec = new Dictionary<int, int>();

            foreach (var (s, sec) in access)
            {
                var t = depart + sec;
                if (t < L.Tau[0][s]) { L.Tau[0][s] = t; tauStar[s] = t; L.Kind[0][s] = 1; L.From[0][s] = sec; marked.Add(s); accessSec[s] = sec; }
            }

            int bestTarget = Inf;
            var journeys = new List<Journey>();

            for (int k = 1; k <= Rounds && marked.Count > 0; k++)
            {
                Array.Copy(L.Tau[k - 1], L.Tau[k], n);

                // Taranacak desenler: işaretli duraklardan geçen her desen için en erken konum
                var queue = new Dictionary<int, int>();
                foreach (var s in marked)
                    foreach (var (p, pos) in net.StopPatterns[s])
                        if (!queue.TryGetValue(p, out var q) || pos < q) queue[p] = pos;
                marked.Clear();

                var improved = new List<int>();
                foreach (var (pi, startPos) in queue)
                {
                    var pat = net.Patterns[pi];
                    int trip = -1, boardPos = -1;
                    for (int pos = startPos; pos < pat.Stops.Length; pos++)
                    {
                        var stop = pat.Stops[pos];
                        if (trip >= 0)
                        {
                            var arr = pat.ArrAt(trip, pos);
                            if (arr < Math.Min(tauStar[stop], bestTarget))
                            {
                                L.Tau[k][stop] = arr; tauStar[stop] = arr;
                                L.Kind[k][stop] = 2; L.From[k][stop] = pi; L.Trip[k][stop] = trip; L.Board[k][stop] = boardPos; L.Alight[k][stop] = pos;
                                improved.Add(stop);
                            }
                        }
                        var prev = L.Tau[k - 1][stop];
                        if (prev >= Inf || pos == pat.Stops.Length - 1) continue;
                        var ready = prev + (k > 1 && L.Kind[k - 1][stop] == 2 ? MinTransferSec : 0);
                        if (trip >= 0 && pat.DepAt(trip, pos) < ready) continue;
                        var t2 = EarliestTrip(net, pat, pos, ready, active);
                        if (t2 >= 0 && (trip < 0 || pat.DepAt(t2, pos) < pat.DepAt(trip, pos)))
                        {
                            trip = t2; boardPos = pos;
                        }
                    }
                }

                // Yürüme aktarmaları (yalnızca bu turda araçla ulaşılan duraklardan)
                foreach (var s in improved.Distinct().ToList())
                {
                    marked.Add(s);
                    foreach (var (nb, sec) in net.Footpaths[s])
                    {
                        var t = L.Tau[k][s] + sec;
                        if (t < Math.Min(L.Tau[k][nb], tauStar[nb]) && t < bestTarget)
                        {
                            L.Tau[k][nb] = t; tauStar[nb] = t;
                            L.Kind[k][nb] = 3; L.From[k][nb] = s;
                            marked.Add(nb);
                        }
                    }
                }

                // Hedefe varış
                int bestStop = -1, bestArr = Inf;
                foreach (var (s, sec) in egress)
                {
                    if (L.Tau[k][s] >= Inf || L.Kind[k][s] == 0) continue;
                    var a = L.Tau[k][s] + sec;
                    if (a < bestArr) { bestArr = a; bestStop = s; }
                }
                if (bestStop >= 0 && bestArr < bestTarget)
                {
                    bestTarget = bestArr;
                    var first = FirstAccessStop(net, L, k, bestStop);
                    journeys.Add(new Journey(k, bestStop, bestArr, first >= 0 && accessSec.TryGetValue(first, out var a2) ? a2 : 0, L));
                }
            }
            return journeys;
        }

        private static int FirstAccessStop(Network net, Labels L, int round, int stop)
        {
            int k = round, s = stop, guard = 0;
            while (guard++ < 50)
            {
                while (k > 0 && L.Kind[k][s] == 0) k--;
                switch (L.Kind[k][s])
                {
                    case 1: return s;
                    case 2: s = net.Patterns[L.From[k][s]].Stops[L.Board[k][s]]; k--; break;
                    case 3: s = L.From[k][s]; break;
                    default: return -1;
                }
                if (k < 0) return -1;
            }
            return -1;
        }

        private static int EarliestTrip(Network net, Pattern pat, int pos, int ready, bool[] active)
        {
            // Seferler ilk kalkışa göre sıralı; FIFO varsayımıyla ikili arama, sonra aktif ilk sefer.
            int lo = 0, hi = pat.TripIdx.Length;
            while (lo < hi)
            {
                int mid = (lo + hi) / 2;
                if (pat.DepAt(mid, pos) < ready) lo = mid + 1; else hi = mid;
            }
            for (int i = Math.Max(0, lo - 3); i < pat.TripIdx.Length; i++)
            {
                if (pat.DepAt(i, pos) < ready) continue;
                if (pat.DepAt(i, pos) > ready + 3 * 3600) return -1;
                if (active[net.Trips[pat.TripIdx[i]].Service]) return i;
            }
            return -1;
        }

        private TransitItinerary? ToItinerary(Network net, Journey j, DateOnly date, double fromLat, double fromLng, double toLat, double toLng, string toName)
        {
            var L = j.L;
            var steps = new List<(byte Kind, int A, int B, int Pat, int Trip, int Board, int Alight)>();
            int k = j.Round, s = j.LastStop, guard = 0;
            while (guard++ < 50)
            {
                while (k > 0 && L.Kind[k][s] == 0) k--;
                var kind = L.Kind[k][s];
                if (kind == 1) { steps.Add((1, -1, s, 0, 0, 0, 0)); break; }
                if (kind == 2)
                {
                    int pi = L.From[k][s];
                    steps.Add((2, 0, s, pi, L.Trip[k][s], L.Board[k][s], L.Alight[k][s]));
                    s = net.Patterns[pi].Stops[L.Board[k][s]];
                    k--;
                }
                else if (kind == 3) { steps.Add((3, L.From[k][s], s, 0, 0, 0, 0)); s = L.From[k][s]; }
                else return null;
            }
            if (steps.Count == 0 || steps[^1].Kind != 1) return null;
            steps.Reverse();

            var midnight = new DateTimeOffset(date.ToDateTime(TimeOnly.MinValue), TransitService.IstanbulOffset);
            DateTimeOffset At(int sec) => midnight.AddSeconds(sec);

            var legs = new List<TransitLeg>();
            int firstDep = -1, clock = 0;
            for (int i = 0; i < steps.Count; i++)
            {
                var st = steps[i];
                if (st.Kind == 2)
                {
                    var pat = net.Patterns[st.Pat];
                    var dep = pat.DepAt(st.Trip, st.Board);
                    var arr = pat.ArrAt(st.Trip, st.Alight);
                    if (firstDep < 0)
                    {
                        firstDep = dep;
                        // Evden çıkış: biniş saatinden geriye yürüme süresi
                        var walk = j.AccessSec;
                        var boardStop = pat.Stops[st.Board];
                        legs.Insert(0, WalkLeg(net, "Ev", fromLat, fromLng, boardStop, At(dep - walk), At(dep)));
                    }
                    var route = net.Routes[pat.Route];
                    var trip = net.Trips[pat.TripIdx[st.Trip]];
                    var points = new List<double[]>();
                    for (int p = st.Board; p <= st.Alight; p++) points.Add(new[] { net.StopLat[pat.Stops[p]], net.StopLon[pat.Stops[p]] });
                    legs.Add(new TransitLeg(route.Mode, true, route.ShortName, route.Color, route.TextColor,
                        trip.Headsign ?? net.StopNames[pat.Stops[^1]], route.Agency,
                        net.StopNames[pat.Stops[st.Board]], net.StopNames[pat.Stops[st.Alight]],
                        At(dep), At(arr), Math.Max(1, (int)Math.Round((arr - dep) / 60.0)), st.Alight - st.Board - 1, null, null, 6, points));
                    clock = arr;
                }
                else if (st.Kind == 3)
                {
                    var m = LocusScoring.DistanceKm(net.StopLat[st.A], net.StopLon[st.A], net.StopLat[st.B], net.StopLon[st.B]) * 1000;
                    var sec = WalkSec(m);
                    legs.Add(new TransitLeg("WALK", false, null, null, null, null, null, net.StopNames[st.A], net.StopNames[st.B],
                        At(clock), At(clock + sec), Math.Max(1, (int)Math.Round(sec / 60.0)), 0, (int)Math.Round(m * WalkDetour), null, 6,
                        new List<double[]> { new[] { net.StopLat[st.A], net.StopLon[st.A] }, new[] { net.StopLat[st.B], net.StopLon[st.B] } }));
                    clock += sec;
                }
            }
            if (firstDep < 0) return null;

            // Son yürüyüş: inilen duraktan hedefe
            var lastStop = j.LastStop;
            var egressM = LocusScoring.DistanceKm(net.StopLat[lastStop], net.StopLon[lastStop], toLat, toLng) * 1000;
            var egressSec = WalkSec(egressM);
            if (egressSec >= 30)
                legs.Add(new TransitLeg("WALK", false, null, null, null, null, null, net.StopNames[lastStop], toName,
                    At(clock), At(clock + egressSec), Math.Max(1, (int)Math.Round(egressSec / 60.0)), 0, (int)Math.Round(egressM * WalkDetour), null, 6,
                    new List<double[]> { new[] { net.StopLat[lastStop], net.StopLon[lastStop] }, new[] { toLat, toLng } }));

            var start = legs[0].Start;
            var end = At(clock + (egressSec >= 30 ? egressSec : 0));
            var boardings = legs.Count(l => l.IsTransit);
            return new TransitItinerary(start, end, (int)Math.Round((end - start).TotalMinutes), Math.Max(0, boardings - 1), boardings,
                boardings * LocusScoring.TransitFare, legs, "İBB / İETT");
        }

        private static TransitLeg WalkLeg(Network net, string fromName, double lat, double lng, int stop, DateTimeOffset start, DateTimeOffset end)
        {
            var m = LocusScoring.DistanceKm(lat, lng, net.StopLat[stop], net.StopLon[stop]) * 1000;
            return new TransitLeg("WALK", false, null, null, null, null, null, fromName, net.StopNames[stop],
                start, end, Math.Max(1, (int)Math.Round((end - start).TotalMinutes)), 0, (int)Math.Round(m * WalkDetour), null, 6,
                new List<double[]> { new[] { lat, lng }, new[] { net.StopLat[stop], net.StopLon[stop] } });
        }

        // =====================================================================================================
        // Yardımcılar
        // =====================================================================================================
        private static bool[] ActiveServices(Network net, DateOnly date)
        {
            var dow = ((int)date.DayOfWeek + 6) % 7; // Pazartesi = 0
            var active = new bool[net.Services.Length];
            int count = 0;
            for (int i = 0; i < active.Length; i++)
            {
                var s = net.Services[i];
                bool on = s.HasCalendar && s.Days[dow] && (s.Start == null || s.Start <= date) && (s.End == null || date <= s.End);
                if (s.Added.Contains(date)) on = true;
                if (s.Removed.Contains(date)) on = false;
                if (!s.HasCalendar && s.Added.Count == 0) on = true; // takvimi olmayan servisler her gün
                active[i] = on;
                if (on) count++;
            }
            // Veri süresi dolmuşsa (ör. 2024 takvimi): tarih aralığını yok say, yalnızca haftanın gününe bak.
            if (count == 0 || net.Services.Where(s => s.HasCalendar).All(s => s.End != null && s.End < date))
            {
                for (int i = 0; i < active.Length; i++)
                {
                    var s = net.Services[i];
                    active[i] = !s.HasCalendar || s.Days[dow];
                }
                if (!active.Any(a => a)) Array.Fill(active, true);
            }
            return active;
        }

        private static List<(int Stop, int Sec)> NearStops(Network net, double lat, double lng, int maxMeters)
        {
            var list = new List<(int, int, double)>();
            foreach (var s in Near(net.Grid, lat, lng, (int)Math.Ceiling(maxMeters / 500.0)))
            {
                if (net.StopPatterns[s].Length == 0) continue;
                var m = LocusScoring.DistanceKm(lat, lng, net.StopLat[s], net.StopLon[s]) * 1000;
                if (m <= maxMeters) list.Add((s, WalkSec(m), m));
            }
            // Çok kalabalık bölgelerde en yakın 40 durak yeterli
            return list.OrderBy(x => x.Item3).Take(40).Select(x => (x.Item1, x.Item2)).ToList();
        }

        private static int WalkSec(double meters) => (int)Math.Round(meters * WalkDetour / WalkSpeed);

        private static long Cell(double lat, double lon) => ((long)Math.Floor(lat / 0.0045) << 32) ^ (uint)(int)Math.Floor(lon / 0.006);

        private static IEnumerable<int> Near(Dictionary<long, List<int>> grid, double lat, double lon, int ring = 1)
        {
            int cy = (int)Math.Floor(lat / 0.0045), cx = (int)Math.Floor(lon / 0.006);
            for (int dy = -ring; dy <= ring; dy++)
                for (int dx = -ring; dx <= ring; dx++)
                    if (grid.TryGetValue(((long)(cy + dy) << 32) ^ (uint)(cx + dx), out var list))
                        foreach (var s in list) yield return s;
        }

        private static string ModeOf(int type) => type switch
        {
            0 => "TRAM", 1 => "SUBWAY", 2 => "RAIL", 3 => "BUS", 4 => "FERRY", 5 => "CABLE_CAR", 6 => "AERIAL_LIFT", 7 => "FUNICULAR",
            9 or 10 => "BUS", 11 => "TROLLEYBUS", 12 => "SUBWAY",
            >= 100 and < 200 => "RAIL", >= 200 and < 300 => "COACH", >= 400 and < 500 => "SUBWAY", >= 700 and < 800 => "BUS",
            >= 900 and < 1000 => "TRAM", >= 1000 and < 1300 => "FERRY", 1400 => "FUNICULAR",
            _ => "BUS"
        };

        /// <summary>İstanbul raylı sistem hat renkleri (GTFS'te renk yoksa). Otobüsler arayüzde sarı gösterilir.</summary>
        private static string? KnownColor(string shortName, string longName, string mode)
        {
            var key = shortName.Trim().ToUpperInvariant();
            return key switch
            {
                "M1" or "M1A" or "M1B" => "#e2001a",
                "M2" => "#00965e",
                "M3" => "#00a0e2",
                "M4" => "#e5007d",
                "M5" => "#7b2d84",
                "M6" => "#b58a52",
                "M7" => "#f4a4c0",
                "M8" => "#0067b1",
                "M9" => "#e6b800",
                "M11" => "#4b2e83",
                "MARMARAY" or "B1" => "#4d4d4d",
                "T1" => "#0072bc",
                "T3" => "#8b5a2b",
                "T4" => "#f28c00",
                "T5" => "#4ba54b",
                "F1" or "F2" => "#7ab800",
                _ when longName.Contains("Marmaray", StringComparison.OrdinalIgnoreCase) => "#4d4d4d",
                _ when mode == "FERRY" => "#0284c7",
                _ when mode is "SUBWAY" or "RAIL" or "TRAM" => "#475569",
                _ when key.StartsWith("34") => "#c2410c", // Metrobüs
                _ => null
            };
        }

        private static string? Hex(string? c) => c is { Length: 6 } && c.All(Uri.IsHexDigit) ? "#" + c.ToLowerInvariant() : null;

        private static string Shorten(string name) => name.Length <= 14 ? name : name[..14] + "…";

        /// <summary>"KADIKÖY İSKELE" → "Kadıköy İskele" (Türkçe büyük/küçük harf kurallarıyla).</summary>
        private static string TitleCase(string s)
        {
            if (string.IsNullOrWhiteSpace(s)) return s;
            s = s.Trim();
            if (s.Any(char.IsLower)) return s;
            var tr = new System.Globalization.CultureInfo("tr-TR");
            return string.Join(' ', s.ToLower(tr).Split(' ', StringSplitOptions.RemoveEmptyEntries)
                .Select(w => w.Length <= 1 ? w.ToUpper(tr) : char.ToUpper(w[0], tr) + w[1..]));
        }
    }
}
