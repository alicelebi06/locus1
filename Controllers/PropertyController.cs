using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Locus.Models;
using Locus.Services;

namespace Locus.Controllers
{
    public class PropertyController : Controller
    {
        private const long MaxUploadBytes = 200L * 1024 * 1024;

        private readonly PropertyRepository _repository;
        private readonly ReviewRepository _reviews;
        private readonly UserRepository _users;
        private readonly TransitService _transit;
        private readonly PhotoService _photos;
        private readonly RecommendationService _recommender;
        private readonly ILogger<PropertyController> _logger;

        public PropertyController(PropertyRepository repository, ReviewRepository reviews, UserRepository users,
                                  TransitService transit, PhotoService photos, RecommendationService recommender,
                                  ILogger<PropertyController> logger)
        {
            _repository = repository;
            _reviews = reviews;
            _users = users;
            _transit = transit;
            _photos = photos;
            _recommender = recommender;
            _logger = logger;
        }

        public async Task<IActionResult> Index()
        {
            ViewData["FullBleed"] = true;

            // Giriş yapmış kullanıcının analizi sunucudan gelir; misafirde tarayıcıdaki profil kullanılır.
            var userId = User.GetUserId();
            var user = userId == null ? null : await _users.GetByIdAsync(userId.Value);
            ViewData["ServerProfile"] = user?.Quiz;
            ViewData["CurrentUser"] = user;
            ViewData["AiEnabled"] = _recommender.AiEnabled;
            return View(Campus.All);
        }

        // ------------------------------------------------------------ Arama
        /// <summary>
        /// Ajax arama uç noktası. q = serbest metin ("kadıköy 2+1 eşyalı 30 bin altı"), district = ilçe listesi seçimi.
        /// Tersine arama: maxCommute verilirse hedefe o dakikadan uzak ilanlar elenir. Yanıtta "Sana özel öneriler" de döner.
        /// </summary>
        [HttpGet]
        public async Task<IActionResult> FilterProperties(decimal? maxPrice, string? roomCount, int? maxCommute,
                                                          string? target, string? mode, string? lifestyle,
                                                          string? schedule, string? light, string? sort,
                                                          string? q, string? district,
                                                          string? targetName, double? targetLat, double? targetLng,
                                                          [FromQuery] ListingFilter? filter)
        {
            try
            {
                var profile = UserProfile.From(target, mode, lifestyle, schedule, light, targetName, targetLat, targetLng);
                var query = SearchQuery.Parse(q, district);
                var properties = await SearchAsync(maxPrice, roomCount, maxCommute, profile, query, filter);

                properties = sort switch
                {
                    "price" => properties.OrderBy(p => p.TotalMonthlyCost).ToList(),
                    "rent" => properties.OrderBy(p => p.RentPrice).ToList(),
                    "commute" => properties.OrderBy(p => p.CommuteMinutes).ToList(),
                    "newest" => properties.OrderByDescending(p => p.CreatedAt).ToList(),
                    _ => properties.OrderByDescending(p => p.MatchScore).ToList()
                };

                return Json(new
                {
                    target = profile.Target,
                    transitFare = LocusScoring.TransitFare,
                    travelMode = TransportModes.GoogleTravelMode(profile.TransportMode),
                    fuel = new { pricePerLiter = LocusScoring.FuelPricePerLiter, litersPer100Km = LocusScoring.FuelLitersPer100Km, days = LocusScoring.CommuteDaysPerMonth },
                    understood = query.Chips,
                    recommendations = _recommender.Recommend(properties, profile),
                    properties
                });
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "İlan filtreleme başarısız.");
                var error = ex is Microsoft.Data.SqlClient.SqlException sql && LocusDb.IsSchemaMismatch(sql)
                    ? "Veritabanı şeması güncel değil: LocusDb.sql dosyasını yeniden çalıştırın."
                    : ex is Microsoft.Data.SqlClient.SqlException s2 && LocusDb.IsTransient(s2)
                        ? "Veritabanına şu an ulaşılamıyor; birkaç saniye sonra tekrar dene."
                        : "İlanlar şu an yüklenemedi.";
                return StatusCode(500, new { error, properties = Array.Empty<Property>() });
            }
        }

