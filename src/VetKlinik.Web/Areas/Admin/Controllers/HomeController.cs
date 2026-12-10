using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using VetKlinik.Web.Auth;
using VetKlinik.Web.Services;

namespace VetKlinik.Web.Areas.Admin.Controllers;

[Area("Admin"), Authorize(Roles = Roles.Admin)]
public class HomeController(ReportService reports) : Controller
{
    public async Task<IActionResult> Index(DateOnly? from = null, DateOnly? to = null)
    {
        if (from.HasValue && to.HasValue && from.Value > to.Value)
        {
            ViewData["RangeError"] = "Başlangıç tarihi bitiş tarihinden sonra olamaz.";
            from = null;
            to = null;
        }

        var dashboard = await reports.DashboardAsync(from, to);
        return View(dashboard);
    }
}
