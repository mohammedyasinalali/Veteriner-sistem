using System.Net;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using VetKlinik.Tests.Infrastructure;
using VetKlinik.Web.Services;

namespace VetKlinik.Tests.Web;

public partial class AccessTokenPagesTests(WebFixture web) : IClassFixture<WebFixture>
{
    [GeneratedRegex("vk_[A-Za-z0-9_-]{40,}")]
    private static partial Regex TokenRegex();

    private static Task<HttpResponseMessage> CreateAsync(HttpClient client, string name, string days = "90") =>
        WebFixture.PostFormAsync(client, "/AccessTokens/Create", new() { ["Form.Name"] = name, ["Form.ValidityDays"] = days },
            formPageUrl: "/AccessTokens");

    [Fact]
    public async Task Token_is_shown_once_and_not_cached()
    {
        await web.Database.ResetAsync();
        var client = await web.LoginClientAsync("ownera@test.local", TestData.Password);

        var response = await CreateAsync(client, "Claude Desktop");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Contains("no-store", response.Headers.CacheControl?.ToString());
        var page = await response.Content.ReadAsStringAsync();
        var plain = TokenRegex().Match(page).Value;
        Assert.NotEmpty(plain);
        await using (var db = web.Database.NewContext())
            Assert.Equal(AccessTokenService.Hash(plain), (await db.AccessTokens.SingleAsync()).TokenHash);

        var list = await client.GetStringAsync("/AccessTokens");
        Assert.Contains("Claude Desktop", list);
        Assert.DoesNotContain(plain, list);
    }

    [Fact]
    public async Task Invalid_form_shows_error()
    {
        await web.Database.ResetAsync();
        var client = await web.LoginClientAsync("ownera@test.local", TestData.Password);

        var response = await CreateAsync(client, "", "7");

        var page = await response.Content.ReadAsStringAsync();
        Assert.Contains("Ad zorunludur", page);
        Assert.DoesNotMatch(TokenRegex(), page);
        await using var db = web.Database.NewContext();
        Assert.False(await db.AccessTokens.AnyAsync());
    }

    [Fact]
    public async Task Owner_revokes_but_other_member_gets_404()
    {
        await web.Database.ResetAsync();
        var owner = await web.LoginClientAsync("ownera@test.local", TestData.Password);
        var other = await web.LoginClientAsync("ownerb@test.local", TestData.Password);
        await CreateAsync(owner, "Telefon");
        int id;
        await using (var db = web.Database.NewContext())
            id = (await db.AccessTokens.SingleAsync()).Id;

        var byOther = await WebFixture.PostFormAsync(other, $"/AccessTokens/Revoke/{id}", new(), formPageUrl: "/AccessTokens");
        Assert.Equal(HttpStatusCode.NotFound, byOther.StatusCode);
        Assert.DoesNotContain("Telefon", await other.GetStringAsync("/AccessTokens"));

        var byOwner = await WebFixture.PostFormAsync(owner, $"/AccessTokens/Revoke/{id}", new(), formPageUrl: "/AccessTokens");
        Assert.Equal(HttpStatusCode.Redirect, byOwner.StatusCode);
        await using var fresh = web.Database.NewContext();
        Assert.NotNull((await fresh.AccessTokens.SingleAsync()).RevokedAt);
    }

    [Fact]
    public async Task Anonymous_is_sent_to_login()
    {
        var response = await web.NewClient().GetAsync("/AccessTokens");

        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        Assert.Contains("/Account/Login", response.Headers.Location!.ToString());
    }
}
