using Microsoft.Extensions.Options;

namespace Locus.Services.Gtfs
{
    /// <summary>
    /// Uygulama açılınca arka planda çalışır: İBB Açık Veri Portalı'ndan GTFS verilerini (gerekirse) indirir ve rota motoruna
    /// yükler. Site bu sırada normal çalışır; yükleme bitene kadar toplu taşıma listesi yalnızca Transitous'tan gelir.
    /// Veri, ayarlardaki gün sayısı dolunca yeniden indirilir.
    /// </summary>
    public class GtfsHostedService : BackgroundService
    {
        private readonly GtfsRouter _router;
        private readonly GtfsDownloader _downloader;
        private readonly GtfsOptions _options;
        private readonly IWebHostEnvironment _env;
        private readonly ILogger<GtfsHostedService> _logger;

        public GtfsHostedService(GtfsRouter router, GtfsDownloader downloader, IOptions<TransitOptions> options,
                                 IWebHostEnvironment env, ILogger<GtfsHostedService> logger)
        {
            _router = router;
            _downloader = downloader;
            _options = options.Value.Gtfs;
            _env = env;
            _logger = logger;
        }

        protected override async Task ExecuteAsync(CancellationToken stoppingToken)
        {
            if (!_options.Enabled)
            {
                _router.SetStatus("disabled", "Yerel toplu taşıma motoru kapalı (Transit:Gtfs:Enabled).");
                return;
            }

            var root = Path.IsPathRooted(_options.Folder) ? _options.Folder : Path.Combine(_env.ContentRootPath, _options.Folder);
            Directory.CreateDirectory(root);

            while (!stoppingToken.IsCancellationRequested)
            {
                var dirs = new List<string>();
                foreach (var dataset in _options.EffectiveDatasets)
                {
                    var dir = Path.Combine(root, dataset);
                    Directory.CreateDirectory(dir);
                    var complete = GtfsDownloader.IsComplete(dir);
                    if (_options.AutoDownload && (!complete || !GtfsDownloader.IsFresh(dir, _options.RefreshDays)))
                    {
                        _router.SetStatus("downloading", $"İBB toplu taşıma verisi indiriliyor ({dataset})…");
                        try { await _downloader.DownloadAsync(_options.CkanBaseUrl, dataset, dir, stoppingToken); }
                        catch (Exception ex) when (ex is not OperationCanceledException)
                        {
                            _logger.LogWarning(ex, "{Dataset} indirilemedi; varsa eski veri kullanılacak.", dataset);
                        }
                    }
                    if (GtfsDownloader.IsComplete(dir)) dirs.Add(dir);
                }

                if (dirs.Count > 0)
                {
                    // Yükleme CPU ağırlıklı; istek iş parçacıklarını bloke etmesin.
                    await Task.Run(() => _router.Load(dirs), stoppingToken);
                }
                else
                {
                    _router.SetStatus("missing",
                        "İETT / İBB GTFS verisi bulunamadı. İnternet bağlantısını kontrol edin ya da dosyaları App_Data/gtfs klasörüne koyun.");
                }

                // Belirlenen aralıkla tazele
                try { await Task.Delay(TimeSpan.FromDays(Math.Max(1, _options.RefreshDays)), stoppingToken); }
                catch (OperationCanceledException) { return; }
            }
        }
    }
}
