using System.Text;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace Locus.Tests.Unit
{
    /// <summary>Fotoğraf yükleme güvenliği: uzantı, boyut ve dosya imzası (sihirli bayt) kontrolü.</summary>
    [Trait("Category", "Unit")]
    public class PhotoValidationTests : IDisposable
    {
        private const long MaxBytes = 1024 * 1024; // test için 1 MB
        private readonly string _root = Path.Combine(Path.GetTempPath(), "locus-uploads-" + Guid.NewGuid().ToString("N"));
        private readonly PhotoService _photos;

        public PhotoValidationTests()
        {
            Directory.CreateDirectory(_root);
            var config = new ConfigurationBuilder()
                .AddInMemoryCollection(new Dictionary<string, string?>
                {
                    // Doğrulama veritabanına bağlanmaz; yalnızca kurucunun istediği ayar.
                    ["ConnectionStrings:DefaultConnection"] = "Server=localhost;Database=LocusUnitTest;Trusted_Connection=True;TrustServerCertificate=True;"
                })
                .Build();
            var db = new LocusDb(config, NullLogger<LocusDb>.Instance);
            _photos = new PhotoService(db, new FakeWebHostEnvironment(_root),
                Options.Create(new UploadOptions { Root = _root, MaxPhotoBytes = MaxBytes }), NullLogger<PhotoService>.Instance);
        }

        public void Dispose()
        {
            try { Directory.Delete(_root, recursive: true); } catch (IOException) { }
        }

        private static IFormFile Upload(string name, byte[] content, string contentType) =>
            new FormFile(new MemoryStream(content), 0, content.Length, "NewPhotos", name)
            {
                Headers = new HeaderDictionary(),
                ContentType = contentType
            };

        private static byte[] Webp(string fourCc)
        {
            var b = new byte[16];
            Encoding.ASCII.GetBytes("RIFF").CopyTo(b, 0);
            Encoding.ASCII.GetBytes(fourCc).CopyTo(b, 8);
            return b;
        }

        [Fact(DisplayName = "UT-80 · Geçerli PNG, JPEG ve WEBP kabul edilir")]
        public void Validate_AcceptsRealImages()
        {
            Assert.Null(_photos.Validate(Upload("salon.png", TestData.PngBytes, "image/png")));
            Assert.Null(_photos.Validate(Upload("mutfak.JPG", TestData.JpegHeader, "image/jpeg")));
            Assert.Null(_photos.Validate(Upload("banyo.jpeg", TestData.JpegHeader, "image/jpeg")));
            Assert.Null(_photos.Validate(Upload("balkon.webp", Webp("WEBP"), "image/webp")));
        }

        [Fact(DisplayName = "UT-81 · Uzantısı .jpg olan metin dosyası (sahte görsel) reddedilir")]
        public void Validate_RejectsFakeImage()
        {
            var error = _photos.Validate(Upload("virus.jpg", Encoding.UTF8.GetBytes("<?php echo 'x'; ?>"), "image/jpeg"));
            Assert.NotNull(error);
            Assert.Contains("görsel değil", error);
        }

        [Fact(DisplayName = "UT-82 · RIFF başlıklı ama WEBP olmayan dosya (ör. WAV) reddedilir")]
        public void Validate_RejectsRiffNonWebp()
        {
            Assert.NotNull(_photos.Validate(Upload("ses.webp", Webp("WAVE"), "image/webp")));
        }

        [Theory(DisplayName = "UT-83 · İzin verilmeyen türler reddedilir")]
        [InlineData("kat-plani.pdf", "application/pdf")]
        [InlineData("animasyon.gif", "image/gif")]
        [InlineData("script.svg", "image/svg+xml")]
        [InlineData("program.exe", "application/octet-stream")]
        public void Validate_RejectsOtherTypes(string name, string type)
        {
            var error = _photos.Validate(Upload(name, TestData.PngBytes, type));
            Assert.NotNull(error);
            Assert.Contains("yalnızca JPG, PNG veya WEBP", error);
        }

        [Fact(DisplayName = "UT-84 · Boş dosya reddedilir")]
        public void Validate_RejectsEmpty()
        {
            Assert.Contains("boş", _photos.Validate(Upload("bos.png", Array.Empty<byte>(), "image/png")));
        }

        [Fact(DisplayName = "UT-85 · Boyut sınırını aşan dosya reddedilir")]
        public void Validate_RejectsTooLarge()
        {
            var big = new byte[MaxBytes + 1];
            TestData.PngBytes.CopyTo(big, 0);
            Assert.Contains("MB sınırını aşıyor", _photos.Validate(Upload("buyuk.png", big, "image/png")));
        }
    }
}
