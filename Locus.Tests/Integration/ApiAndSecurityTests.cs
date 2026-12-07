using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

namespace Locus.Tests.Integration
{
    /// <summary>
    /// Uçtan uca HTTP testleri: sayfalar, Ajax uç noktaları, kimlik doğrulama, yetkilendirme ve güvenlik.
    /// Gereksinim: LocusDb.sql ile kurulmuş SQL Server veritabanı (örnek ilanlar ve hesaplar). Veritabanına kalıcı kayıt yazılmaz.
    /// </summary>
    [Trait("Category", "Integration")]
    public class ApiAndSecurityTests : IClassFixture<LocusWebFactory>
    {
        private readonly LocusWebFactory _factory;

        public ApiAndSecurityTests(LocusWebFactory factory) => _factory = factory;

        private async Task<JsonElement[]> GetPropertiesAsync(HttpClient client, string query = "")
        {
            var response = await client.GetAsync("/Property/FilterProperties" + query);
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
            return doc.RootElement.GetProperty("properties").EnumerateArray().Select(e => e.Clone()).ToArray();
        }

        // ------------------------------------------------------------ Sayfalar
        [Theory(DisplayName = "IT-01 · Herkese açık sayfalar açılır (200)")]
        [InlineData("/")]
        [InlineData("/giris")]
        [InlineData("/kayit")]
        [InlineData("/Account/Login")]
        public async Task PublicPages_Return200(string url)
        {
            var response = await _factory.NewClient().GetAsync(url);
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            Assert.Contains("Locus", await TestHttp.Text(response));
        }

        [Fact(DisplayName = "IT-02 · Olmayan sayfa özel 404 sayfasını gösterir")]
        public async Task UnknownPage_Returns404Page()
        {
            var response = await _factory.NewClient().GetAsync("/Property/OlmayanSayfa123");
            Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
            Assert.Contains("Sayfa bulunamadı", await TestHttp.Text(response));
        }

        [Fact(DisplayName = "IT-03 · Güvenlik başlıkları her yanıtta gönderilir")]
        public async Task SecurityHeaders_Present()
        {
            var response = await _factory.NewClient().GetAsync("/");
            Assert.Equal("nosniff", response.Headers.GetValues("X-Content-Type-Options").Single());
            Assert.Equal("DENY", response.Headers.GetValues("X-Frame-Options").Single());
            Assert.True(response.Headers.Contains("Referrer-Policy"));
        }

        // ------------------------------------------------------------ Arama API'si
        [Fact(DisplayName = "IT-04 · İlan arama API'si JSON döner; skorlar ve maliyetler hesaplanmış")]
        public async Task FilterProperties_ReturnsScoredListings()
        {
            var response = await _factory.NewClient().GetAsync("/Property/FilterProperties");
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            Assert.Equal("application/json", response.Content.Headers.ContentType?.MediaType);

            using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
            var root = doc.RootElement;
            Assert.Equal(35m, root.GetProperty("transitFare").GetDecimal());
            var props = root.GetProperty("properties").EnumerateArray().ToList();
            Assert.NotEmpty(props); // LocusDb.sql 21 örnek ilan ekler
            foreach (var p in props)
            {
                Assert.InRange(p.GetProperty("matchScore").GetInt32(), 30, 99);
                Assert.True(p.GetProperty("totalMonthlyCost").GetDecimal() >= p.GetProperty("rentPrice").GetDecimal());
            }
            Assert.True(root.GetProperty("recommendations").GetProperty("picks").GetArrayLength() <= 3);
        }

        [Fact(DisplayName = "IT-05 · İlçe filtresi yalnızca o ilçenin ilanlarını döner")]
        public async Task FilterProperties_ByDistrict()
        {
            var props = await GetPropertiesAsync(_factory.NewClient(), "?district=Kad%C4%B1k%C3%B6y");
            Assert.NotEmpty(props);
            Assert.All(props, p => Assert.Equal("Kadıköy", p.GetProperty("district").GetString()));
        }

        [Fact(DisplayName = "IT-06 · Serbest metin + detaylı filtre birlikte uygulanır")]
        public async Task FilterProperties_TextAndFilter()
        {
            var client = _factory.NewClient();
            var props = await GetPropertiesAsync(client, "?q=" + Uri.EscapeDataString("30 bin altı") + "&rooms=" + Uri.EscapeDataString("2+1"));
            Assert.All(props, p =>
            {
                Assert.True(p.GetProperty("rentPrice").GetDecimal() <= 30000);
                Assert.Equal("2+1", p.GetProperty("roomCount").GetString());
            });
        }

