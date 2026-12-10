using Microsoft.EntityFrameworkCore;
using VetKlinik.Web.Data;
using VetKlinik.Web.Domain;
using VetKlinik.Web.Infrastructure;

namespace VetKlinik.Web.Services;

/// <summary>Bir hizmetin seçilen aralıktaki randevu sayısı ve geliri.</summary>
public record ServiceReportRow(int ServiceId, string ServiceName, int AppointmentCount, int CompletedCount, decimal Revenue);

public record ServiceReport(DateOnly From, DateOnly To, IReadOnlyList<ServiceReportRow> Rows)
{
    public int TotalAppointments => Rows.Sum(r => r.AppointmentCount);
    public int TotalCompleted => Rows.Sum(r => r.CompletedCount);
    public decimal TotalRevenue => Rows.Sum(r => r.Revenue);
}

/// <summary>Yönetim paneli ana ekran özeti: sayılar, günlük akış, onay bekleyenler ve hizmet raporu.</summary>
public record AdminDashboard(
    int UserCount,
    int PetCount,
    int ActiveVetCount,
    int ActiveServiceCount,
    int PendingAppointmentCount,
    int TodayAppointmentCount,
    ServiceReport ServiceReport,
    IReadOnlyList<Appointment> PendingAppointments,
    IReadOnlyList<Appointment> TodayAppointments);

/// <summary>Yönetici raporları. Gruplama ve toplamlar SQL'de yapılır (LINQ GroupBy → GROUP BY).</summary>
public class ReportService(AppDbContext db, TimeProvider? clock = null)
{
    private readonly TimeProvider time = clock ?? TimeProvider.System;

    /// <summary>
    /// [from, to] günleri arasında başlayan randevular, hizmete göre gruplanır.
    /// İptal ve ret sayılmaz; gelir yalnızca tamamlanan randevuların o anki ücretidir.
    /// </summary>
    public async Task<ServiceReport> ServicesAsync(DateOnly from, DateOnly to)
    {
        var start = from.ToDateTime(TimeOnly.MinValue);
        var end = to.AddDays(1).ToDateTime(TimeOnly.MinValue);

        var groups = await db.Appointments
            .Where(a => a.StartsAt >= start && a.StartsAt < end)
            .GroupBy(a => new { a.ServiceId, a.Service.Name })
            .Select(g => new
            {
                g.Key.ServiceId,
                g.Key.Name,
                Count = g.Count(a => a.Status != AppointmentStatus.Cancelled && a.Status != AppointmentStatus.Rejected),
                Completed = g.Count(a => a.Status == AppointmentStatus.Completed),
                Revenue = g.Sum(a => a.Status == AppointmentStatus.Completed ? a.Price : 0m),
            })
            .OrderByDescending(r => r.Revenue)
            .ThenByDescending(r => r.Count)
            .ThenBy(r => r.Name)
            .ToListAsync();

        var rows = groups.Select(g => new ServiceReportRow(g.ServiceId, g.Name, g.Count, g.Completed, g.Revenue)).ToList();
        return new ServiceReport(from, to, rows);
    }

    /// <summary>
    /// Yönetim paneli ana ekran verileri. Tarih verilmezse içinde bulunulan ayın 1'inden bugüne kadar raporlanır.
    /// </summary>
    public async Task<AdminDashboard> DashboardAsync(DateOnly? from = null, DateOnly? to = null)
    {
        var today = ClinicTime.Today(time);
        var rangeFrom = from ?? new DateOnly(today.Year, today.Month, 1);
        var rangeTo = to ?? today;
        var dayStart = today.ToDateTime(TimeOnly.MinValue);
        var dayEnd = today.AddDays(1).ToDateTime(TimeOnly.MinValue);

        var userCount = await db.Users.CountAsync();
        var petCount = await db.Pets.CountAsync();
        var activeVetCount = await db.Veterinarians.CountAsync(v => v.IsActive);
        var activeServiceCount = await db.Services.CountAsync(s => s.IsActive);
        var pendingCount = await db.Appointments.CountAsync(a => a.Status == AppointmentStatus.Pending);

        var todayAppointments = await db.Appointments
            .AsNoTracking()
            .Include(a => a.Pet)
            .Include(a => a.Service)
            .Include(a => a.Veterinarian).ThenInclude(v => v.User)
            .Where(a => a.StartsAt >= dayStart && a.StartsAt < dayEnd
                && a.Status != AppointmentStatus.Cancelled
                && a.Status != AppointmentStatus.Rejected)
            .OrderBy(a => a.StartsAt)
            .ToListAsync();

        var pendingAppointments = await db.Appointments
            .AsNoTracking()
            .Include(a => a.Pet)
            .Include(a => a.Service)
            .Include(a => a.Veterinarian).ThenInclude(v => v.User)
            .Where(a => a.Status == AppointmentStatus.Pending)
            .OrderBy(a => a.StartsAt)
            .Take(8)
            .ToListAsync();

        var serviceReport = await ServicesAsync(rangeFrom, rangeTo);

        return new AdminDashboard(
            userCount,
            petCount,
            activeVetCount,
            activeServiceCount,
            pendingCount,
            todayAppointments.Count,
            serviceReport,
            pendingAppointments,
            todayAppointments);
    }
}
