using System.Net;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;

namespace Locus.Tests.Integration
{
    /// <summary>
    /// Uygulamayı bellekte (TestServer) gerçek SQL Server veritabanıyla ayağa kaldırır.
    /// Dış servisler kapatılır: GTFS indirme, Transitous ve Gemini çağrılmaz.
    /// Farklı bir veritabanı için LOCUS_TEST_CONNECTION ortam değişkeni kullanılabilir.
    /// </summary>
    public class LocusWebFactory : WebApplicationFactory<Program>
    {
        /// <summary>Giriş/kayıt hız sınırı (testler çok sayıda giriş yaptığı için yüksek tutulur).</summary>
        protected virtual int AuthPermitLimit => 1000;

        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            builder.UseEnvironment("Development");
            builder.ConfigureAppConfiguration((_, config) =>
            {
                var settings = new Dictionary<string, string?>
                {
                    ["Transit:UseTransitous"] = "false",
                    ["Transit:Gtfs:Enabled"] = "false",
                    ["Transit:Gtfs:AutoDownload"] = "false",
                    ["Ai:GeminiApiKey"] = "",
                    ["Security:AuthPermitLimit"] = AuthPermitLimit.ToString(),
                    ["Security:AuthWindowMinutes"] = "5"
                };
                var cs = Environment.GetEnvironmentVariable("LOCUS_TEST_CONNECTION");
                if (!string.IsNullOrWhiteSpace(cs)) settings["ConnectionStrings:DefaultConnection"] = cs;
                config.AddInMemoryCollection(settings);
            });
        }

        /// <summary>Yönlendirmeleri takip etmeyen, çerez tutan istemci (her test kendi oturumunu açar).</summary>
        public HttpClient NewClient() =>
            CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false, HandleCookies = true });
    }

    /// <summary>Hız sınırı testi için düşük limitli ayrı uygulama örneği.</summary>
    public class StrictRateLimitFactory : LocusWebFactory
    {
        public const int Limit = 3;
        protected override int AuthPermitLimit => Limit;
    }

    /// <summary>Formlardaki anti-forgery jetonunu okuma, giriş yapma gibi ortak işlemler.</summary>
    public static class TestHttp
    {
        public const string Password = "Locus123!"; // LocusDb.sql örnek hesap şifresi
        public const string Searcher = "deniz.ozturk@locus.test";
        public const string Landlord = "mehmet.yilmaz@locus.test";

        public static string FormToken(string html)
        {
            var m = Regex.Match(html, "<input[^>]*name=\"__RequestVerificationToken\"[^>]*value=\"([^\"]+)\"");
            if (!m.Success) m = Regex.Match(html, "<input[^>]*value=\"([^\"]+)\"[^>]*name=\"__RequestVerificationToken\"");
            Assert.True(m.Success, "Sayfada anti-forgery jetonu bulunamadı.");
            return WebUtility.HtmlDecode(m.Groups[1].Value);
        }

        /// <summary>Keşfet sayfasının JavaScript ayarlarındaki (Ajax için) jeton.</summary>
        public static string AjaxToken(string html)
        {
            var m = Regex.Match(html, @"antiforgery:\s*'([^']+)'");
            Assert.True(m.Success, "Keşfet sayfasında Ajax jetonu bulunamadı.");
            return WebUtility.HtmlDecode(m.Groups[1].Value);
        }

        public static async Task<string> Text(HttpResponseMessage response) =>
            WebUtility.HtmlDecode(await response.Content.ReadAsStringAsync());

        public static async Task<HttpResponseMessage> PostLoginAsync(HttpClient client, string email, string password)
        {
            var token = FormToken(await client.GetStringAsync("/Account/Login"));
            return await client.PostAsync("/Account/Login", new FormUrlEncodedContent(new Dictionary<string, string>
            {
                ["Email"] = email,
                ["Password"] = password,
                ["RememberMe"] = "false",
                ["__RequestVerificationToken"] = token
            }));
        }

        public static async Task LoginAsync(HttpClient client, string email)
        {
            var response = await PostLoginAsync(client, email, Password);
            Assert.True(response.StatusCode == HttpStatusCode.Redirect,
                $"{email} ile giriş yapılamadı ({(int)response.StatusCode}). Veritabanı LocusDb.sql ile kuruldu mu?");
        }
    }
}