        /// <summary>"Yapay zekâ ile yorumlat": aynı kriterlerle Gemini'ye (ücretsiz katman, anahtar varsa) öneri yazdırır.</summary>
        [HttpGet]
        public async Task<IActionResult> Recommend(decimal? maxPrice, string? roomCount, int? maxCommute,
                                                   string? target, string? mode, string? lifestyle, string? schedule, string? light,
                                                   string? q, string? district, string? targetName, double? targetLat, double? targetLng,
                                                   [FromQuery] ListingFilter? filter, CancellationToken ct)
        {
            var profile = UserProfile.From(target, mode, lifestyle, schedule, light, targetName, targetLat, targetLng);
            var properties = await SearchAsync(maxPrice, roomCount, maxCommute, profile, SearchQuery.Parse(q, district), filter);
            var result = await _recommender.RecommendWithAiAsync(properties, profile, ct);
            return Json(result);
        }

        private async Task<List<Property>> SearchAsync(decimal? maxPrice, string? roomCount, int? maxCommute, UserProfile profile,
                                                       SearchQuery query, ListingFilter? filter = null)
        {
            // Tek ilçe seçiliyse veritabanında (sp_FilterProperties) süz; diğer ölçütler bellekte uygulanır.
            var dbDistrict = query.Districts.Count == 1 ? query.Districts.First() : null;
            var effectiveMax = new[] { maxPrice, query.MaxPrice }.Where(x => x != null).Select(x => x!.Value).DefaultIfEmpty().Min();
            var properties = await _repository.GetAsync(effectiveMax > 0 ? effectiveMax : null,
                string.IsNullOrWhiteSpace(roomCount) ? null : roomCount, dbDistrict);

            var summaries = await _reviews.GetLandlordSummariesAsync();
            var favorites = User.GetUserId() is int uid ? await _users.GetFavoriteIdsAsync(uid) : new HashSet<int>();

            foreach (var p in properties)
            {
                LocusScoring.Enrich(p, profile);
                if (summaries.TryGetValue(p.LandlordId, out var s))
                {
                    p.LandlordRating = s.Weighted;
                    p.LandlordReviewCount = s.Count;
                }
                p.IsFavorite = favorites.Contains(p.PropertyId);
            }

            properties = properties.Where(query.Matches).ToList();
            if (maxCommute is > 0) properties = properties.Where(p => p.CommuteMinutes <= maxCommute).ToList();

            var photos = await _photos.GetForPropertiesAsync(properties.Select(p => p.PropertyId).ToList());
            foreach (var p in properties)
                if (photos.TryGetValue(p.PropertyId, out var list)) p.Photos = list;

            // Detaylı filtre (oda, ısıtma, m², kat, otopark …) — fotoğraf ve semt bilgisi yüklendikten sonra
            if (filter is { ActiveCount: > 0 }) properties = properties.Where(filter.Matches).ToList();
            return properties;
        }

        /// <summary>Risk &amp; Fırsat Dedektörü (Ajax): ilan verilerinden kural tabanlı analiz döner.</summary>
        [HttpGet]
        public async Task<IActionResult> GetAiAnalysis(int id)
        {
            var property = await _repository.GetByIdAsync(id);
            if (property == null || !property.IsActive) return NotFound(new { error = "İlan bulunamadı." });
            LocusScoring.ApplyVibe(property);
            return Json(new { analysis = PropertyAnalyzer.Analyze(property), source = "rules" });
        }

        // ------------------------------------------------------------ Toplu taşıma
        /// <summary>
        /// Toplu taşıma alternatifleri (Ajax): ilandan hedefe otobüs / metro / vapur rotaları.
        /// when = "now" (şimdi) | "morning" (bir sonraki iş günü 08:00). Özel hedef targetName/Lat/Lng ile verilir.
        /// </summary>
        [HttpGet]
        public async Task<IActionResult> GetTransitRoutes(int id, string? target, string? when, string? targetName, double? targetLat, double? targetLng,
                                                          CancellationToken ct)
        {
            var property = await _repository.GetByIdAsync(id);
            if (property == null || !property.IsActive) return NotFound(new { error = "İlan bulunamadı." });

            var campus = Campus.Custom(targetName, targetLat, targetLng) ?? Campus.Find(target);
            var plan = await _transit.PlanAsync(property.Latitude, property.Longitude, campus, when == "morning", ct);
            if (plan == null)
                return StatusCode(StatusCodes.Status503ServiceUnavailable, new
                {
                    error = "Toplu taşıma servisine şu an ulaşılamıyor. Biraz sonra tekrar dene.",
                    local = _transit.LocalStatus
                });

            return Json(new
            {
                campus = campus.Name,
                departAt = plan.DepartAt,
                itineraries = plan.Itineraries,
                local = plan.LocalStatus ?? _transit.LocalStatus
            });
        }

