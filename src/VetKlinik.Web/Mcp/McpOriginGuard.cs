namespace VetKlinik.Web.Mcp;

/// <summary>
/// MCP Streamable HTTP spesifikasyonu sunucunun Origin başlığını doğrulamasını ister. Origin yalnız
/// tarayıcılardan gelir; masaüstü istemciler göndermez. Başka bir siteden gelen istek 403 alır.
/// </summary>
public static class McpOriginGuard
{
    public static async Task InvokeAsync(HttpContext context, RequestDelegate next)
    {
        var origin = context.Request.Headers.Origin.ToString();
        if (origin.Length > 0
            && !(Uri.TryCreate(origin, UriKind.Absolute, out var uri)
                 && string.Equals(uri.Authority, context.Request.Host.Value, StringComparison.OrdinalIgnoreCase)))
        {
            context.Response.StatusCode = StatusCodes.Status403Forbidden;
            await context.Response.WriteAsJsonAsync(new
            {
                title = "Bu kökenden MCP isteği kabul edilmiyor.",
                status = 403,
                errors = new[] { "Origin başlığı bu sitenin adresiyle eşleşmiyor." },
            }, options: null, contentType: "application/problem+json");
            return;
        }
        await next(context);
    }
}
