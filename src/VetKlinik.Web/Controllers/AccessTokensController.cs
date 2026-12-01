using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using VetKlinik.Web.Auth;
using VetKlinik.Web.Models.Account;
using VetKlinik.Web.Services;

namespace VetKlinik.Web.Controllers;

/// <summary>"MCP Anahtarlarım": yapay zekâ asistanını hesaba bağlamak için anahtar üretme ve iptal.</summary>
[Authorize]
public class AccessTokensController(AccessTokenService tokens) : Controller
{
    private string MyId => CurrentUser.From(User).Id;

    public async Task<IActionResult> Index() => View(await PageAsync(new AccessTokenFormModel()));

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> Create([Bind(Prefix = "Form")] AccessTokenFormModel form)
    {
        if (!ModelState.IsValid)
            return View(nameof(Index), await PageAsync(form));

        var result = await tokens.CreateAsync(MyId, form);
        if (!result.Succeeded)
        {
            foreach (var error in result.Errors)
                ModelState.AddModelError("", error);
            return View(nameof(Index), await PageAsync(form));
        }

        // Düz anahtar yalnız bu yanıtta görünür: yönlendirme/TempData kullanılmaz, tarayıcı önbelleğe almaz.
        Response.Headers.CacheControl = "no-store";
        return View("Created", new AccessTokenCreatedModel(result.Value!.Token, result.Value.PlainText, McpUrl));
    }

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> Revoke(int id)
    {
        var result = await tokens.RevokeAsync(MyId, id);
        if (result.IsNotFound)
            return NotFound();
        TempData["Success"] = "Anahtar iptal edildi; bu anahtarla artık bağlanılamaz.";
        return RedirectToAction(nameof(Index));
    }

    private string McpUrl => $"{Request.Scheme}://{Request.Host}/mcp";

    private async Task<AccessTokensPageModel> PageAsync(AccessTokenFormModel form) =>
        new(await tokens.ListAsync(MyId), form, McpUrl);
}
