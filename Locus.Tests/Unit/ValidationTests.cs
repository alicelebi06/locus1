using System.ComponentModel.DataAnnotations;

namespace Locus.Tests.Unit
{
    /// <summary>Form doğrulamaları (sunucu tarafı): ilan formu, kayıt formu, yorum formu ve telefon biçimi.</summary>
    [Trait("Category", "Unit")]
    public class ValidationTests
    {
        private static List<ValidationResult> Validate(object model)
        {
            var results = new List<ValidationResult>();
            Validator.TryValidateObject(model, new ValidationContext(model), results, validateAllProperties: true);
            return results;
        }

        private static bool HasError(List<ValidationResult> results, string member) =>
            results.Any(r => r.MemberNames.Contains(member));

        // ------------------------------------------------------------ İlan formu
        [Fact(DisplayName = "UT-41 · Eksiksiz ilan formu doğrulamadan geçer")]
        public void Listing_Valid()
        {
            Assert.Empty(Validate(TestData.ValidListingForm()));
        }

        public static TheoryData<string, Action<PropertyCreateModel>> InvalidListings => new()
        {
            { nameof(PropertyCreateModel.Title), m => m.Title = "" },
            { nameof(PropertyCreateModel.Title), m => m.Title = new string('a', 151) },
            { nameof(PropertyCreateModel.Address), m => m.Address = "" },
            { nameof(PropertyCreateModel.Latitude), m => m.Latitude = 39.93 },           // Ankara
            { nameof(PropertyCreateModel.Longitude), m => m.Longitude = 32.85 },
            { nameof(PropertyCreateModel.RentPrice), m => m.RentPrice = 500 },
            { nameof(PropertyCreateModel.RentPrice), m => m.RentPrice = 2_000_000 },
            { nameof(PropertyCreateModel.Dues), m => m.Dues = -1 },
            { nameof(PropertyCreateModel.GrossSquareMeters), m => m.GrossSquareMeters = 5 },
            { nameof(PropertyCreateModel.RoomCount), m => m.RoomCount = "iki artı bir" },
            { nameof(PropertyCreateModel.TotalFloors), m => m.TotalFloors = 0 },
            { nameof(PropertyCreateModel.BathroomCount), m => m.BathroomCount = 0 },
            { nameof(PropertyCreateModel.Description), m => m.Description = new string('x', 2001) }
        };

        [Theory(DisplayName = "UT-42 · Alan kuralları: zorunlu, uzunluk, aralık ve biçim")]
        [MemberData(nameof(InvalidListings))]
        public void Listing_FieldRules(string member, Action<PropertyCreateModel> breakIt)
        {
            Assert.True(HasError(Validate(TestData.ValidListingForm(breakIt)), member));
        }

        public static TheoryData<string, Action<PropertyCreateModel>> InvalidListingCombinations => new()
        {
            { nameof(PropertyCreateModel.NetSquareMeters), m => { m.GrossSquareMeters = 60; m.NetSquareMeters = 80; } },
            { nameof(PropertyCreateModel.FloorNumber), m => { m.TotalFloors = 3; m.FloorNumber = 5; } },
            { nameof(PropertyCreateModel.District), m => m.District = "Paris" },
            { nameof(PropertyCreateModel.ContactPhone), m => m.ContactPhone = "12345" },
            { nameof(PropertyCreateModel.ContactPhone), m => m.ContactPhone = "0212 555 55 55" },   // sabit hat
            { nameof(PropertyCreateModel.ComplexName), m => { m.IsInComplex = true; m.ComplexName = " "; } },
            { nameof(PropertyCreateModel.HeatingType), m => m.HeatingType = "Nükleer" },
            { nameof(PropertyCreateModel.Facade), m => m.Facade = "Up" },
            { nameof(PropertyCreateModel.DeedStatus), m => m.DeedStatus = "<script>" },
            { nameof(PropertyCreateModel.EnergyRating), m => m.EnergyRating = "Z" }
        };

        [Theory(DisplayName = "UT-43 · İş kuralları: net ≤ brüt, kat ≤ kat sayısı, listeden seçim, cep telefonu")]
        [MemberData(nameof(InvalidListingCombinations))]
        public void Listing_BusinessRules(string member, Action<PropertyCreateModel> breakIt)
        {
            var errors = Validate(TestData.ValidListingForm(breakIt));
            Assert.True(HasError(errors, member), string.Join(" | ", errors.Select(e => e.ErrorMessage)));
        }

        [Fact(DisplayName = "UT-44 · Site adı yalnızca site içindeki ilanlarda zorunlu")]
        public void Listing_ComplexNameOptionalOutsideComplex()
        {
            Assert.Empty(Validate(TestData.ValidListingForm(m => { m.IsInComplex = false; m.ComplexName = null; })));
            Assert.Empty(Validate(TestData.ValidListingForm(m => { m.IsInComplex = true; m.ComplexName = "Moda Evleri"; })));
        }

