using System.Security.Cryptography;
using Locus.Models;
using Locus.Services;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace Locus.Controllers
{
    /// <summary>Rol bazlı kayıt / giriş, e-posta doğrulama ve Karakter & Yaşam Ritmi Analizi (Persona Quiz).</summary>
    public class AccountController : Controller
    {
        private readonly UserRepository _users;
        private readonly IEmailService _email;
        private readonly IPasswordHasher<AppUser> _hasher;
        private readonly ILogger<AccountController> _logger;

        public AccountController(UserRepository users, IEmailService email, IPasswordHasher<AppUser> hasher, ILogger<AccountController> logger)
        {
            _users = users;
            _email = email;
            _hasher = hasher;
            _logger = logger;
        }

        // ------------------------------------------------------------ Kayıt
        [HttpGet]
        public IActionResult Register(string? returnUrl)
        {
            if (User.Identity?.IsAuthenticated == true) return RedirectToAction("Index", "Property");
            ViewData["ReturnUrl"] = returnUrl;
            return View(new RegisterViewModel());
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        [EnableRateLimiting("auth")]
        public async Task<IActionResult> Register(RegisterViewModel model, string? returnUrl)
        {
            if (!ModelState.IsValid) return View(model);

            var email = model.Email.Trim().ToLowerInvariant();
            if (await _users.FindByEmailAsync(email) != null)
            {
                ModelState.AddModelError(nameof(model.Email), "Bu e-posta adresiyle zaten bir hesap var.");
                return View(model);
            }

            var user = new AppUser
            {
                FullName = model.FullName.Trim(),
                Email = email,
                PhoneNumber = Phone.Normalize(model.PhoneNumber),
                EmailConfirmationToken = Convert.ToHexString(RandomNumberGenerator.GetBytes(24))
            };
            user.PasswordHash = _hasher.HashPassword(user, model.Password);
            user.UserId = await _users.CreateAsync(user);

            var link = Url.Action(nameof(ConfirmEmail), "Account", new { userId = user.UserId, token = user.EmailConfirmationToken }, Request.Scheme)!;
            await SendOnboardingEmailsAsync(user, link);
            TempData["VerificationLink"] = link; // E-posta loga yazıldığı için bağlantı sayfada da gösterilir.

            await HttpContext.SignInAsync(user);
            _logger.LogInformation("Yeni kullanıcı kaydı: {Email}", user.Email);

            // "İlan Ver"den gelen kullanıcı doğrudan forma döner; diğerleri karakter analiziyle başlar.
            if (!string.IsNullOrEmpty(returnUrl) && Url.IsLocalUrl(returnUrl)) return LocalRedirect(returnUrl);
            return RedirectToAction(nameof(Quiz), new { onboarding = true });
        }

        private async Task SendOnboardingEmailsAsync(AppUser user, string verificationLink)
        {
            var (vSubject, vBody) = EmailTemplates.Verification(user.FullName, verificationLink);
            var (wSubject, wBody) = EmailTemplates.Welcome(user.FullName);
            await _email.SendAsync(user.Email, vSubject, vBody);
            await _email.SendAsync(user.Email, wSubject, wBody);
        }

        [HttpGet]
        public async Task<IActionResult> ConfirmEmail(int userId, string token)
        {
            var ok = !string.IsNullOrEmpty(token) && await _users.ConfirmEmailAsync(userId, token);
            if (ok && User.GetUserId() == userId)
            {
                // Çerezdeki "doğrulandı" bilgisini tazele.
                var user = await _users.GetByIdAsync(userId);
                if (user != null) await HttpContext.SignInAsync(user);
            }
            ViewData["Confirmed"] = ok;
            return View();
        }

        [Authorize]
        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> ResendVerification()
        {
            var user = await _users.GetByIdAsync(User.GetUserId() ?? 0);
            if (user == null || user.EmailConfirmed || user.EmailConfirmationToken == null) return RedirectToAction("Index", "Property");

            var link = Url.Action(nameof(ConfirmEmail), "Account", new { userId = user.UserId, token = user.EmailConfirmationToken }, Request.Scheme)!;
            var (subject, body) = EmailTemplates.Verification(user.FullName, link);
            await _email.SendAsync(user.Email, subject, body);
            TempData["VerificationLink"] = link; // E-posta loga yazıldığı için bağlantı sayfada da gösterilir.
            TempData["Toast"] = "Doğrulama e-postası tekrar gönderildi.";
            return Redirect(Request.Headers.Referer.ToString() is { Length: > 0 } r ? r : Url.Action("Index", "Property")!);
        }

        // ------------------------------------------------------------ Giriş / Çıkış
        [HttpGet]
        public IActionResult Login(string? returnUrl)
        {
            if (User.Identity?.IsAuthenticated == true) return LocalRedirectOrHome(returnUrl);
            return View(new LoginViewModel { ReturnUrl = returnUrl });
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        [EnableRateLimiting("auth")]
        public async Task<IActionResult> Login(LoginViewModel model)
        {
            if (!ModelState.IsValid) return View(model);

            var user = await _users.FindByEmailAsync(model.Email.Trim().ToLowerInvariant());
            var result = user == null ? PasswordVerificationResult.Failed : _hasher.VerifyHashedPassword(user, user.PasswordHash, model.Password);
            if (user == null || result == PasswordVerificationResult.Failed)
            {
                ModelState.AddModelError(string.Empty, "E-posta veya şifre hatalı.");
                return View(model);
            }

            await HttpContext.SignInAsync(user, model.RememberMe);

            // Belirli bir sayfaya dönmüyorsa ve analizi yoksa önce karakter analizine yönlendir.
            if (string.IsNullOrEmpty(model.ReturnUrl) && user.Quiz == null) return RedirectToAction(nameof(Quiz), new { onboarding = true });
            return LocalRedirectOrHome(model.ReturnUrl);
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Logout()
        {
            await HttpContext.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);
            return RedirectToAction("Index", "Property");
        }

        [HttpGet]
        public IActionResult AccessDenied(string? returnUrl)
        {
            ViewData["ReturnUrl"] = returnUrl;
            return View();
        }

        // ------------------------------------------------------------ Persona Quiz
        [Authorize]
        [HttpGet]
        public async Task<IActionResult> Quiz(bool onboarding = false)
        {
            var user = await _users.GetByIdAsync(User.GetUserId() ?? 0);
            if (user == null) return await ForceLogoutAsync();

            return View(new QuizPageModel
            {
                Profile = user.Quiz ?? new UserProfile(),
                IsOnboarding = onboarding,
                VerificationLink = TempData["VerificationLink"] as string
            });
        }

        [Authorize]
        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Quiz(UserProfile profile)
        {
            var userId = User.GetUserId();
            if (userId == null) return await ForceLogoutAsync();

            await _users.SaveQuizAsync(userId.Value, profile);
            TempData["Toast"] = "Karakter analizin kaydedildi; ilanlar sana göre sıralandı.";
            return RedirectToAction("Index", "Property");
        }

        /// <summary>Keşfet sayfasındaki anket modalından (Ajax) kayıt.</summary>
        [Authorize]
        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> SaveQuiz([FromBody] UserProfile profile)
        {
            var userId = User.GetUserId();
            if (userId == null) return Unauthorized();

            await _users.SaveQuizAsync(userId.Value, profile);
            return Json(new { saved = true, profile = profile.Normalize() });
        }

        private IActionResult LocalRedirectOrHome(string? returnUrl) =>
            !string.IsNullOrEmpty(returnUrl) && Url.IsLocalUrl(returnUrl) ? LocalRedirect(returnUrl) : RedirectToAction("Index", "Property");

        private async Task<IActionResult> ForceLogoutAsync()
        {
            // Çerez geçerli ama kullanıcı artık yok (ör. bellek içi veri sıfırlandı).
            await HttpContext.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);
            return RedirectToAction(nameof(Login));
        }
    }
}
