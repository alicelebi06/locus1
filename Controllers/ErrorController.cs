using System.Diagnostics;
using Locus.Models;
using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Data.SqlClient;

namespace Locus.Controllers
{
    /// <summary>
    /// Merkezi hata yönetimi. Program.cs'deki UseExceptionHandler / UseStatusCodePagesWithReExecute buraya yönlendirir.
    /// Ajax (fetch) isteklerine JSON, normal sayfa isteklerine hata sayfası döner.
    /// </summary>
    [ApiExplorerSettings(IgnoreApi = true)]
    public class ErrorController : Controller
    {
        private readonly ILogger<ErrorController> _logger;
        private readonly IWebHostEnvironment _env;

        public ErrorController(ILogger<ErrorController> logger, IWebHostEnvironment env)
        {
            _logger = logger;
            _env = env;
        }

        [Route("Error")]
        [ResponseCache(Duration = 0, Location = ResponseCacheLocation.None, NoStore = true)]
        public IActionResult Index()
        {
            var exception = HttpContext.Features.Get<IExceptionHandlerPathFeature>()?.Error;
            if (exception != null) _logger.LogError(exception, "İşlenmeyen hata: {Path}", HttpContext.Features.Get<IExceptionHandlerPathFeature>()?.Path);

            // SQL hatalarını türüne göre ayır: her SQL hatası "bağlantı hatası" değildir.
            var sql = exception as SqlException ?? exception?.InnerException as SqlException;
            var (code, title, message) = sql switch
            {
                null => (500, "Bir şeyler ters gitti", "Beklenmeyen bir hata oluştu. Lütfen tekrar deneyin."),
                _ when Services.LocusDb.IsTransient(sql) => (503, "Veritabanı bağlantı hatası",
                    "Veritabanına şu an ulaşılamıyor. SQL Server çalışıyor mu? Birkaç saniye sonra tekrar deneyin."),
                _ when Services.LocusDb.IsConstraintViolation(sql) => (409, "İşlem zaten yapılmış",
                    "Bu işlem zaten yapılmış ya da veriler çakışıyor (ör. düğmeye iki kez basıldı). Sayfayı yenileyip tekrar deneyin."),
                _ when Services.LocusDb.IsSchemaMismatch(sql) => (500, "Veritabanı şeması güncel değil",
                    "Veritabanı bu sürümden eski. Uygulamayı yeniden başlatın (şema otomatik güncellenir) ya da LocusDb.sql'i yeniden çalıştırın."),
                _ when Services.LocusDb.IsTruncation(sql) => (400, "Metin çok uzun",
                    "Girilen metinlerden biri izin verilen uzunluktan fazla. Lütfen kısaltıp tekrar deneyin."),
                _ => (500, "Veritabanı hatası", "Veritabanı işlemi tamamlanamadı. Lütfen tekrar deneyin.")
            };

            // Geliştirme ortamında gerçek hatayı da göster (sebebi bulmayı kolaylaştırır).
            string? detail = _env.IsDevelopment() && exception != null
                ? (sql != null ? $"SQL {sql.Number}: {sql.Message}" : $"{exception.GetType().Name}: {exception.Message}")
                : null;
            return Result(code, title, message, detail);
        }

        [Route("Error/{code:int}")]
        public IActionResult Status(int code) => code switch
        {
            404 => Result(code, "Sayfa bulunamadı", "Aradığın sayfa ya da ilan bulunamadı; kaldırılmış olabilir."),
            401 => Result(code, "Giriş gerekli", "Bu işlem için giriş yapmalısın."),
            403 => Result(code, "Yetkin yok", "Bu işlem için yetkin yok."),
            429 => Result(code, "Çok fazla deneme", "Kısa sürede çok fazla deneme yapıldı. Güvenliğin için birkaç dakika bekleyip tekrar dene."),
            400 => Result(code, "Geçersiz istek", "Gönderilen bilgiler geçersiz."),
            _ => Result(code, "Bir şeyler ters gitti", "İstek tamamlanamadı.")
        };

        private IActionResult Result(int code, string title, string message, string? detail = null)
        {
            Response.StatusCode = code;
            if (IsAjax()) return Json(new { error = detail == null ? message : $"{message} ({detail})" });

            return View("~/Views/Shared/Error.cshtml", new ErrorViewModel
            {
                StatusCode = code,
                Title = title,
                Message = message,
                Detail = detail,
                RequestId = Activity.Current?.Id ?? HttpContext.TraceIdentifier
            });
        }

        private bool IsAjax() =>
            Request.Headers.XRequestedWith == "XMLHttpRequest" ||
            Request.Headers.Accept.ToString().Contains("application/json") ||
            Request.ContentType?.Contains("application/json") == true;
    }
}