        [HttpGet]
        public IActionResult TransitStatus() => Json(_transit.LocalStatus);

        // ------------------------------------------------------------ Yorumlar
        [HttpGet]
        public async Task<IActionResult> GetReviews(int id)
        {
            var property = await _repository.GetByIdAsync(id);
            if (property == null) return NotFound();

            var propertyReviews = await _reviews.GetForPropertyAsync(id);
            var landlordReviews = await _reviews.GetForLandlordAsync(property.LandlordId);
            var userId = User.GetUserId();
            var isOwner = userId != null && userId == property.LandlordId;
            var canReview = userId != null && !isOwner && property.IsActive && !propertyReviews.Any(r => r.UserId == userId);

            return Json(new
            {
                reviews = propertyReviews.Select(r => ToDto(r, userId)),
                summary = ReviewSummary.From(propertyReviews),
                landlord = new
                {
                    id = property.LandlordId,
                    name = property.LandlordName,
                    summary = ReviewSummary.From(landlordReviews),
                    profileUrl = Url.Action("Profile", "Landlord", new { id = property.LandlordId })
                },
                canReview,
                isOwner,
                signedIn = userId != null
            });
        }

        [Authorize]
        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> AddReview([FromBody] ReviewCreateModel model)
        {
            if (!ModelState.IsValid)
                return BadRequest(new { error = ModelState.Values.SelectMany(v => v.Errors).Select(e => e.ErrorMessage).FirstOrDefault() ?? "Geçersiz değerlendirme." });

            var userId = User.GetUserId()!.Value;
            var property = await _repository.GetByIdAsync(model.PropertyId);
            if (property == null || !property.IsActive) return NotFound(new { error = "İlan bulunamadı." });
            if (property.LandlordId == userId) return BadRequest(new { error = "Kendi ilanını değerlendiremezsin." });
            if (await _reviews.HasReviewedAsync(userId, model.PropertyId))
                return Conflict(new { error = "Bu ev için zaten değerlendirme yaptın." });

            var review = new PropertyReview
            {
                PropertyId = property.PropertyId,
                UserId = userId,
                LandlordId = property.LandlordId,
                Rating = model.Rating,
                HeatingRating = model.HeatingRating,
                LandlordRating = model.LandlordRating,
                CleanlinessRating = model.CleanlinessRating,
                Comment = model.Comment?.Trim() ?? string.Empty,
                LandlordComment = string.IsNullOrWhiteSpace(model.LandlordComment) ? null : model.LandlordComment.Trim()
            };
            try
            {
                (review.ReviewId, review.CreatedAt) = await _reviews.AddAsync(review);
            }
            catch (Microsoft.Data.SqlClient.SqlException ex) when (LocusDb.IsConstraintViolation(ex))
            {
                // "Gönder"e iki kez basıldıysa ikinci istek benzersizlik kısıtına çarpar.
                return Conflict(new { error = "Bu ev için zaten değerlendirme yaptın." });
            }
            review.ReviewerName = User.Identity?.Name;
            return Json(new { saved = true, review = ToDto(review, userId) });
        }

        /// <summary>Kullanıcı kendi yorumunu siler (Ajax).</summary>
        [Authorize]
        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> DeleteReview(int id)
        {
            var deleted = await _reviews.DeleteAsync(id, User.GetUserId()!.Value);
            return deleted
                ? Json(new { deleted = true })
                : NotFound(new { error = "Yorum bulunamadı ya da sana ait değil." });
        }

        private static object ToDto(PropertyReview r, int? currentUserId) => new
        {
            r.ReviewId,
            r.Rating,
            r.HeatingRating,
            r.LandlordRating,
            r.CleanlinessRating,
            r.Comment,
            r.LandlordComment,
            r.CreatedAt,
            weighted = Math.Round(r.WeightedScore, 1),
            isMine = currentUserId != null && r.UserId == currentUserId,
            // Gizlilik: yalnızca ad + soyadın baş harfi gösterilir.
            reviewer = ShortName(r.ReviewerName)
        };

        private static string ShortName(string? fullName)
        {
            var parts = (fullName ?? "Kiracı").Split(' ', StringSplitOptions.RemoveEmptyEntries);
            return parts.Length > 1 ? $"{parts[0]} {parts[^1][0]}." : parts.FirstOrDefault() ?? "Kiracı";
        }

