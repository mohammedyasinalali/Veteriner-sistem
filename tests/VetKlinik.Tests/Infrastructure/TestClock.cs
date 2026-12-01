using VetKlinik.Web.Infrastructure;

namespace VetKlinik.Tests.Infrastructure;

/// <summary>
/// Uygulamanın "bugün"ü klinik saatidir (Europe/Istanbul, UTC+3). Konteyner UTC'de çalıştığı için
/// DateTime.Today 21:00–24:00 UTC arasında bir gün geride kalır; web testleri bunu kullanır.
/// </summary>
public static class TestClock
{
    public static DateOnly Today => ClinicTime.Today(TimeProvider.System);
}
