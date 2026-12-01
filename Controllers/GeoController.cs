using Locus.Services;
using Microsoft.AspNetCore.Mvc;

namespace Locus.Controllers
{
    /// <summary>Haritada isimle yer arama (Ajax). Tarayıcı Photon'a doğrudan değil, önbellekli bu uç nokta üzerinden gider.</summary>
    public class GeoController : Controller
    {
        private readonly GeoService _geo;

        public GeoController(GeoService geo) => _geo = geo;

        [HttpGet]
        public async Task<IActionResult> Search(string? q, CancellationToken ct)
        {
            if (string.IsNullOrWhiteSpace(q) || q.Trim().Length < 2) return Json(new { places = Array.Empty<GeoPlace>() });
            var places = await _geo.SearchAsync(q, ct);
            if (places == null)
                return StatusCode(StatusCodes.Status503ServiceUnavailable, new { error = "Yer arama servisine şu an ulaşılamıyor." });
            return Json(new { places });
        }
    }
}