        [Fact(DisplayName = "UT-45 · İlçe küçük harf / Türkçe karaktersiz yazılsa da kabul edilir")]
        public void Listing_DistrictFolded()
        {
            Assert.Empty(Validate(TestData.ValidListingForm(m => m.District = "kadikoy")));
        }

        // ------------------------------------------------------------ Kayıt formu
        private static RegisterViewModel ValidRegister(Action<RegisterViewModel>? configure = null)
        {
            var m = new RegisterViewModel
            {
                FullName = "Test Kullanıcı",
                Email = "test.kullanici@locus.test",
                PhoneNumber = null,
                Password = "GucluSifre1!",
                ConfirmPassword = "GucluSifre1!"
            };
            configure?.Invoke(m);
            return m;
        }

        [Fact(DisplayName = "UT-46 · Geçerli kayıt formu (telefon isteğe bağlı)")]
        public void Register_Valid()
        {
            Assert.Empty(Validate(ValidRegister()));
            Assert.Empty(Validate(ValidRegister(m => m.PhoneNumber = "0532 418 27 63")));
        }

        public static TheoryData<string, Action<RegisterViewModel>> InvalidRegisters => new()
        {
            { nameof(RegisterViewModel.FullName), m => m.FullName = "" },
            { nameof(RegisterViewModel.FullName), m => m.FullName = "Al" },
            { nameof(RegisterViewModel.Email), m => m.Email = "gecersiz-eposta" },
            { nameof(RegisterViewModel.Password), m => { m.Password = "1234567"; m.ConfirmPassword = "1234567"; } },
            { nameof(RegisterViewModel.ConfirmPassword), m => m.ConfirmPassword = "BaskaSifre1!" },
            { nameof(RegisterViewModel.PhoneNumber), m => m.PhoneNumber = "123" }
        };

        [Theory(DisplayName = "UT-47 · Kayıt formu kuralları (ad, e-posta, şifre ≥ 8, şifre tekrarı, telefon)")]
        [MemberData(nameof(InvalidRegisters))]
        public void Register_Rules(string member, Action<RegisterViewModel> breakIt)
        {
            Assert.True(HasError(Validate(ValidRegister(breakIt)), member));
        }

        // ------------------------------------------------------------ Yorum formu
        private static ReviewCreateModel Review(string? comment = null, string? landlord = null, int rating = 5) => new()
        {
            PropertyId = 1, Rating = rating, HeatingRating = 4, LandlordRating = 4, CleanlinessRating = 5,
            Comment = comment, LandlordComment = landlord
        };

        [Theory(DisplayName = "UT-48 · Yorumda alt karakter sınırı yok (boş, 1 karakter ve 1000 karakter geçerli)")]
        [InlineData(null)]
        [InlineData("")]
        [InlineData("İ")]
        [InlineData("Güzel.")]
        public void Review_NoMinimumLength(string? comment)
        {
            Assert.Empty(Validate(Review(comment, comment)));
            Assert.Empty(Validate(Review(new string('a', 1000), new string('b', 1000))));
        }

        [Fact(DisplayName = "UT-49 · Yorum ve ev sahibi görüşü en fazla 1000 karakter")]
        public void Review_MaxLength()
        {
            Assert.True(HasError(Validate(Review(new string('a', 1001))), nameof(ReviewCreateModel.Comment)));
            Assert.True(HasError(Validate(Review(landlord: new string('a', 1001))), nameof(ReviewCreateModel.LandlordComment)));
        }

        [Theory(DisplayName = "UT-50 · Puanlar 1–5 aralığında olmalı")]
        [InlineData(0)]
        [InlineData(6)]
        [InlineData(-3)]
        public void Review_RatingRange(int rating)
        {
            Assert.True(HasError(Validate(Review(rating: rating)), nameof(ReviewCreateModel.Rating)));
        }

        // ------------------------------------------------------------ Telefon
        [Theory(DisplayName = "UT-51 · Cep telefonu farklı yazımlardan 05XX XXX XX XX biçimine getirilir")]
        [InlineData("05324182763", "0532 418 27 63")]
        [InlineData("5324182763", "0532 418 27 63")]
        [InlineData("+90 532 418 27 63", "0532 418 27 63")]
        [InlineData("0 (532) 418-27-63", "0532 418 27 63")]
        public void Phone_Normalizes(string input, string expected)
        {
            Assert.Equal(expected, Phone.Normalize(input));
        }

        [Theory(DisplayName = "UT-52 · Geçersiz telefon numaraları reddedilir")]
        [InlineData(null)]
        [InlineData("")]
        [InlineData("abc")]
        [InlineData("0532 418 27")]
        [InlineData("02125555555")]
        [InlineData("053241827630")]
        public void Phone_Rejects(string? input)
        {
            Assert.Null(Phone.Normalize(input));
        }
    }
}
