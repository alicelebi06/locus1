using System.Security.Claims;
using Locus.Models;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;

namespace Locus.Services
{
    public static class AuthExtensions
    {
        public const string EmailConfirmedClaim = "email_confirmed";

        public static int? GetUserId(this ClaimsPrincipal user) =>
            int.TryParse(user.FindFirstValue(ClaimTypes.NameIdentifier), out var id) ? id : null;

        public static bool IsEmailConfirmed(this ClaimsPrincipal user) => user.FindFirstValue(EmailConfirmedClaim) == "true";

        public static Task SignInAsync(this HttpContext http, AppUser user, bool persistent = true)
        {
            var claims = new List<Claim>
            {
                new(ClaimTypes.NameIdentifier, user.UserId.ToString()),
                new(ClaimTypes.Name, user.FullName),
                new(ClaimTypes.Email, user.Email),
                new(EmailConfirmedClaim, user.EmailConfirmed ? "true" : "false")
            };
            var principal = new ClaimsPrincipal(new ClaimsIdentity(claims, CookieAuthenticationDefaults.AuthenticationScheme));
            return http.SignInAsync(CookieAuthenticationDefaults.AuthenticationScheme, principal,
                new AuthenticationProperties { IsPersistent = persistent, ExpiresUtc = DateTimeOffset.UtcNow.AddDays(14) });
        }
    }
}
