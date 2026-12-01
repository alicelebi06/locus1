namespace Locus.Models
{
    /// <summary>
    /// Locus kullanıcısı. Tek hesap tipi vardır: her kullanıcı hem ev arayabilir (karakter analizi, favoriler, yorum)
    /// hem de ilan verebilir. İlanı olan kullanıcı, profilinde ev sahibi olarak aldığı yorumlarla görünür.
    /// </summary>
    public class AppUser
    {
        public int UserId { get; set; }
        public string FullName { get; set; } = string.Empty;
        public string Email { get; set; } = string.Empty;
        public string? PhoneNumber { get; set; }
        public string PasswordHash { get; set; } = string.Empty;
        public string? TargetLocation { get; set; }
        public double? TargetLat { get; set; }
        public double? TargetLng { get; set; }
        public string? QuizAnswersJson { get; set; }
        public bool EmailConfirmed { get; set; }
        public string? EmailConfirmationToken { get; set; }
        public DateTime CreatedAt { get; set; }

        public UserProfile? Quiz => UserProfile.FromJson(QuizAnswersJson);

        public string Initials => string.Concat(FullName.Split(' ', StringSplitOptions.RemoveEmptyEntries).Take(2).Select(w => char.ToUpper(w[0])));
    }
}
