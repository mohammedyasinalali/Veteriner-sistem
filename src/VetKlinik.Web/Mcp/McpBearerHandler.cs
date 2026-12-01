using System.Text.Encodings.Web;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Options;
using VetKlinik.Web.Domain;
using VetKlinik.Web.Services;

namespace VetKlinik.Web.Mcp;

/// <summary>
/// /mcp için kimlik doğrulama: "Authorization: Bearer vk_..." başlığındaki anahtarın sahibi olarak giriş.
/// Kimlik, MVC ile aynı rol/claim'lerle oluşturulur; böylece araçlar aynı yetki kurallarından geçer.
/// </summary>
public class McpBearerHandler(
    IOptionsMonitor<AuthenticationSchemeOptions> options,
    ILoggerFactory logger,
    UrlEncoder encoder,
    AccessTokenService tokens,
    IUserClaimsPrincipalFactory<ApplicationUser> principals)
    : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
{
    public const string SchemeName = "McpBearer";
    public const string Policy = "Mcp";

    protected override async Task<AuthenticateResult> HandleAuthenticateAsync()
    {
        var header = Request.Headers.Authorization.ToString();
        if (!header.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase))
            return AuthenticateResult.NoResult();

        var user = await tokens.ValidateAsync(header["Bearer ".Length..].Trim());
        if (user is null)
            return AuthenticateResult.Fail("Geçersiz, süresi dolmuş veya iptal edilmiş anahtar.");

        var principal = await principals.CreateAsync(user);
        return AuthenticateResult.Success(new AuthenticationTicket(principal, SchemeName));
    }

    protected override async Task HandleChallengeAsync(AuthenticationProperties properties)
    {
        Response.StatusCode = StatusCodes.Status401Unauthorized;
        // RFC 6750: anahtar gönderilmiş ama geçersizse error="invalid_token"; istemci OAuth keşfine girişmez.
        var presented = Request.Headers.Authorization.ToString().StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase);
        Response.Headers.WWWAuthenticate = presented
            ? "Bearer realm=\"VetKlinik MCP\", error=\"invalid_token\""
            : "Bearer realm=\"VetKlinik MCP\"";
        await Response.WriteAsJsonAsync(new
        {
            title = "Geçerli bir MCP anahtarı gerekiyor.",
            status = 401,
            errors = new[] { "Sitede \"MCP Anahtarlarım\" sayfasından anahtar oluşturup Authorization: Bearer başlığıyla gönderin." },
        }, options: null, contentType: "application/problem+json");
    }
}
