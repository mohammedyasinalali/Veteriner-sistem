using System.ComponentModel;
using System.Globalization;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.Unicode;
using ModelContextProtocol;
using ModelContextProtocol.Server;
using VetKlinik.Web.Api.Dtos;
using VetKlinik.Web.Auth;
using VetKlinik.Web.Domain;
using VetKlinik.Web.Models.Appointments;
using VetKlinik.Web.Services;

namespace VetKlinik.Web.Mcp;

/// <summary>
/// MCP araçları. İş kuralı yazmaz: MVC ve REST API'nin kullandığı servisleri, anahtarın sahibi adına çağırır.
/// Kural hataları McpException ile Türkçe nedenle döner; asistan kullanıcıya aktarır.
/// Yanıtlar REST API ile aynı DTO'lar ve aynı JSON biçimidir.
/// </summary>
[McpServerToolType]
public class VetKlinikTools(
    IHttpContextAccessor http,
    ServiceCatalogService catalog,
    AppointmentService appointments,
    PetService pets,
    VaccineService vaccines)
{
    private static readonly CultureInfo Turkish = new("tr-TR");

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        Encoder = JavaScriptEncoder.Create(UnicodeRanges.All),
        Converters = { new JsonStringEnumConverter() },
    };

    private static readonly string[] StartFormats =
        ["yyyy-MM-ddTHH:mm", "yyyy-MM-ddTHH:mm:ss", "yyyy-MM-dd HH:mm", "yyyy-MM-ddTHH:mmK", "yyyy-MM-ddTHH:mm:ssK"];

    private CurrentUser Me => CurrentUser.From(http.HttpContext!.User);

    [McpServerTool(Name = "hizmetleri_listele", ReadOnly = true, Idempotent = true, OpenWorld = false)]
    [Description("Kliniğin şu an verdiği hizmetleri listeler: id, ad, süre (dakika) ve ücret (TL). " +
                 "uygun_saatler ve randevu_olustur için hizmetId buradan alınır.")]
    public async Task<string> HizmetleriListele() =>
        Serialize((await catalog.ListAsync(includeInactive: false)).Select(ServiceSummaryDto.From));

    [McpServerTool(Name = "uygun_saatler", ReadOnly = true, Idempotent = true, OpenWorld = false)]
    [Description("Seçilen hizmet ve gün için hekimlerin boş başlangıç saatlerini verir (klinik yerel saati, Europe/Istanbul). " +
                 "Hizmet süresi, mesai ve mevcut randevular hesaba katılır. Boş liste o gün yer olmadığı anlamına gelir.")]
    public async Task<string> UygunSaatler(
        [Description("Hizmet id'si (hizmetleri_listele).")] int hizmetId,
        [Description("Gün, yyyy-MM-dd biçiminde (ör. 2026-12-07).")] string tarih,
        [Description("İsteğe bağlı: yalnız bu hekimin saatleri.")] int? hekimId = null)
    {
        if (!DateOnly.TryParseExact(tarih?.Trim(), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date))
            throw new McpException("Tarih yyyy-MM-dd biçiminde olmalıdır (ör. 2026-12-07).");
        if (appointments.SearchDateProblem(date) is { } problem)
            throw new McpException(problem);

        var service = await catalog.FindAsync(hizmetId);
        if (service is null || !service.IsActive)
            throw new McpException("Hizmet bulunamadı veya şu an verilmiyor. Geçerli id'ler için hizmetleri_listele aracını kullanın.");

        var slots = await appointments.GetAvailableSlotsAsync(service.Id, date, hekimId);
        return Serialize(new AvailabilityDto(service.Id, service.Name, service.DurationMinutes, date,
            slots.Select(VetSlotsDto.From).ToList()));
    }

    [McpServerTool(Name = "asi_takvimi", ReadOnly = true, Idempotent = true, OpenWorld = false)]
    [Description("Hayvanın aşı geçmişini ve yaklaşan/gecikmiş dozlarını verir (daysLeft < 0 ise gecikmiş). " +
                 "Yalnız kullanıcının görebildiği hayvanlar aranır.")]
    public async Task<string> AsiTakvimi([Description("Hayvanın adı (ör. Pamuk). Büyük/küçük harf fark etmez.")] string hayvanAdi)
    {
        var pet = await FindPetAsync(hayvanAdi);
        var schedule = await vaccines.GetScheduleAsync(Me, pet.Id)
                       ?? throw new McpException("Hayvan bulunamadı.");
        return Serialize(PetVaccinesDto.From(schedule));
    }

    [McpServerTool(Name = "randevu_olustur", ReadOnly = false, Destructive = false, Idempotent = false, OpenWorld = false)]
    [Description("Kullanıcının hayvanı için randevu talebi oluşturur; durum 'Onay bekliyor' olur, hekim onaylar veya reddeder. " +
                 "Önce uygun_saatler ile boş bir saat seçin. Çakışma, mesai dışı veya geçmiş saat Türkçe nedenle reddedilir.")]
    public async Task<string> RandevuOlustur(
        [Description("Hayvanın adı (kullanıcının kendi hayvanı).")] string hayvanAdi,
        [Description("Hizmet id'si (hizmetleri_listele).")] int hizmetId,
        [Description("Hekim id'si (uygun_saatler yanıtındaki veterinarianId).")] int hekimId,
        [Description("Başlangıç, klinik yerel saati: yyyy-MM-ddTHH:mm (ör. 2026-12-07T10:00). Saat 15 dakikanın katı olmalı.")] string baslangic)
    {
        if (!DateTime.TryParseExact(baslangic?.Trim(), StartFormats, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var startsAt))
            throw new McpException("Başlangıç yyyy-MM-ddTHH:mm biçiminde olmalıdır (ör. 2026-12-07T10:00).");

        var pet = await FindPetAsync(hayvanAdi);
        var result = await appointments.BookAsync(Me, new BookingFormModel
        {
            PetId = pet.Id,
            ServiceId = hizmetId,
            VeterinarianId = hekimId,
            StartsAt = startsAt,
        });
        if (!result.Succeeded)
            throw new McpException(string.Join(" ", result.Errors));

        var saved = await appointments.FindAsync(Me, result.Value!.Id)
                    ?? throw new McpException("Randevu oluşturuldu ancak okunamadı.");
        return Serialize(AppointmentDto.From(saved));
    }

    /// <summary>Kullanıcının görebildiği hayvanlar içinde Türkçe büyük/küçük harf duyarsız ad eşleşmesi.</summary>
    private async Task<Pet> FindPetAsync(string? name)
    {
        var wanted = name?.Trim() ?? "";
        var visible = await pets.ListAsync(Me);
        var matches = visible.Where(p => string.Compare(p.Name.Trim(), wanted, Turkish, CompareOptions.IgnoreCase) == 0).ToList();

        return matches.Count switch
        {
            1 => matches[0],
            0 => throw new McpException(visible.Count == 0
                ? $"'{wanted}' adında bir hayvan bulunamadı. Kayıtlı hayvanınız yok; önce sitede hayvan ekleyin."
                : $"'{wanted}' adında bir hayvan bulunamadı. Görebildiğiniz hayvanlar: {string.Join(", ", visible.Select(p => p.Name).Distinct())}."),
            _ => throw new McpException($"'{wanted}' adında birden çok hayvan var; bu araç yalnız tek eşleşmede çalışır."),
        };
    }

    private static string Serialize<T>(T value) => JsonSerializer.Serialize(value, Json);
}
