using System.Globalization;
using Locus.Models;
using Locus.Services;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Localization;
using Locus.Services.Gtfs;
using Microsoft.Extensions.FileProviders;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddControllersWithViews();

// Ajax POST'larda (anket, yorum, favori) anti-forgery belirteci bu başlıkla gelir.
builder.Services.AddAntiforgery(o => o.HeaderName = "RequestVerificationToken");

// Kimlik doğrulama: çerez tabanlı, rol bazlı (Student / Landlord).
builder.Services.AddAuthentication(CookieAuthenticationDefaults.AuthenticationScheme)
    .AddCookie(o =>
    {
        o.LoginPath = "/Account/Login";
        o.LogoutPath = "/Account/Logout";
        o.AccessDeniedPath = "/Account/AccessDenied";
        o.Cookie.Name = "Locus.Auth";
        o.Cookie.HttpOnly = true;
        o.Cookie.SameSite = SameSiteMode.Lax;
        o.SlidingExpiration = true;
        // Ajax çağrılarında giriş sayfasına yönlendirme yerine 401/403 dön.
        o.Events.OnRedirectToLogin = ctx => AjaxAware(ctx, StatusCodes.Status401Unauthorized);
        o.Events.OnRedirectToAccessDenied = ctx => AjaxAware(ctx, StatusCodes.Status403Forbidden);
    });
builder.Services.AddAuthorization();
builder.Services.AddSingleton<IPasswordHasher<AppUser>, PasswordHasher<AppUser>>();

// Veri erişimi: SQL Server (ADO.NET)
builder.Services.AddSingleton<LocusDb>();
// Açılışta şema kontrolü (eski LocusDb.sql ile kurulmuş veritabanını yakalar)
builder.Services.AddSingleton<DbHealth>();
builder.Services.AddHostedService(sp => sp.GetRequiredService<DbHealth>());
builder.Services.AddSingleton<PropertyRepository>();
builder.Services.AddSingleton<UserRepository>();
builder.Services.AddSingleton<ReviewRepository>();

// Toplu taşıma rota alternatifleri: ücretsiz, açık kaynak Transitous (MOTIS 2) API'si + bellek önbelleği.
builder.Services.AddMemoryCache();
builder.Services.Configure<TransitOptions>(builder.Configuration.GetSection("Transit"));
builder.Services.AddHttpClient<TransitService>((sp, http) =>
{
    var o = sp.GetRequiredService<Microsoft.Extensions.Options.IOptions<TransitOptions>>().Value;
    http.Timeout = TimeSpan.FromSeconds(Math.Max(3, o.TimeoutSeconds));
    http.DefaultRequestHeaders.TryAddWithoutValidation("User-Agent", o.UserAgent);
    http.DefaultRequestHeaders.TryAddWithoutValidation("Accept", "application/json");
});

// Yerel toplu taşıma rota motoru: İBB Açık Veri'den İETT + metro + vapur GTFS verisini indirir, bellekte yönlendirir (ücretsiz).
builder.Services.AddSingleton<GtfsRouter>();
builder.Services.AddHttpClient<GtfsDownloader>((sp, http) =>
{
    var o = sp.GetRequiredService<Microsoft.Extensions.Options.IOptions<TransitOptions>>().Value;
    http.Timeout = TimeSpan.FromMinutes(10);   // stop_times dosyaları büyük olabilir
    http.DefaultRequestHeaders.TryAddWithoutValidation("User-Agent", o.UserAgent);
});
builder.Services.AddHostedService<GtfsHostedService>();

// Hedef konumu isimle arama: Photon (OpenStreetMap, ücretsiz, anahtarsız)
builder.Services.Configure<GeoOptions>(builder.Configuration.GetSection("Geo"));
builder.Services.AddHttpClient<GeoService>((sp, http) =>
{
    var o = sp.GetRequiredService<Microsoft.Extensions.Options.IOptions<GeoOptions>>().Value;
    http.Timeout = TimeSpan.FromSeconds(8);
    http.DefaultRequestHeaders.TryAddWithoutValidation("User-Agent", o.UserAgent);
});

