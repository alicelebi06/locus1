using System.ComponentModel.DataAnnotations;
using System.Text.RegularExpressions;

namespace Locus.Models
{
    public class RegisterViewModel : IValidatableObject
    {
        [Required(ErrorMessage = "Ad soyad zorunludur.")]
        [StringLength(100, MinimumLength = 3, ErrorMessage = "Ad soyad 3-100 karakter olmalıdır.")]
        [Display(Name = "Ad Soyad")]
        public string FullName { get; set; } = string.Empty;

        [Required(ErrorMessage = "E-posta zorunludur.")]
        [EmailAddress(ErrorMessage = "Geçerli bir e-posta adresi girin.")]
        [StringLength(100)]
        [Display(Name = "E-posta")]
        public string Email { get; set; } = string.Empty;

        [Display(Name = "Telefon Numarası")]
        [StringLength(20)]
        public string? PhoneNumber { get; set; }

        [Required(ErrorMessage = "Şifre zorunludur.")]
        [StringLength(100, MinimumLength = 8, ErrorMessage = "Şifre en az 8 karakter olmalıdır.")]
        [DataType(DataType.Password)]
        [Display(Name = "Şifre")]
        public string Password { get; set; } = string.Empty;

        [DataType(DataType.Password)]
        [Compare(nameof(Password), ErrorMessage = "Şifreler eşleşmiyor.")]
        [Display(Name = "Şifre (tekrar)")]
        public string ConfirmPassword { get; set; } = string.Empty;

        public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
        {
            // Telefon kayıtta isteğe bağlıdır; ilan verirken iletişim telefonu istenir.
            if (!string.IsNullOrWhiteSpace(PhoneNumber) && Phone.Normalize(PhoneNumber) == null)
                yield return new ValidationResult("Telefon numarası 05XX XXX XX XX biçiminde olmalıdır.", new[] { nameof(PhoneNumber) });
        }
    }

    public class LoginViewModel
    {
        [Required(ErrorMessage = "E-posta zorunludur.")]
        [EmailAddress(ErrorMessage = "Geçerli bir e-posta adresi girin.")]
        [Display(Name = "E-posta")]
        public string Email { get; set; } = string.Empty;

        [Required(ErrorMessage = "Şifre zorunludur.")]
        [DataType(DataType.Password)]
        [Display(Name = "Şifre")]
        public string Password { get; set; } = string.Empty;

        [Display(Name = "Beni hatırla")]
        public bool RememberMe { get; set; } = true;

        public string? ReturnUrl { get; set; }
    }

    public static partial class Phone
    {
        /// <summary>Türk cep numarasını "05XX XXX XX XX" biçimine getirir; geçersizse null.</summary>
        public static string? Normalize(string? input)
        {
            if (string.IsNullOrWhiteSpace(input)) return null;
            var digits = NonDigits().Replace(input, "");
            if (digits.StartsWith("90") && digits.Length == 12) digits = digits[2..];
            if (digits.Length == 10 && digits[0] == '5') digits = "0" + digits;
            if (digits.Length != 11 || !digits.StartsWith("05")) return null;
            return $"{digits[..4]} {digits[4..7]} {digits[7..9]} {digits[9..]}";
        }

        [GeneratedRegex(@"\D")]
        private static partial Regex NonDigits();
    }

    /// <summary>Birleşik kullanıcı profili: ilanları, ev sahibi olarak aldığı yorumlar ve (kendi profilinde) favorileri.</summary>
    public class LandlordProfileViewModel
    {
        public AppUser Landlord { get; init; } = new();
        public IReadOnlyList<Property> ActiveListings { get; init; } = Array.Empty<Property>();
        public IReadOnlyList<Property> PastListings { get; init; } = Array.Empty<Property>();
        public IReadOnlyList<PropertyReview> Reviews { get; init; } = Array.Empty<PropertyReview>();
        public ReviewSummary Summary { get; init; } = ReviewSummary.Empty;
        public IReadOnlyList<Property> Favorites { get; init; } = Array.Empty<Property>();
        public bool IsOwnProfile { get; init; }
        public bool HasListings => ActiveListings.Count + PastListings.Count > 0;
    }

    public class QuizPageModel
    {
        public UserProfile Profile { get; init; } = new();
        public bool IsOnboarding { get; init; }
        public string? VerificationLink { get; init; }
    }
}
