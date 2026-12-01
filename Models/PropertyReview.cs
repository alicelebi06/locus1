using System.ComponentModel.DataAnnotations;

namespace Locus.Models
{
    public class PropertyReview
    {
        public int ReviewId { get; set; }
        public int PropertyId { get; set; }
        public int UserId { get; set; }
        public int LandlordId { get; set; }
        public int Rating { get; set; }
        public int HeatingRating { get; set; }
        public int LandlordRating { get; set; }
        public int CleanlinessRating { get; set; }
        public string Comment { get; set; } = string.Empty;

        /// <summary>Kiracının ev sahibi hakkındaki görüşü (isteğe bağlı). Ev sahibi profilinde ayrı listelenir.</summary>
        public string? LandlordComment { get; set; }

        public DateTime CreatedAt { get; set; }

        // Birleştirilen alanlar
        public string? ReviewerName { get; set; }
        public string? PropertyTitle { get; set; }

        /// <summary>Tek yorumun ağırlıklı puanı (bkz. <see cref="ReviewSummary.Weights"/>).</summary>
        public double WeightedScore =>
            Rating * ReviewSummary.Weights.Overall + LandlordRating * ReviewSummary.Weights.Landlord +
            HeatingRating * ReviewSummary.Weights.Heating + CleanlinessRating * ReviewSummary.Weights.Cleanliness;
    }

    /// <summary>Bir ev sahibinin veya ilanın aldığı yorumların özeti.</summary>
    public record ReviewSummary(int Count, double Weighted, double Overall, double Heating, double Landlord, double Cleanliness)
    {
        /// <summary>Genel deneyim %40, ev sahibi iletişimi %30, ısınma %15, temizlik %15.</summary>
        public static readonly (double Overall, double Landlord, double Heating, double Cleanliness) Weights = (0.40, 0.30, 0.15, 0.15);

        public static readonly ReviewSummary Empty = new(0, 0, 0, 0, 0, 0);

        public static ReviewSummary From(IReadOnlyCollection<PropertyReview> reviews)
        {
            if (reviews.Count == 0) return Empty;
            static double R(double v) => Math.Round(v, 1);
            return new ReviewSummary(
                reviews.Count,
                R(reviews.Average(r => r.WeightedScore)),
                R(reviews.Average(r => r.Rating)),
                R(reviews.Average(r => r.HeatingRating)),
                R(reviews.Average(r => r.LandlordRating)),
                R(reviews.Average(r => r.CleanlinessRating)));
        }
    }

    public class ReviewCreateModel
    {
        public int PropertyId { get; set; }

        [Range(1, 5)] public int Rating { get; set; }
        [Range(1, 5)] public int HeatingRating { get; set; }
        [Range(1, 5)] public int LandlordRating { get; set; }
        [Range(1, 5)] public int CleanlinessRating { get; set; }

        // Alt sınır yok: kullanıcı istediği uzunlukta yorum yazabilir (yalnızca puan da verebilir).
        // Üst sınır veritabanı kolon boyutudur.
        [StringLength(1000, ErrorMessage = "Yorum en fazla 1000 karakter olabilir.")]
        public string? Comment { get; set; }

        [StringLength(1000, ErrorMessage = "Ev sahibi hakkındaki görüş en fazla 1000 karakter olabilir.")]
        public string? LandlordComment { get; set; }
    }
}
