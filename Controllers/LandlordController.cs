using Locus.Models;
using Locus.Services;
using Microsoft.AspNetCore.Mvc;

namespace Locus.Controllers
{
    /// <summary>
    /// Birleşik kullanıcı profili (/profil/{id}, eski adres /ev-sahibi/{id} de çalışır).
    /// Herkes ilan verebildiği için profil; ilanları, ev sahibi olarak alınan yorumları ve kendi profilinde favorileri gösterir.
    /// </summary>
    public class LandlordController : Controller
    {
        private readonly UserRepository _users;
        private readonly PropertyRepository _properties;
        private readonly ReviewRepository _reviews;

        public LandlordController(UserRepository users, PropertyRepository properties, ReviewRepository reviews)
        {
            _users = users;
            _properties = properties;
            _reviews = reviews;
        }

        [HttpGet]
        public async Task<IActionResult> Profile(int id)
        {
            var user = await _users.GetByIdAsync(id);
            if (user == null) return NotFound();

            var isOwn = User.GetUserId() == id;
            var listings = await _properties.GetByLandlordAsync(id);
            var reviews = await _reviews.GetForLandlordAsync(id);

            var favorites = new List<Property>();
            if (isOwn)
            {
                var favIds = await _users.GetFavoriteIdsAsync(id);
                favorites = (await _properties.GetByIdsAsync(favIds)).Where(p => p.IsActive).ToList();
            }

            ViewData["Title"] = user.FullName;
            return View(new LandlordProfileViewModel
            {
                Landlord = user,
                ActiveListings = listings.Where(p => p.IsActive).ToList(),
                PastListings = listings.Where(p => !p.IsActive).ToList(),
                Reviews = reviews,
                Summary = ReviewSummary.From(reviews),
                Favorites = favorites,
                IsOwnProfile = isOwn
            });
        }
    }
}