        [Fact(DisplayName = "IT-07 · Sıralama: kiraya göre artan")]
        public async Task FilterProperties_SortByRent()
        {
            var rents = (await GetPropertiesAsync(_factory.NewClient(), "?sort=rent"))
                .Select(p => p.GetProperty("rentPrice").GetDecimal()).ToList();
            Assert.Equal(rents.OrderBy(r => r).ToList(), rents);
        }

        [Theory(DisplayName = "IT-08 · SQL enjeksiyonu denemesi zarar vermez (tablo silinmez, 500 dönmez)")]
        [InlineData("q", "'; DROP TABLE Properties; --")]
        [InlineData("district", "Kadıköy'; DELETE FROM Users; --")]
        [InlineData("roomCount", "2+1' OR '1'='1")]
        public async Task FilterProperties_SqlInjectionIsHarmless(string param, string payload)
        {
            var client = _factory.NewClient();
            var before = (await GetPropertiesAsync(client)).Length;

            var response = await client.GetAsync($"/Property/FilterProperties?{param}={Uri.EscapeDataString(payload)}");
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);

            Assert.Equal(before, (await GetPropertiesAsync(client)).Length);
        }

        [Fact(DisplayName = "IT-09 · Arama metnindeki HTML/JS kodu yanıta ham olarak yansımaz (XSS)")]
        public async Task FilterProperties_XssEncoded()
        {
            var response = await _factory.NewClient().GetAsync("/Property/FilterProperties?q=" + Uri.EscapeDataString("<script>alert(1)</script>"));
            var raw = await response.Content.ReadAsStringAsync();
            Assert.DoesNotContain("<script>", raw);
        }

        [Fact(DisplayName = "IT-10 · Geçersiz sayı parametresi 500 hatası üretmez")]
        public async Task FilterProperties_InvalidNumber()
        {
            var response = await _factory.NewClient().GetAsync("/Property/FilterProperties?maxPrice=abc&minM2=-5");
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        }

