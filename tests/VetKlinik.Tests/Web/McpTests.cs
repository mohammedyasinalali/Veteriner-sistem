using System.Net;
using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;
using VetKlinik.Tests.Infrastructure;
using VetKlinik.Web.Domain;
using VetKlinik.Web.Models.Account;
using VetKlinik.Web.Services;

namespace VetKlinik.Tests.Web;

/// <summary>MCP sunucusu gerçek bir MCP istemcisiyle: kimlik doğrulama, araç listesi ve her araç.</summary>
public class McpTests(WebFixture web) : IClassFixture<WebFixture>
{
    private static DateOnly NextWeekday()
    {
        var day = TestClock.Today.AddDays(2);
        while (day.DayOfWeek is DayOfWeek.Saturday or DayOfWeek.Sunday)
            day = day.AddDays(1);
        return day;
    }

    private async Task<string> TokenAsync(ApplicationUser user)
    {
        await using var db = web.Database.NewContext();
        var issued = await new AccessTokenService(db, TimeProvider.System)
            .CreateAsync(user.Id, new AccessTokenFormModel { Name = "test", ValidityDays = 30 });
        return issued.Value!.PlainText;
    }

    private async Task<McpClient> ConnectAsync(string token)
    {
        var http = web.Factory.CreateClient();
        var transport = new HttpClientTransport(new HttpClientTransportOptions
        {
            Endpoint = new Uri(http.BaseAddress!, "/mcp"),
            TransportMode = HttpTransportMode.StreamableHttp,
            AdditionalHeaders = new Dictionary<string, string> { ["Authorization"] = $"Bearer {token}" },
        }, http, ownsHttpClient: true);
        return await McpClient.CreateAsync(transport);
    }

    private static string Text(CallToolResult result) =>
        string.Join("\n", result.Content.OfType<TextContentBlock>().Select(c => c.Text));

    private static JsonElement Json(CallToolResult result)
    {
        Assert.True(result.IsError is not true, Text(result));
        return JsonDocument.Parse(Text(result)).RootElement;
    }

    private static Task<CallToolResult> CallAsync(McpClient client, string tool, Dictionary<string, object?>? args = null) =>
        client.CallToolAsync(tool, args ?? []).AsTask();

