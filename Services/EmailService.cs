using System.Net;

namespace Locus.Services
{
    public interface IEmailService
    {
        Task SendAsync(string to, string subject, string htmlBody);
    }

    /// <summary>
    /// E-posta servisi. Bu sürümde gerçek SMTP gönderimi yapılmaz; e-posta içeriği sunucu loguna yazılır ve
    /// doğrulama bağlantısı kullanıcıya sayfada gösterilir. Arayüz sayesinde ileride SMTP servisiyle değiştirilebilir.
    /// </summary>
    public class LogEmailService : IEmailService
    {
        private readonly ILogger<LogEmailService> _logger;

        public LogEmailService(ILogger<LogEmailService> logger) => _logger = logger;

        public Task SendAsync(string to, string subject, string htmlBody)
        {
            _logger.LogInformation("E-posta (log) → Alıcı: {To} | Konu: {Subject}\n{Body}", to, subject, htmlBody);
            return Task.CompletedTask;
        }
    }

    /// <summary>Locus e-posta şablonları.</summary>
    public static class EmailTemplates
    {
        public static (string Subject, string Body) Verification(string fullName, string link) => (
            "Locus — E-posta adresini doğrula",
            Wrap($"""
                <p>Merhaba {WebUtility.HtmlEncode(fullName)},</p>
                <p>Locus hesabını etkinleştirmek için e-posta adresini doğrula:</p>
                <p><a href="{link}" style="background:#ff385c;color:#fff;padding:12px 20px;border-radius:10px;text-decoration:none;font-weight:600">E-postamı doğrula</a></p>
                <p style="color:#71717a;font-size:13px">Bu işlemi sen başlatmadıysan e-postayı yok sayabilirsin.</p>
                """));

        public static (string Subject, string Body) Welcome(string fullName) => (
            "Locus'a hoş geldin 🏡",
            Wrap($"""
                <p>Merhaba {WebUtility.HtmlEncode(fullName)}, Locus'a hoş geldin!</p>
                <p>Karakter & yaşam ritmi analizini tamamladığında ilanlar sana özel % Uyum Skoru ile sıralanır.
                   Evini kiraya vermek istersen aynı hesapla fotoğraflı ilan da verebilirsin.</p>
                """));

        private static string Wrap(string inner) =>
            $"""<div style="font-family:Inter,Arial,sans-serif;max-width:520px;margin:auto;color:#18181b"><h2 style="color:#ff385c">locus</h2>{inner}</div>""";
    }
}