        // ------------------------------------------------------------ Favoriler
        [Authorize]
        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> ToggleFavorite(int id)
        {
            var property = await _repository.GetByIdAsync(id);
            if (property == null || !property.IsActive) return NotFound(new { error = "İlan bulunamadı." });
            var isFavorite = await _users.ToggleFavoriteAsync(User.GetUserId()!.Value, id);
            return Json(new { isFavorite });
        }

        // ------------------------------------------------------------ İlan verme (her kullanıcı)
        [Authorize]
        [HttpGet]
        public async Task<IActionResult> Create()
        {
            var user = await _users.GetByIdAsync(User.GetUserId() ?? 0);
            return View(new PropertyCreateModel { ContactPhone = user?.PhoneNumber ?? string.Empty });
        }

        [Authorize]
        [HttpPost]
        [ValidateAntiForgeryToken]
        [RequestSizeLimit(MaxUploadBytes)]
        [RequestFormLimits(MultipartBodyLengthLimit = MaxUploadBytes)]
        public async Task<IActionResult> Create(PropertyCreateModel model)
        {
            ValidatePhotos(model);
            if (!ModelState.IsValid) return View(model);

            var userId = User.GetUserId()!.Value;
            var property = new Property
            {
                LandlordId = userId,
                // Sistem tarafından atanan alan — ilan sahibinden istenmez.
                EstimatedUtilities = LocusScoring.EstimateUtilities(model.NetSquareMeters)
            };
            model.ApplyTo(property);
            LocusScoring.ApplyVibe(property);   // sessizlik / sosyallik / ulaşım puanı konumdan

            int id; long listingNumber;
            try
            {
                (id, listingNumber) = await _repository.AddAsync(property);
            }
            catch (Microsoft.Data.SqlClient.SqlException ex)
            {
                _logger.LogError(ex, "İlan kaydedilemedi (SQL {Number}).", ex.Number);
                ModelState.AddModelError(string.Empty, DbErrorMessage(ex));
                return View(model);
            }
            await SavePhoneAsync(userId, model.ContactPhone);
            var photoNote = await SavePhotosAsync(id, model);

            TempData["Toast"] = $"İlanın yayında. İlan No: {listingNumber}. Değişiklik için \"İlanı düzenle\" düğmesini kullanabilirsin.{photoNote}";
            return RedirectToAction(nameof(Index), new { focus = id });
        }

        // ------------------------------------------------------------ İlan düzenleme / yayından kaldırma / silme
        [Authorize]
        [HttpGet]
        public async Task<IActionResult> Edit(int id)
        {
            var property = await GetOwnPropertyAsync(id);
            if (property == null) return NotFound();

            var model = PropertyCreateModel.FromProperty(property);
            var user = await _users.GetByIdAsync(property.LandlordId);
            model.ContactPhone = user?.PhoneNumber ?? string.Empty;
            model.ExistingPhotos = await _photos.GetForPropertyAsync(id);
            SetEditViewData(property);
            return View("Create", model);
        }

        [Authorize]
        [HttpPost]
        [ValidateAntiForgeryToken]
        [RequestSizeLimit(MaxUploadBytes)]
        [RequestFormLimits(MultipartBodyLengthLimit = MaxUploadBytes)]
        public async Task<IActionResult> Edit(int id, PropertyCreateModel model)
        {
            var property = await GetOwnPropertyAsync(id);
            if (property == null) return NotFound();

            ValidatePhotos(model);
            if (!ModelState.IsValid)
            {
                model.ExistingPhotos = await _photos.GetForPropertyAsync(id);
                SetEditViewData(property);
                return View("Create", model);
            }

            model.ApplyTo(property);
            property.EstimatedUtilities = LocusScoring.EstimateUtilities(model.NetSquareMeters);
            LocusScoring.ApplyVibe(property);
            try
            {
                await _repository.UpdateAsync(property);
            }
            catch (Microsoft.Data.SqlClient.SqlException ex)
            {
                _logger.LogError(ex, "İlan {Id} güncellenemedi (SQL {Number}).", id, ex.Number);
                ModelState.AddModelError(string.Empty, DbErrorMessage(ex));
                model.ExistingPhotos = await _photos.GetForPropertyAsync(id);
                SetEditViewData(property);
                return View("Create", model);
            }
            await SavePhoneAsync(property.LandlordId, model.ContactPhone);
            var photoNote = await SavePhotosAsync(id, model);

            TempData["Toast"] = $"İlan güncellendi. İlan No: {property.ListingNumber}{photoNote}";
            return RedirectToAction("Profile", "Landlord", new { id = property.LandlordId });
        }