        // ------------------------------------------------------------ Diğer Ajax uç noktaları
        [Fact(DisplayName = "IT-11 · Olmayan ilan: rota, yorum ve analiz uç noktaları 404 döner")]
        public async Task MissingListing_Returns404()
        {
            var client = _factory.NewClient();
            Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync("/Property/GetTransitRoutes?id=987654321")).StatusCode);
            Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync("/Property/GetReviews?id=987654321")).StatusCode);
            Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync("/Property/GetAiAnalysis?id=987654321")).StatusCode);
        }

        [Fact(DisplayName = "IT-12 · Gerçek ilan için risk analizi döner")]
        public async Task AiAnalysis_ForExistingListing()
        {
            var client = _factory.NewClient();
            var id = (await GetPropertiesAsync(client)).First().GetProperty("propertyId").GetInt32();
            var response = await client.GetAsync($"/Property/GetAiAnalysis?id={id}");
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
            Assert.Equal("rules", doc.RootElement.GetProperty("source").GetString());
            Assert.StartsWith("- ", doc.RootElement.GetProperty("analysis").GetString());
        }

        [Fact(DisplayName = "IT-13 · Yer arama: 2 karakterden kısa sorgu dış servise gitmeden boş döner")]
        public async Task GeoSearch_ShortQuery()
        {
            var response = await _factory.NewClient().GetAsync("/Geo/Search?q=a");
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
            Assert.Equal(0, doc.RootElement.GetProperty("places").GetArrayLength());
        }

        // ------------------------------------------------------------ Kimlik doğrulama
        [Fact(DisplayName = "IT-14 · Doğru bilgilerle giriş yapılır ve korumalı sayfa açılır")]
        public async Task Login_Success()
        {
            var client = _factory.NewClient();
            await TestHttp.LoginAsync(client, TestHttp.Searcher);
            Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/Property/Create")).StatusCode);
        }

        [Fact(DisplayName = "IT-15 · Yanlış şifre: giriş reddedilir, genel hata mesajı gösterilir")]
        public async Task Login_WrongPassword()
        {
            var response = await TestHttp.PostLoginAsync(_factory.NewClient(), TestHttp.Searcher, "YanlisSifre!");
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            Assert.Contains("E-posta veya şifre hatalı.", await TestHttp.Text(response));
        }

        [Fact(DisplayName = "IT-16 · Kayıtlı olmayan e-posta için de aynı mesaj (hesap varlığı sızdırılmaz)")]
        public async Task Login_UnknownEmail_SameMessage()
        {
            var response = await TestHttp.PostLoginAsync(_factory.NewClient(), "olmayan.kisi@locus.test", "Herhangi1!");
            Assert.Contains("E-posta veya şifre hatalı.", await TestHttp.Text(response));
        }

        [Fact(DisplayName = "IT-17 · Kayıt formu hatalı girdiyi reddeder ve mesajları gösterir")]
        public async Task Register_InvalidInput()
        {
            var client = _factory.NewClient();
            var token = TestHttp.FormToken(await client.GetStringAsync("/kayit"));
            var response = await client.PostAsync("/Account/Register", new FormUrlEncodedContent(new Dictionary<string, string>
            {
                ["FullName"] = "<script>alert('xss')</script>",
                ["Email"] = "gecersiz-eposta",
                ["Password"] = "123",
                ["ConfirmPassword"] = "456",
                ["__RequestVerificationToken"] = token
            }));

            Assert.Equal(HttpStatusCode.OK, response.StatusCode); // form yeniden gösterilir, yönlendirme yok
            var raw = await response.Content.ReadAsStringAsync();
            Assert.DoesNotContain("<script>alert('xss')</script>", raw); // girdi HTML olarak kodlanır
            var text = System.Net.WebUtility.HtmlDecode(raw);
            Assert.Contains("Geçerli bir e-posta adresi girin.", text);
            Assert.Contains("Şifre en az 8 karakter olmalıdır.", text);
        }

        [Fact(DisplayName = "IT-18 · Girişsiz kullanıcı ilan verme sayfasında giriş sayfasına yönlendirilir")]
        public async Task Anonymous_RedirectedToLogin()
        {
            var response = await _factory.NewClient().GetAsync("/Property/Create");
            Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
            Assert.Contains("/Account/Login", response.Headers.Location!.ToString());
        }

        [Fact(DisplayName = "IT-19 · Girişsiz Ajax isteği yönlendirme yerine 401 alır")]
        public async Task Anonymous_AjaxGets401()
        {
            var request = new HttpRequestMessage(HttpMethod.Post, "/Property/ToggleFavorite?id=1");
            request.Headers.Add("X-Requested-With", "XMLHttpRequest");
            var response = await _factory.NewClient().SendAsync(request);
            Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        }

        // ------------------------------------------------------------ CSRF ve yetkilendirme
        [Fact(DisplayName = "IT-20 · Anti-forgery jetonu olmayan form gönderimi reddedilir (CSRF, 400)")]
        public async Task Post_WithoutAntiforgery_Rejected()
        {
            var response = await _factory.NewClient().PostAsync("/Account/Login", new FormUrlEncodedContent(new Dictionary<string, string>
            {
                ["Email"] = TestHttp.Searcher,
                ["Password"] = TestHttp.Password
            }));
            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        }

        [Fact(DisplayName = "IT-21 · Giriş yapmış kullanıcının jetonsuz Ajax isteği de reddedilir")]
        public async Task AjaxPost_WithoutToken_Rejected()
        {
            var client = _factory.NewClient();
            await TestHttp.LoginAsync(client, TestHttp.Searcher);
            var request = new HttpRequestMessage(HttpMethod.Post, "/Property/ToggleFavorite?id=1");
            request.Headers.Add("X-Requested-With", "XMLHttpRequest");
            Assert.Equal(HttpStatusCode.BadRequest, (await client.SendAsync(request)).StatusCode);
        }

        [Fact(DisplayName = "IT-22 · Başkasının ilanı düzenlenemez (404), sahibi düzenleyebilir (200)")]
        public async Task Edit_OnlyOwner()
        {
            var lookup = _factory.NewClient();
            var mehmetsListing = (await GetPropertiesAsync(lookup))
                .First(p => p.GetProperty("landlordName").GetString()?.StartsWith("Mehmet") == true)
                .GetProperty("propertyId").GetInt32();

            var stranger = _factory.NewClient();
            await TestHttp.LoginAsync(stranger, TestHttp.Searcher);
            Assert.Equal(HttpStatusCode.NotFound, (await stranger.GetAsync($"/Property/Edit/{mehmetsListing}")).StatusCode);

            var owner = _factory.NewClient();
            await TestHttp.LoginAsync(owner, TestHttp.Landlord);
            Assert.Equal(HttpStatusCode.OK, (await owner.GetAsync($"/Property/Edit/{mehmetsListing}")).StatusCode);
        }

        [Fact(DisplayName = "IT-23 · Ev sahibi kendi ilanına yorum yapamaz (400)")]
        public async Task Review_OwnListingRejected()
        {
            var client = _factory.NewClient();
            await TestHttp.LoginAsync(client, TestHttp.Landlord);
            var ownId = (await GetPropertiesAsync(client))
                .First(p => p.GetProperty("landlordName").GetString()?.StartsWith("Mehmet") == true)
                .GetProperty("propertyId").GetInt32();
            var token = TestHttp.AjaxToken(await client.GetStringAsync("/"));

            var request = new HttpRequestMessage(HttpMethod.Post, "/Property/AddReview")
            {
                Content = JsonContent.Create(new { propertyId = ownId, rating = 5, heatingRating = 5, landlordRating = 5, cleanlinessRating = 5, comment = "Harika" })
            };
            request.Headers.Add("RequestVerificationToken", token);
            request.Headers.Add("X-Requested-With", "XMLHttpRequest");
            var response = await client.SendAsync(request);

            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
            using var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync()); // JSON, Türkçe karakterleri \uXXXX olarak kodlar
            Assert.Equal("Kendi ilanını değerlendiremezsin.", body.RootElement.GetProperty("error").GetString());
        }

        [Fact(DisplayName = "IT-24 · Geçersiz puanlı yorum doğrulamada reddedilir (400)")]
        public async Task Review_InvalidRatingRejected()
        {
            var client = _factory.NewClient();
            await TestHttp.LoginAsync(client, TestHttp.Searcher);
            var anyId = (await GetPropertiesAsync(client)).First().GetProperty("propertyId").GetInt32();
            var token = TestHttp.AjaxToken(await client.GetStringAsync("/"));

            var request = new HttpRequestMessage(HttpMethod.Post, "/Property/AddReview")
            {
                Content = JsonContent.Create(new { propertyId = anyId, rating = 9, heatingRating = 0, landlordRating = 5, cleanlinessRating = 5 })
            };
            request.Headers.Add("RequestVerificationToken", token);
            request.Headers.Add("X-Requested-With", "XMLHttpRequest");
            Assert.Equal(HttpStatusCode.BadRequest, (await client.SendAsync(request)).StatusCode);
        }

        [Fact(DisplayName = "IT-25 · Dış adrese yönlendirme (open redirect) engellenir")]
        public async Task Login_ExternalReturnUrlIgnored()
        {
            var client = _factory.NewClient();
            var token = TestHttp.FormToken(await client.GetStringAsync("/Account/Login"));
            var response = await client.PostAsync("/Account/Login", new FormUrlEncodedContent(new Dictionary<string, string>
            {
                ["Email"] = TestHttp.Searcher,
                ["Password"] = TestHttp.Password,
                ["ReturnUrl"] = "https://kotu-site.example/phish",
                ["__RequestVerificationToken"] = token
            }));
            Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
            Assert.DoesNotContain("kotu-site", response.Headers.Location!.ToString());
        }
    }

    /// <summary>Kaba kuvvet koruması ayrı uygulama örneğinde (düşük limit) test edilir.</summary>
    [Trait("Category", "Integration")]
    public class RateLimitTests : IClassFixture<StrictRateLimitFactory>
    {
        private readonly StrictRateLimitFactory _factory;

        public RateLimitTests(StrictRateLimitFactory factory) => _factory = factory;

        [Fact(DisplayName = "IT-26 · Art arda giriş denemeleri sınırı aşınca 429 döner (brute force koruması)")]
        public async Task Login_TooManyAttempts_Returns429()
        {
            var client = _factory.NewClient();
            for (int i = 0; i < StrictRateLimitFactory.Limit; i++)
            {
                var ok = await TestHttp.PostLoginAsync(client, TestHttp.Searcher, "YanlisSifre!" + i);
                Assert.Equal(HttpStatusCode.OK, ok.StatusCode);
            }

            var blocked = await TestHttp.PostLoginAsync(client, TestHttp.Searcher, TestHttp.Password);
            Assert.Equal((HttpStatusCode)429, blocked.StatusCode);
            Assert.Contains("Çok fazla deneme", await TestHttp.Text(blocked));
        }
    }
}