// Sana özel öneriler: yerleşik kural motoru + isteğe bağlı Gemini ücretsiz katmanı
builder.Services.Configure<AiOptions>(builder.Configuration.GetSection("Ai"));
builder.Services.AddHttpClient<RecommendationService>((sp, http) =>
{
    var o = sp.GetRequiredService<Microsoft.Extensions.Options.IOptions<AiOptions>>().Value;
    http.Timeout = TimeSpan.FromSeconds(Math.Max(5, o.TimeoutSeconds));
});

// İlan fotoğrafları
builder.Services.Configure<UploadOptions>(builder.Configuration.GetSection("Uploads"));
builder.Services.AddSingleton<PhotoService>();
builder.Services.Configure<Microsoft.AspNetCore.Http.Features.FormOptions>(o => o.MultipartBodyLengthLimit = 200L * 1024 * 1024);

// E-posta: içerik sunucu loguna yazılır (gerçek SMTP gönderimi yok).
builder.Services.AddSingleton<IEmailService, LogEmailService>();

var app = builder.Build();

// Hatalar: beklenmeyen istisnalar ve 404/403 gibi durum kodları ErrorController'a yönlenir.
// Ajax isteklerine JSON, sayfa isteklerine kullanıcı dostu hata sayfası döner.
app.UseExceptionHandler("/Error");
app.UseStatusCodePagesWithReExecute("/Error/{0}");
if (!app.Environment.IsDevelopment())
{
    app.UseHsts();
    app.UseHttpsRedirection();
}

// Koordinat/tutar bağlamada "41.0422" gibi değerler makine kültüründen (tr-TR) bağımsız okunmalı.
app.UseRequestLocalization(new RequestLocalizationOptions
{
    DefaultRequestCulture = new RequestCulture(CultureInfo.InvariantCulture),
    SupportedCultures = new[] { CultureInfo.InvariantCulture },
    SupportedUICultures = new[] { CultureInfo.InvariantCulture },
    RequestCultureProviders = new List<IRequestCultureProvider>()
});
// Yüklenen ilan fotoğrafları: App_Data/uploads → /uploads (çalışma anında eklenen dosyalar MapStaticAssets'te olmadığı için)
var photos = app.Services.GetRequiredService<PhotoService>();
app.UseStaticFiles(new StaticFileOptions
{
    FileProvider = new PhysicalFileProvider(photos.RootPath),
    RequestPath = "/uploads",
    OnPrepareResponse = ctx => ctx.Context.Response.Headers.CacheControl = "public,max-age=604800"
});

app.UseRouting();

app.UseAuthentication();
app.UseAuthorization();

app.MapStaticAssets();

// Okunabilir kısa adresler
app.MapControllerRoute("profile", "profil/{id:int}", new { controller = "Landlord", action = "Profile" });
app.MapControllerRoute("landlord-profile", "ev-sahibi/{id:int}", new { controller = "Landlord", action = "Profile" });
app.MapControllerRoute("register", "kayit", new { controller = "Account", action = "Register" });
app.MapControllerRoute("login", "giris", new { controller = "Account", action = "Login" });

app.MapControllerRoute(
    name: "default",
    pattern: "{controller=Property}/{action=Index}/{id?}")
    .WithStaticAssets();


app.Run();

static Task AjaxAware(Microsoft.AspNetCore.Authentication.RedirectContext<CookieAuthenticationOptions> ctx, int statusCode)
{
    var isAjax = ctx.Request.Headers.XRequestedWith == "XMLHttpRequest" ||
                 ctx.Request.Headers.Accept.ToString().Contains("application/json");
    if (isAjax) ctx.Response.StatusCode = statusCode;
    else ctx.Response.Redirect(ctx.RedirectUri);
    return Task.CompletedTask;
}
