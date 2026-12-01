using System.ComponentModel;
using System.Globalization;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.Unicode;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;
using VetKlinik.Web.Api.Dtos;
using VetKlinik.Web.Auth;
using VetKlinik.Web.Domain;
using VetKlinik.Web.Models.Appointments;
using VetKlinik.Web.Services;

namespace VetKlinik.Web.Mcp;

/// <summary>
/// MCP araçları. İş kuralı yazmaz: MVC ve REST API'nin kullandığı servisleri, anahtarın sahibi adına çağırır.
/// Kural hataları araç hatası (isError) olarak yalnız Türkçe nedenle döner; asistan kullanıcıya aktarır.
/// (İstisna fırlatılsaydı SDK başına İngilizce önek ekler ve normal kullanıcı hatasını hata olarak loglardı.)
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
    [
        "yyyy-MM-ddTHH:mm", "yyyy-MM-ddTHH:mm:ss", "yyyy-MM-dd HH:mm",
        "yyyy-MM-ddTHH:mmK", "yyyy-MM-ddTHH:mm:ssK", "yyyy-MM-ddTHH:mm:ss.FFFFFFFK",
    ];

    /// <summary>Araç içinde kullanıcıya iletilecek Türkçe hata.</summary>
    private sealed class ToolError(string message) : Exception(message);

    private static async Task<CallToolResult> Run(Func<Task<object>> body)
    {
        try
        {
            return new CallToolResult { Content = [new TextContentBlock { Text = JsonSerializer.Serialize(await body(), Json) }] };
        }
        catch (ToolError e)
        {
            return new CallToolResult { IsError = true, Content = [new TextContentBlock { Text = e.Message }] };
        }
    }

    private CurrentUser Me => CurrentUser.From(http.HttpContext!.User);

    [McpServerTool(Name = "hizmetleri_listele", ReadOnly = true, Idempotent = true, OpenWorld = false)]
    [Description("Kliniğin şu an verdiği hizmetleri listeler: id, ad, süre (dakika) ve ücret (TL). " +
                 "uygun_saatler ve randevu_olustur için hizmetId buradan alınır.")]
    public Task<CallToolResult> HizmetleriListele() => Run(async () =>
        (await catalog.ListAsync(includeInactive: false)).Select(ServiceSummaryDto.From).ToList());

    [McpServerTool(Name = "uygun_saatler", ReadOnly = true, Idempotent = true, OpenWorld = false)]
    [Description("Seçilen hizmet ve gün için hekimlerin boş başlangıç saatlerini verir (klinik yerel saati, Europe/Istanbul). " +
                 "Hizmet süresi, mesai ve mevcut randevular hesaba katılır. Boş liste o gün yer olmadığı anlamına gelir.")]
    public Task<CallToolResult> UygunSaatler(
        [Description("Hizmet id'si, tam sayı (hizmetleri_listele).")] int hizmetId,
        [Description("Gün, yyyy-MM-dd biçiminde (ör. 2026-12-07).")] string tarih,
        [Description("İsteğe bağlı: yalnız bu hekimin saatleri (tam sayı).")] int? hekimId = null) => Run(async () =>
    {
        if (!DateOnly.TryParseExact(tarih?.Trim(), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date))
            throw new ToolError("Tarih yyyy-MM-dd biçiminde olmalıdır (ör. 2026-12-07).");
        if (appointments.SearchDateProblem(date) is { } problem)
            throw new ToolError(problem);

        var service = await catalog.FindAsync(hizmetId);
        if (service is null || !service.IsActive)
            throw new ToolError("Hizmet bulunamadı veya şu an verilmiyor. Geçerli id'ler için hizmetleri_listele aracını kullanın.");

        var slots = await appointments.GetAvailableSlotsAsync(service.Id, date, hekimId);
        return new AvailabilityDto(service.Id, service.Name, service.DurationMinutes, date, slots.Select(VetSlotsDto.From).ToList());
    });

    [McpServerTool(Name = "asi_takvimi", ReadOnly = true, Idempotent = true, OpenWorld = false)]
    [Description("Hayvanın aşı geçmişini ve yaklaşan/gecikmiş dozlarını verir (daysLeft < 0 ise gecikmiş). " +
                 "Yalnız kullanıcının görebildiği hayvanlar aranır.")]
    public Task<CallToolResult> AsiTakvimi(
        [Description("Hayvanın adı (ör. Pamuk). Büyük/küçük harf fark etmez.")] string hayvanAdi) => Run(async () =>
    {
        var pet = FindByName(await pets.ListAsync(Me), hayvanAdi);
        var schedule = await vaccines.GetScheduleAsync(Me, pet.Id) ?? throw new ToolError("Hayvan bulunamadı.");
        return PetVaccinesDto.From(schedule);
    });

    [McpServerTool(Name = "randevu_olustur", ReadOnly = false, Destructive = false, Idempotent = false, OpenWorld = false)]
    [Description("Kullanıcının hayvanı için randevu talebi oluşturur; durum 'Onay bekliyor' olur, hekim onaylar veya reddeder. " +
                 "Yalnız üye (hayvan sahibi) hesapları kullanabilir. Önce uygun_saatler ile boş bir saat seçin. " +
                 "Çakışma, mesai dışı veya geçmiş saat Türkçe nedenle reddedilir.")]
    public Task<CallToolResult> RandevuOlustur(
        [Description("Hayvanın adı (kullanıcının kendi hayvanı).")] string hayvanAdi,
        [Description("Hizmet id'si, tam sayı (hizmetleri_listele).")] int hizmetId,
        [Description("Hekim id'si, tam sayı (uygun_saatler yanıtındaki veterinarianId).")] int hekimId,
        [Description("Başlangıç, klinik yerel saati (Europe/Istanbul), ofsetsiz: yyyy-MM-ddTHH:mm (ör. 2026-12-07T10:00). " +
                     "Dakika 15'in katı olmalı. Z veya +03:00 gibi bir ofset yazılırsa klinik saatine çevrilir.")] string baslangic) => Run(async () =>
    {
        if (!http.HttpContext!.User.IsInRole(Roles.Uye))
            throw new ToolError("Randevuyu yalnızca hayvan sahibi üye hesapları oluşturabilir.");
        if (!DateTime.TryParseExact(baslangic?.Trim(), StartFormats, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var startsAt))
            throw new ToolError("Başlangıç yyyy-MM-ddTHH:mm biçiminde olmalıdır (ör. 2026-12-07T10:00).");

        // Randevu yalnız kendi hayvanına alınır (görebildiği hastalar değil).
        var own = (await pets.ListAsync(Me)).Where(p => p.OwnerId == Me.Id).ToList();
        var pet = FindByName(own, hayvanAdi);
        var result = await appointments.BookAsync(Me, new BookingFormModel
        {
            PetId = pet.Id,
            ServiceId = hizmetId,
            VeterinarianId = hekimId,
            StartsAt = startsAt,
        });
        if (!result.Succeeded)
            throw new ToolError(string.Join(" ", result.Errors));

        var saved = await appointments.FindAsync(Me, result.Value!.Id)
                    ?? throw new ToolError("Randevu oluşturuldu ancak okunamadı.");
        return AppointmentDto.From(saved);
    });

    /// <summary>
    /// Verilen hayvanlar içinde Türkçe büyük/küçük harf duyarsız ad eşleşmesi. Üye kendi hayvanlarının adını
    /// öneri olarak görür; hekim ve Admin'e (çok sayıda başka kişinin hayvanı) liste önerilmez.
    /// </summary>
    private Pet FindByName(IReadOnlyList<Pet> candidates, string? name)
    {
        var wanted = name?.Trim() ?? "";
        var matches = candidates.Where(p => string.Compare(p.Name.Trim(), wanted, Turkish, CompareOptions.IgnoreCase) == 0).ToList();
        if (matches.Count == 1)
            return matches[0];
        if (matches.Count > 1)
            throw new ToolError($"'{wanted}' adında birden çok hayvan var; bu araç yalnız tek eşleşmede çalışır.");

        var me = Me;
        if (me.IsAdmin || me.IsVeterinarian)
            throw new ToolError($"'{wanted}' adında, erişebildiğiniz bir hayvan bulunamadı.");
        throw new ToolError(candidates.Count == 0
            ? $"'{wanted}' adında bir hayvan bulunamadı. Kayıtlı hayvanınız yok; önce sitede hayvan ekleyin."
            : $"'{wanted}' adında bir hayvan bulunamadı. Hayvanlarınız: {string.Join(", ", candidates.Select(p => p.Name))}.");
    }
}
