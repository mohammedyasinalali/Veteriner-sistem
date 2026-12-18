using System.Diagnostics;
using Microsoft.AspNetCore.Mvc;
using VetKlinik.Web.Models;
using VetKlinik.Web.Services;

namespace VetKlinik.Web.Controllers;

public class HomeController(
    ServiceCatalogService catalog,
    ClinicService clinics,
    VeterinarianService veterinarians,
    PhotoStorage photos) : Controller
{
    public async Task<IActionResult> Index() =>
        View(new HomeViewModel(
            await clinics.GetAsync(),
            await catalog.ListAsync(includeInactive: false),
            [.. (await veterinarians.ListAsync()).Where(v => v.IsActive)]));

    [HttpGet("/hekim-foto/{id:int}")]
    public async Task<IActionResult> VetPhoto(int id)
    {
        var vet = await veterinarians.FindAsync(id);
        var path = photos.PathOf(vet?.PhotoFileName);
        if (path is null)
            return NotFound();

        Response.Headers.CacheControl = "public, max-age=300";
        return PhysicalFile(path, path.EndsWith(".png", StringComparison.OrdinalIgnoreCase) ? "image/png" : "image/jpeg");
    }

    public IActionResult Privacy()
    {
        return View();
    }

    [ResponseCache(Duration = 0, Location = ResponseCacheLocation.None, NoStore = true)]
    public IActionResult Error()
    {
        return View(new ErrorViewModel { RequestId = Activity.Current?.Id ?? HttpContext.TraceIdentifier });
    }
}
