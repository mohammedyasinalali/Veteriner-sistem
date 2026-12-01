using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Time.Testing;
using VetKlinik.Tests.Infrastructure;
using VetKlinik.Web.Data;
using VetKlinik.Web.Models.Account;
using VetKlinik.Web.Services;

namespace VetKlinik.Tests.Services;

public class AccessTokenServiceTests(SqlServerFixture fixture) : IClassFixture<SqlServerFixture>
{
    private readonly FakeTimeProvider clock = new(new DateTimeOffset(2026, 12, 1, 9, 0, 0, TimeSpan.Zero));

    private AccessTokenService Service(AppDbContext db) => new(db, clock);

    private static AccessTokenFormModel Form(string name = "Claude Desktop", int days = 30) => new() { Name = name, ValidityDays = days };

    [Fact]
    public async Task Created_token_is_shown_once_and_only_its_hash_is_stored()
    {
        var seed = await fixture.ResetAsync();
        await using var db = fixture.NewContext();

        var result = await Service(db).CreateAsync(seed.OwnerA.Id, Form());

        Assert.True(result.Succeeded, string.Join(" ", result.Errors));
        var plain = result.Value!.PlainText;
        Assert.StartsWith("vk_", plain);
        Assert.True(plain.Length >= 40);
        await using var fresh = fixture.NewContext();
        var saved = await fresh.AccessTokens.SingleAsync();
        Assert.Equal(AccessTokenService.Hash(plain), saved.TokenHash);
        Assert.Equal(64, saved.TokenHash.Length);
        Assert.DoesNotContain(plain, saved.TokenHash);
        Assert.Equal(new DateTime(2026, 12, 31, 9, 0, 0), saved.ExpiresAt);
    }

    [Fact]
    public async Task Valid_token_returns_owner_and_marks_usage()
    {
        var seed = await fixture.ResetAsync();
        await using var db = fixture.NewContext();
        var plain = (await Service(db).CreateAsync(seed.OwnerA.Id, Form())).Value!.PlainText;
        clock.Advance(TimeSpan.FromHours(1));

        await using var db2 = fixture.NewContext();
        var user = await Service(db2).ValidateAsync(plain);

        Assert.Equal(seed.OwnerA.Id, user?.Id);
        await using var fresh = fixture.NewContext();
        Assert.Equal(new DateTime(2026, 12, 1, 10, 0, 0), (await fresh.AccessTokens.SingleAsync()).LastUsedAt);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("vk_yanlis")]
    public async Task Unknown_token_is_rejected(string? plain)
    {
        var seed = await fixture.ResetAsync();
        await using var db = fixture.NewContext();
        await Service(db).CreateAsync(seed.OwnerA.Id, Form());

        Assert.Null(await Service(db).ValidateAsync(plain));
    }

    [Fact]
    public async Task Expired_token_is_rejected()
    {
        var seed = await fixture.ResetAsync();
        await using var db = fixture.NewContext();
        var plain = (await Service(db).CreateAsync(seed.OwnerA.Id, Form(days: 30))).Value!.PlainText;

        clock.Advance(TimeSpan.FromDays(30));

        Assert.Null(await Service(db).ValidateAsync(plain));
    }

    [Fact]
    public async Task Revoked_token_is_rejected_and_only_owner_can_revoke()
    {
        var seed = await fixture.ResetAsync();
        await using var db = fixture.NewContext();
        var service = Service(db);
        var issued = (await service.CreateAsync(seed.OwnerA.Id, Form())).Value!;

        var byOther = await service.RevokeAsync(seed.OwnerB.Id, issued.Token.Id);
        Assert.True(byOther.IsNotFound);
        Assert.NotNull(await service.ValidateAsync(issued.PlainText));

        Assert.True((await service.RevokeAsync(seed.OwnerA.Id, issued.Token.Id)).Succeeded);
        Assert.Null(await service.ValidateAsync(issued.PlainText));
    }

    [Fact]
    public async Task Locked_out_user_token_is_rejected()
    {
        var seed = await fixture.ResetAsync();
        await using var db = fixture.NewContext();
        var plain = (await Service(db).CreateAsync(seed.OwnerA.Id, Form())).Value!.PlainText;
        await db.Users.Where(u => u.Id == seed.OwnerA.Id)
            .ExecuteUpdateAsync(s => s.SetProperty(u => u.LockoutEnd, DateTimeOffset.UtcNow.AddYears(1)));

        await using var fresh = fixture.NewContext();
        Assert.Null(await Service(fresh).ValidateAsync(plain));
    }

    [Fact]
    public async Task List_shows_only_own_tokens()
    {
        var seed = await fixture.ResetAsync();
        await using var db = fixture.NewContext();
        var service = Service(db);
        await service.CreateAsync(seed.OwnerA.Id, Form("A"));
        await service.CreateAsync(seed.OwnerB.Id, Form("B"));

        var list = await service.ListAsync(seed.OwnerA.Id);

        Assert.Equal("A", Assert.Single(list).Name);
    }

    [Theory]
    [InlineData("", 30, "Ad")]
    [InlineData("Geçerli", 7, "Geçerlilik")]
    public async Task Invalid_form_is_rejected(string name, int days, string message)
    {
        var seed = await fixture.ResetAsync();
        await using var db = fixture.NewContext();

        var result = await Service(db).CreateAsync(seed.OwnerA.Id, Form(name, days));

        Assert.False(result.Succeeded);
        Assert.Contains(message, string.Join(" ", result.Errors));
    }

    [Fact]
    public async Task At_most_ten_active_tokens()
    {
        var seed = await fixture.ResetAsync();
        await using var db = fixture.NewContext();
        var service = Service(db);
        for (var i = 0; i < AccessTokenService.MaxActive; i++)
            Assert.True((await service.CreateAsync(seed.OwnerA.Id, Form($"t{i}"))).Succeeded);

        var eleventh = await service.CreateAsync(seed.OwnerA.Id, Form("fazla"));

        Assert.False(eleventh.Succeeded);
        Assert.Contains("en fazla", string.Join(" ", eleventh.Errors));
    }

    [Fact]
    public async Task Security_stamp_change_invalidates_tokens()
    {
        var seed = await fixture.ResetAsync();
        await using var db = fixture.NewContext();
        var plain = (await Service(db).CreateAsync(seed.OwnerA.Id, Form())).Value!.PlainText;
        await db.Users.Where(u => u.Id == seed.OwnerA.Id)
            .ExecuteUpdateAsync(s => s.SetProperty(u => u.SecurityStamp, "yeni"));

        await using var fresh = fixture.NewContext();
        Assert.Null(await Service(fresh).ValidateAsync(plain));
    }
}