    private static HttpRequestMessage Initialize(string? bearer)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, "/mcp")
        {
            Content = new StringContent(
                """{"jsonrpc":"2.0","id":1,"method":"initialize","params":{"protocolVersion":"2025-06-18","capabilities":{},"clientInfo":{"name":"t","version":"1"}}}""",
                Encoding.UTF8, "application/json"),
        };
        request.Headers.Accept.ParseAdd("application/json");
        request.Headers.Accept.ParseAdd("text/event-stream");
        if (bearer is not null)
            request.Headers.Authorization = new("Bearer", bearer);
        return request;
    }

    [Fact]
    public async Task Missing_wrong_or_revoked_token_gets_401()
    {
        var seed = await web.Database.ResetAsync();
        var token = await TokenAsync(seed.OwnerA);
        var client = web.NewClient();

        var none = await client.SendAsync(Initialize(null));
        var wrong = await client.SendAsync(Initialize("vk_yanlis"));
        var ok = await client.SendAsync(Initialize(token));
        await using (var db = web.Database.NewContext())
            await db.AccessTokens.ExecuteUpdateAsync(s => s.SetProperty(t => t.RevokedAt, DateTime.UtcNow));
        var revoked = await client.SendAsync(Initialize(token));

        Assert.Equal(HttpStatusCode.Unauthorized, none.StatusCode);
        Assert.Contains("Bearer", none.Headers.WwwAuthenticate.ToString());
        Assert.Equal(HttpStatusCode.Unauthorized, wrong.StatusCode);
        Assert.Equal(HttpStatusCode.OK, ok.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, revoked.StatusCode);
    }

    [Fact]
    public async Task Site_cookie_is_not_accepted()
    {
        await web.Database.ResetAsync();
        var browser = await web.LoginClientAsync("ownera@test.local", TestData.Password);

        var response = await browser.SendAsync(Initialize(null));

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task Lists_four_tools_and_only_booking_writes()
    {
        var seed = await web.Database.ResetAsync();
        await using var client = await ConnectAsync(await TokenAsync(seed.OwnerA));

        var tools = (await client.ListToolsAsync()).ToDictionary(t => t.Name);

        Assert.Equal(["asi_takvimi", "hizmetleri_listele", "randevu_olustur", "uygun_saatler"], tools.Keys.Order());
        Assert.False(tools["randevu_olustur"].ProtocolTool.Annotations?.ReadOnlyHint ?? false);
        Assert.True(tools["uygun_saatler"].ProtocolTool.Annotations?.ReadOnlyHint);
        Assert.True(tools["asi_takvimi"].ProtocolTool.Annotations?.ReadOnlyHint);
        Assert.True(tools["hizmetleri_listele"].ProtocolTool.Annotations?.ReadOnlyHint);
    }

    [Fact]
    public async Task Hizmetleri_listele_returns_active_services()
    {
        var seed = await web.Database.ResetAsync();
        await using var client = await ConnectAsync(await TokenAsync(seed.OwnerA));

        var services = Json(await CallAsync(client, "hizmetleri_listele"));

        Assert.Contains(services.EnumerateArray(), s => s.GetProperty("name").GetString() == "Kısırlaştırma"
                                                        && s.GetProperty("durationMinutes").GetInt32() == 90);
    }

    [Fact]
    public async Task Uygun_saatler_returns_slots_and_explains_bad_dates()
    {
        var seed = await web.Database.ResetAsync();
        await using var client = await ConnectAsync(await TokenAsync(seed.OwnerA));
        var day = NextWeekday();

        var ok = Json(await CallAsync(client, "uygun_saatler", new()
        {
            ["hizmetId"] = seed.Neutering.Id, ["tarih"] = day.ToString("yyyy-MM-dd"),
        }));
        var past = await CallAsync(client, "uygun_saatler", new()
        {
            ["hizmetId"] = seed.Examination.Id, ["tarih"] = TestClock.Today.AddDays(-1).ToString("yyyy-MM-dd"),
        });
        var turkish = await CallAsync(client, "uygun_saatler", new()
        {
            ["hizmetId"] = seed.Examination.Id, ["tarih"] = day.ToString("dd.MM.yyyy"),
        });

        var vet = Assert.Single(ok.GetProperty("veterinarians").EnumerateArray());
        Assert.Equal(day.ToDateTime(new TimeOnly(9, 0)), vet.GetProperty("slots")[0].GetDateTime());
        Assert.True(past.IsError);
        Assert.Contains("geçmiş", Text(past));
        Assert.True(turkish.IsError);
        Assert.Contains("yyyy-MM-dd", Text(turkish));
    }

    [Fact]
    public async Task Asi_takvimi_finds_own_pet_by_name_ignoring_case()
    {
        var seed = await web.Database.ResetAsync();
        await using (var db = web.Database.NewContext())
        {
            db.VaccineRecords.Add(new VaccineRecord
            {
                PetId = seed.PetA.Id, VaccineName = "Kuduz",
                AdministeredOn = TestClock.Today.AddDays(-30),
                NextDueOn = TestClock.Today.AddDays(-2),
            });
            await db.SaveChangesAsync();
        }
        await using var owner = await ConnectAsync(await TokenAsync(seed.OwnerA));

        var schedule = Json(await CallAsync(owner, "asi_takvimi", new() { ["hayvanAdi"] = "PAMUK" }));

        Assert.Equal("Pamuk", schedule.GetProperty("petName").GetString());
        var due = schedule.GetProperty("upcoming")[0];
        Assert.True(due.GetProperty("isOverdue").GetBoolean());
        Assert.Equal(-2, due.GetProperty("daysLeft").GetInt32());
    }

    [Fact]
    public async Task Other_members_pet_is_not_found_and_own_pets_are_suggested()
    {
        var seed = await web.Database.ResetAsync();
        await using var other = await ConnectAsync(await TokenAsync(seed.OwnerB));

        var result = await CallAsync(other, "asi_takvimi", new() { ["hayvanAdi"] = "Pamuk" });

        Assert.True(result.IsError);
        Assert.Contains("bulunamadı", Text(result));
        Assert.Contains("Karabaş", Text(result));
    }

    [Fact]
    public async Task Randevu_olustur_books_pending_and_reports_conflicts()
    {
        var seed = await web.Database.ResetAsync();
        await using var client = await ConnectAsync(await TokenAsync(seed.OwnerA));
        var startsAt = NextWeekday().ToDateTime(new TimeOnly(10, 0));
        Dictionary<string, object?> Args(DateTime at, string pet = "Pamuk") => new()
        {
            ["hayvanAdi"] = pet, ["hizmetId"] = seed.Examination.Id, ["hekimId"] = seed.VetA.Id,
            ["baslangic"] = at.ToString("yyyy-MM-ddTHH:mm"),
        };

        var created = Json(await CallAsync(client, "randevu_olustur", Args(startsAt)));
        var conflict = await CallAsync(client, "randevu_olustur", Args(startsAt.AddMinutes(15)));
        var foreign = await CallAsync(client, "randevu_olustur", Args(startsAt.AddHours(2), "Karabaş"));

        Assert.Equal("Pending", created.GetProperty("status").GetString());
        Assert.True(conflict.IsError);
        Assert.Contains("Hekimin bu saati dolu", Text(conflict));
        Assert.True(foreign.IsError);
        Assert.Contains("bulunamadı", Text(foreign));
        await using var db = web.Database.NewContext();
        var saved = await db.Appointments.SingleAsync();
        Assert.Equal(startsAt, saved.StartsAt);
        Assert.Equal(AppointmentStatus.Pending, saved.Status);
    }

    [Fact]
    public async Task Expired_locked_out_or_password_changed_token_gets_401()
    {
        var seed = await web.Database.ResetAsync();
        var client = web.NewClient();
        var expired = await TokenAsync(seed.OwnerA);
        await using (var db = web.Database.NewContext())
            await db.AccessTokens.ExecuteUpdateAsync(s => s.SetProperty(t => t.ExpiresAt, DateTime.UtcNow.AddMinutes(-1)));
        var lockedOut = await TokenAsync(seed.OwnerB);
        await using (var db = web.Database.NewContext())
            await db.Users.Where(u => u.Id == seed.OwnerB.Id)
                .ExecuteUpdateAsync(s => s.SetProperty(u => u.LockoutEnd, DateTimeOffset.UtcNow.AddDays(1)));
        var stampChanged = await TokenAsync(seed.Admin);
        Assert.Equal(HttpStatusCode.OK, (await client.SendAsync(Initialize(stampChanged))).StatusCode);
        await using (var db = web.Database.NewContext()) // parola değişince Identity SecurityStamp'i yeniler
            await db.Users.Where(u => u.Id == seed.Admin.Id)
                .ExecuteUpdateAsync(s => s.SetProperty(u => u.SecurityStamp, Guid.NewGuid().ToString()));

        foreach (var token in new[] { expired, lockedOut, stampChanged })
        {
            var response = await client.SendAsync(Initialize(token));
            Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
            Assert.Contains("invalid_token", response.Headers.WwwAuthenticate.ToString());
        }
    }

    [Fact]
    public async Task Cookie_with_bad_bearer_gets_401_and_bearer_does_not_open_rest_api()
    {
        var seed = await web.Database.ResetAsync();
        var browser = await web.LoginClientAsync("ownera@test.local", TestData.Password);
        var token = await TokenAsync(seed.OwnerA);

        var mcp = await browser.SendAsync(Initialize("vk_yanlis"));
        var api = new HttpRequestMessage(HttpMethod.Get, "/api/appointments");
        api.Headers.Authorization = new("Bearer", token);
        var rest = await web.NewClient().SendAsync(api);

        Assert.Equal(HttpStatusCode.Unauthorized, mcp.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, rest.StatusCode);
    }

    [Fact]
    public async Task Foreign_origin_is_rejected()
    {
        var seed = await web.Database.ResetAsync();
        var token = await TokenAsync(seed.OwnerA);
        var client = web.NewClient();

        var foreign = Initialize(token);
        foreign.Headers.Add("Origin", "https://evil.example");
        var same = Initialize(token);
        same.Headers.Add("Origin", "http://localhost");

        Assert.Equal(HttpStatusCode.Forbidden, (await client.SendAsync(foreign)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await client.SendAsync(same)).StatusCode);
    }

    [Fact]
    public async Task Tool_errors_are_plain_turkish()
    {
        var seed = await web.Database.ResetAsync();
        await using var client = await ConnectAsync(await TokenAsync(seed.OwnerA));

        var result = await CallAsync(client, "asi_takvimi", new() { ["hayvanAdi"] = "Yok" });

        Assert.True(result.IsError);
        Assert.StartsWith("'Yok' adında", Text(result));
    }

    [Theory]
    [InlineData("T07:00:00.000Z")]   // JavaScript toISOString()
    [InlineData("T10:00+03:00")]
    [InlineData("T10:00:00")]
    public async Task Start_time_formats_are_converted_to_clinic_time(string suffix)
    {
        var seed = await web.Database.ResetAsync();
        await using var client = await ConnectAsync(await TokenAsync(seed.OwnerA));
        var day = NextWeekday();

        var created = Json(await CallAsync(client, "randevu_olustur", new()
        {
            ["hayvanAdi"] = "Pamuk", ["hizmetId"] = seed.Examination.Id, ["hekimId"] = seed.VetA.Id,
            ["baslangic"] = day.ToString("yyyy-MM-dd") + suffix,
        }));

        Assert.Equal(day.ToDateTime(new TimeOnly(10, 0)), created.GetProperty("startsAt").GetDateTime());
    }

    [Fact]
    public async Task Only_members_can_book_but_vet_reads_patient_vaccines()
    {
        var seed = await web.Database.ResetAsync();
        await using (var db = web.Database.NewContext())
        {
            db.Appointments.Add(seed.NewAppointment(NextWeekday().ToDateTime(new TimeOnly(9, 0)))); // Pamuk ↔ Hekim A
            await db.SaveChangesAsync();
        }
        await using var admin = await ConnectAsync(await TokenAsync(seed.Admin));
        await using var vet = await ConnectAsync(await TokenAsync(seed.VetA.User));
        Dictionary<string, object?> args = new()
        {
            ["hayvanAdi"] = "Karabaş", ["hizmetId"] = seed.Examination.Id, ["hekimId"] = seed.VetB.Id,
            ["baslangic"] = NextWeekday().ToString("yyyy-MM-dd") + "T11:00",
        };

        var byAdmin = await CallAsync(admin, "randevu_olustur", args);
        var patient = Json(await CallAsync(vet, "asi_takvimi", new() { ["hayvanAdi"] = "pamuk" }));
        var stranger = await CallAsync(vet, "asi_takvimi", new() { ["hayvanAdi"] = "Karabaş" });

        Assert.True(byAdmin.IsError);
        Assert.Contains("üye", Text(byAdmin));
        Assert.Equal("Pamuk", patient.GetProperty("petName").GetString());
        Assert.True(stranger.IsError);
        Assert.DoesNotContain("Pamuk", Text(stranger)); // hekim/Admin için hayvan listesi önerilmez
        await using var fresh = web.Database.NewContext();
        Assert.Equal(1, await fresh.Appointments.CountAsync());
    }
}

