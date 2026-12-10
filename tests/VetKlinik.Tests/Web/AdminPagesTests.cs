using System.Net;
using VetKlinik.Tests.Infrastructure;

namespace VetKlinik.Tests.Web;

public class AdminPagesTests(WebFixture web) : IClassFixture<WebFixture>
{
    [Fact]
    public async Task Anonymous_services_page_redirects_to_login()
    {
        var response = await web.NewClient().GetAsync("/Admin/Services");

        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        Assert.Contains("/Account/Login", response.Headers.Location!.ToString());
    }

    [Fact]
    public async Task Admin_sees_seeded_services()
    {
        var client = await web.AdminClientAsync();

        var html = await client.GetStringAsync("/Admin/Services");

        Assert.Contains("Kısırlaştırma", html);
    }

    [Fact]
    public async Task Admin_creates_service_with_turkish_decimal()
    {
        var client = await web.AdminClientAsync();

        var response = await WebFixture.PostFormAsync(client, "/Admin/Services/Create", new()
        {
            ["Name"] = "Mikroçip Takma",
            ["DurationMinutes"] = "15",
            ["Price"] = "499,99",
            ["IsActive"] = "true",
        });

        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        var html = await client.GetStringAsync("/Admin/Services");
        Assert.Contains("Mikroçip Takma", html);
        Assert.Contains("499,99", html);
    }

    [Fact]
    public async Task Edit_unknown_service_returns_404()
    {
        var client = await web.AdminClientAsync();

        var response = await client.GetAsync("/Admin/Services/Edit/999999");

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task Home_page_shows_active_services_and_hours()
    {
        var html = await web.NewClient().GetStringAsync("/");

        Assert.Contains("Muayene", html);
        Assert.Contains("Pazartesi", html);
    }

    [Fact]
    public async Task Invalid_number_message_is_turkish()
    {
        var client = await web.AdminClientAsync();

        var response = await WebFixture.PostFormAsync(client, "/Admin/Services/Create", new()
        {
            ["Name"] = "Deneme",
            ["DurationMinutes"] = "15",
            ["Price"] = "abc",
        });
        var html = await response.Content.ReadAsStringAsync();

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Contains("geçerli bir sayı", html);
        Assert.DoesNotContain("must be a number", html);
    }

    [Fact]
    public async Task Dot_decimal_price_is_rejected_not_multiplied()
    {
        var client = await web.AdminClientAsync();

        var response = await WebFixture.PostFormAsync(client, "/Admin/Services/Create", new()
        {
            ["Name"] = "Noktalı Fiyat",
            ["DurationMinutes"] = "15",
            ["Price"] = "499.99",
        });

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Contains("virgül", await response.Content.ReadAsStringAsync());
        Assert.DoesNotContain("Noktalı Fiyat", await client.GetStringAsync("/Admin/Services"));
    }

    [Fact]
    public async Task Admin_dashboard_shows_summary_and_service_report()
    {
        var client = await web.AdminClientAsync();

        var html = await client.GetStringAsync("/Admin");

        Assert.Contains("Yönetim Paneli", html);
        Assert.Contains("Hizmet Bazlı Randevu ve Gelir Raporu", html);
        Assert.Contains("Bugünkü Randevular", html);
        Assert.Contains("Onay Bekleyen Talepler", html);
    }

    [Fact]
    public async Task Admin_dashboard_warns_when_from_is_after_to()
    {
        var client = await web.AdminClientAsync();

        var html = await client.GetStringAsync("/Admin?from=2026-12-20&to=2026-12-01");

        Assert.Contains("Başlangıç tarihi bitiş tarihinden sonra olamaz.", html);
    }
}