        /// <summary>İlanı yayından kaldırır / tekrar yayına alır (Ajax).</summary>
        [Authorize]
        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> SetActive(int id, bool active)
        {
            var updated = await _repository.SetActiveAsync(id, User.GetUserId()!.Value, active);
            if (!updated) return NotFound(new { error = "İlan bulunamadı ya da sana ait değil." });
            return Json(new { id, isActive = active });
        }

        /// <summary>İlanı kalıcı olarak siler (Ajax). Yorumu olan ilanlar silinemez, yayından kaldırılabilir.</summary>
        [Authorize]
        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Delete(int id)
        {
            var result = await _repository.DeleteAsync(id, User.GetUserId()!.Value);
            if (result == DeleteResult.Deleted) _photos.DeleteFolder(id);
            return result switch
            {
                DeleteResult.Deleted => Json(new { id, deleted = true }),
                DeleteResult.HasReviews => Conflict(new { error = "Bu ilanın kiracı yorumları var; güven puanın korunsun diye silinemez. Bunun yerine yayından kaldırabilirsin." }),
                _ => NotFound(new { error = "İlan bulunamadı ya da sana ait değil." })
            };
        }

        // ------------------------------------------------------------ Yardımcılar
        private void ValidatePhotos(PropertyCreateModel model)
        {
            foreach (var file in model.NewPhotos ?? new List<IFormFile>())
                if (_photos.Validate(file) is { } error)
                    ModelState.AddModelError(nameof(model.NewPhotos), error);
        }

        /// <summary>Fotoğrafları kaydeder; sorun olursa ilanı bozmadan bildirim metni döner.</summary>
        private async Task<string> SavePhotosAsync(int propertyId, PropertyCreateModel model)
        {
            try
            {
                var coverUrl = await _photos.ApplyAsync(propertyId, model.ToPhotoEdit());
                await _repository.SetImageUrlAsync(propertyId, coverUrl);
                return string.Empty;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or Microsoft.Data.SqlClient.SqlException)
            {
                _logger.LogError(ex, "İlan {Id} fotoğrafları kaydedilemedi.", propertyId);
                return " · Fotoğraflar kaydedilemedi, düzenle ekranından tekrar deneyebilirsin.";
            }
        }

        /// <summary>Form üstünde gösterilecek anlaşılır veritabanı hata mesajı (geliştirmede SQL ayrıntısıyla).</summary>
        private string DbErrorMessage(Microsoft.Data.SqlClient.SqlException ex)
        {
            var msg = LocusDb.IsSchemaMismatch(ex)
                ? "Veritabanı şeması güncel değil. Uygulamayı yeniden başlatın (şema otomatik güncellenir) ya da LocusDb.sql'i yeniden çalıştırın."
                : LocusDb.IsTruncation(ex)
                    ? "Girilen metinlerden biri çok uzun (ör. adres veya mahalle). Lütfen kısaltıp tekrar deneyin."
                    : LocusDb.IsConstraintViolation(ex)
                        ? "Girilen değerlerden biri veritabanı kurallarına uymuyor (ör. kat / m² / seçim listeleri). Lütfen kontrol edin."
                        : LocusDb.IsTransient(ex)
                            ? "Veritabanına şu an ulaşılamıyor; birkaç saniye sonra tekrar deneyin."
                            : "İlan kaydedilemedi. Lütfen tekrar deneyin.";
            var env = HttpContext.RequestServices.GetRequiredService<IWebHostEnvironment>();
            return env.IsDevelopment() ? $"{msg} (SQL {ex.Number}: {ex.Message})" : msg;
        }

        private async Task SavePhoneAsync(int userId, string phone)
        {
            if (Phone.Normalize(phone) is { } normalized) await _users.UpdatePhoneAsync(userId, normalized);
        }

        private void SetEditViewData(Property property)
        {
            ViewData["EditId"] = property.PropertyId;
            ViewData["ListingNumber"] = property.ListingNumber;
        }

        /// <summary>İlan yoksa veya giriş yapan kullanıcıya ait değilse null.</summary>
        private async Task<Property?> GetOwnPropertyAsync(int id)
        {
            var property = await _repository.GetByIdAsync(id);
            return property != null && property.LandlordId == User.GetUserId() ? property : null;
        }
    }
}
