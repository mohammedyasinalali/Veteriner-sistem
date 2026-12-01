using System.Security.Cryptography;
using System.Text;
using Microsoft.EntityFrameworkCore;
using VetKlinik.Web.Data;
using VetKlinik.Web.Domain;
using VetKlinik.Web.Models.Account;

namespace VetKlinik.Web.Services;

/// <summary>Yeni üretilen anahtar: düz metin yalnızca bu nesnede, bir kez gösterilmek için bulunur.</summary>
public record IssuedToken(AccessToken Token, string PlainText);

/// <summary>
/// MCP erişim anahtarları. Düz anahtar hiçbir yerde saklanmaz; veritabanında yalnız SHA-256 özeti tutulur.
/// Zamanlar UTC'dir.
/// </summary>
public class AccessTokenService(AppDbContext db, TimeProvider time)
{
    public const string Prefix = "vk_";
    public const int MaxActive = 10;
    public static readonly int[] ValidityOptions = [30, 90, 365];

    private DateTime UtcNow => time.GetUtcNow().UtcDateTime;

    public static string Hash(string plainText) =>
        Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(plainText)));

    public static bool IsActive(AccessToken token, DateTime utcNow) => token.RevokedAt is null && token.ExpiresAt > utcNow;

    public Task<List<AccessToken>> ListAsync(string userId) =>
        db.AccessTokens.Where(t => t.UserId == userId).OrderByDescending(t => t.CreatedAt).ToListAsync();

    public async Task<ServiceResult<IssuedToken>> CreateAsync(string userId, AccessTokenFormModel form)
    {
        var name = form.Name?.Trim() ?? "";
        if (name.Length is 0 or > 100)
            return ServiceResult<IssuedToken>.Fail("Ad zorunludur ve en fazla 100 karakter olabilir.");
        if (!ValidityOptions.Contains(form.ValidityDays))
            return ServiceResult<IssuedToken>.Fail($"Geçerlilik {string.Join(", ", ValidityOptions)} günden biri olmalıdır.");

        var now = UtcNow;
        var active = await db.AccessTokens.CountAsync(t => t.UserId == userId && t.RevokedAt == null && t.ExpiresAt > now);
        if (active >= MaxActive)
            return ServiceResult<IssuedToken>.Fail($"Aynı anda en fazla {MaxActive} etkin anahtarınız olabilir. Kullanmadığınız bir anahtarı iptal edin.");

        var stamp = await db.Users.Where(u => u.Id == userId).Select(u => u.SecurityStamp).SingleOrDefaultAsync();
        var plain = Prefix + Base64UrlEncode(RandomNumberGenerator.GetBytes(32));
        var token = new AccessToken
        {
            UserId = userId,
            Name = name,
            TokenHash = Hash(plain),
            CreatedAt = now,
            ExpiresAt = now.AddDays(form.ValidityDays),
            SecurityStamp = stamp,
        };
        db.AccessTokens.Add(token);
        await db.SaveChangesAsync();
        return ServiceResult<IssuedToken>.Ok(new IssuedToken(token, plain));
    }

    public async Task<ServiceResult> RevokeAsync(string userId, int id)
    {
        var token = await db.AccessTokens.SingleOrDefaultAsync(t => t.Id == id && t.UserId == userId);
        if (token is null)
            return ServiceResult.NotFound("Anahtar bulunamadı.");
        token.RevokedAt ??= UtcNow;
        await db.SaveChangesAsync();
        return ServiceResult.Ok();
    }

    /// <summary>
    /// Anahtarın sahibini döner; bulunamayan, süresi dolan, iptal edilen, kilitli hesabın veya parolası
    /// anahtardan sonra değişmiş hesabın anahtarı için null.
    /// Hangi nedenle reddedildiği bilerek ayırt edilmez.
    /// </summary>
    public async Task<ApplicationUser?> ValidateAsync(string? plainText)
    {
        if (string.IsNullOrEmpty(plainText) || !plainText.StartsWith(Prefix, StringComparison.Ordinal) || plainText.Length > 200)
            return null;

        var hash = Hash(plainText);
        var token = await db.AccessTokens.Include(t => t.User).SingleOrDefaultAsync(t => t.TokenHash == hash);
        var now = UtcNow;
        if (token is null || !IsActive(token, now))
            return null;
        if (token.User.LockoutEnd is { } lockedUntil && lockedUntil.UtcDateTime > now)
            return null;
        if (token.SecurityStamp is null || token.SecurityStamp != token.User.SecurityStamp)
            return null;

        // Her istekte yazmamak için en fazla dakikada bir.
        if (token.LastUsedAt is null || now - token.LastUsedAt >= TimeSpan.FromMinutes(1))
        {
            token.LastUsedAt = now;
            await db.SaveChangesAsync();
        }
        return token.User;
    }

    private static string Base64UrlEncode(byte[] bytes) =>
        Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');
}
