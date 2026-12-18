using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using VetKlinik.Web.Auth;
using VetKlinik.Web.Domain;

namespace VetKlinik.Web.Data;

public class SeedOptions
{
    public string AdminEmail { get; set; } = "";
    public string AdminPassword { get; set; } = "";
    public string AdminFullName { get; set; } = "";
}

public static class DbSeeder
{
    /// <summary>Rolleri ve Admin hesabını yoksa oluşturur; tekrar çalıştırmak güvenlidir.</summary>
    public static async Task SeedAsync(IServiceProvider services)
    {
        using var scope = services.CreateScope();
        var roleManager = scope.ServiceProvider.GetRequiredService<RoleManager<IdentityRole>>();
        var userManager = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        var options = scope.ServiceProvider.GetRequiredService<IOptions<SeedOptions>>().Value;

        foreach (var role in Roles.All)
        {
            if (!await roleManager.RoleExistsAsync(role))
                Ensure(await roleManager.CreateAsync(new IdentityRole(role)));
        }

        if (await userManager.FindByEmailAsync(options.AdminEmail) is null)
        {
            var admin = new ApplicationUser
            {
                UserName = options.AdminEmail,
                Email = options.AdminEmail,
                EmailConfirmed = true,
                FullName = options.AdminFullName,
            };
            // Ödevde istenen "sau" parolası, parola politikasını geçemez.
            // Bu yüzden özet doğrudan hesaplanır; politika diğer tüm kullanıcılar için geçerlidir.
            admin.PasswordHash = userManager.PasswordHasher.HashPassword(admin, options.AdminPassword);
            Ensure(await userManager.CreateAsync(admin));
            Ensure(await userManager.AddToRoleAsync(admin, Roles.Admin));
        }

        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        await SeedClinicAsync(db);
        await SeedServicesAsync(db);
        await SeedSpecialtiesAsync(db);
        await SeedVeterinariansAsync(db, userManager);
    }

    private static async Task SeedVeterinariansAsync(AppDbContext db, UserManager<ApplicationUser> userManager)
    {
        if (await db.Veterinarians.AnyAsync())
            return;

        var specialties = await db.Specialties.ToDictionaryAsync(s => s.Name);
        var services = await db.Services.ToDictionaryAsync(s => s.Name);

        var seeds = new[]
        {
            (
                Email: "ayse.demir@vetklinik.local",
                FullName: "Ayşe Demir",
                Title: "Dr. Vet. Hek.",
                Gender: VetGender.Kadin,
                AvatarKey: "vet-ayse",
                Specialties: new[] { "Küçük Hayvan", "Dahiliye" },
                Services: new[] { "Muayene", "Aşı", "Tıraş ve Bakım" },
                Hours: new (DayOfWeek Day, TimeOnly Start, TimeOnly End)[]
                {
                    (DayOfWeek.Monday, new(9, 0), new(18, 0)),
                    (DayOfWeek.Tuesday, new(9, 0), new(18, 0)),
                    (DayOfWeek.Wednesday, new(9, 0), new(18, 0)),
                    (DayOfWeek.Thursday, new(9, 0), new(18, 0)),
                    (DayOfWeek.Friday, new(9, 0), new(18, 0)),
                }
            ),
            (
                Email: "mehmet.kaya@vetklinik.local",
                FullName: "Mehmet Kaya",
                Title: "Vet. Hek.",
                Gender: VetGender.Erkek,
                AvatarKey: "vet-mehmet",
                Specialties: new[] { "Cerrahi", "Küçük Hayvan" },
                Services: new[] { "Muayene", "Kısırlaştırma", "Diş Temizliği" },
                Hours: new (DayOfWeek Day, TimeOnly Start, TimeOnly End)[]
                {
                    (DayOfWeek.Monday, new(9, 0), new(17, 0)),
                    (DayOfWeek.Tuesday, new(9, 0), new(17, 0)),
                    (DayOfWeek.Wednesday, new(9, 0), new(17, 0)),
                    (DayOfWeek.Thursday, new(9, 0), new(17, 0)),
                    (DayOfWeek.Friday, new(9, 0), new(17, 0)),
                    (DayOfWeek.Saturday, new(9, 0), new(14, 0)),
                }
            ),
            (
                Email: "zeynep.aydin@vetklinik.local",
                FullName: "Zeynep Aydın",
                Title: "Vet. Hek.",
                Gender: VetGender.Kadin,
                AvatarKey: "vet-zeynep",
                Specialties: new[] { "Dermatoloji", "Egzotik Hayvan" },
                Services: new[] { "Muayene", "Aşı", "Diş Temizliği", "Tıraş ve Bakım" },
                Hours: new (DayOfWeek Day, TimeOnly Start, TimeOnly End)[]
                {
                    (DayOfWeek.Tuesday, new(10, 0), new(18, 0)),
                    (DayOfWeek.Wednesday, new(10, 0), new(18, 0)),
                    (DayOfWeek.Thursday, new(10, 0), new(18, 0)),
                    (DayOfWeek.Friday, new(10, 0), new(18, 0)),
                    (DayOfWeek.Saturday, new(9, 0), new(14, 0)),
                }
            ),
        };

        foreach (var item in seeds)
        {
            var user = await userManager.FindByEmailAsync(item.Email);
            if (user is null)
            {
                user = new ApplicationUser
                {
                    UserName = item.Email,
                    Email = item.Email,
                    EmailConfirmed = true,
                    FullName = item.FullName,
                };
                Ensure(await userManager.CreateAsync(user, "hekim123"));
            }

            if (!await userManager.IsInRoleAsync(user, Roles.Veteriner))
                Ensure(await userManager.AddToRoleAsync(user, Roles.Veteriner));

            db.Veterinarians.Add(new Veterinarian
            {
                UserId = user.Id,
                Title = item.Title,
                Gender = item.Gender,
                AvatarKey = item.AvatarKey,
                IsActive = true,
                Specialties = [.. item.Specialties.Where(specialties.ContainsKey).Select(k => specialties[k])],
                Services = [.. item.Services.Where(services.ContainsKey).Select(k => services[k])],
                Availabilities = [.. item.Hours.Select(h => new VetAvailability { Day = h.Day, Starts = h.Start, Ends = h.End })],
            });
        }

        await db.SaveChangesAsync();
    }

    private static async Task SeedSpecialtiesAsync(AppDbContext db)
    {
        if (await db.Specialties.AnyAsync())
            return;

        db.Specialties.AddRange(
            new Specialty { Name = "Küçük Hayvan" },
            new Specialty { Name = "Egzotik Hayvan" },
            new Specialty { Name = "Cerrahi" },
            new Specialty { Name = "Dermatoloji" },
            new Specialty { Name = "Dahiliye" });
        await db.SaveChangesAsync();
    }

    private static async Task SeedClinicAsync(AppDbContext db)
    {
        if (await db.Clinics.AnyAsync())
            return;

        db.Clinics.Add(new Clinic
        {
            Name = "VetKlinik Sakarya",
            Address = "Serdivan, Sakarya",
            Phone = "0264 000 00 00",
            Hours = [.. Enum.GetValues<DayOfWeek>().Select(day => day switch
            {
                DayOfWeek.Sunday => new ClinicHours { Day = day, IsClosed = true },
                DayOfWeek.Saturday => new ClinicHours { Day = day, Opens = new(9, 0), Closes = new(14, 0) },
                _ => new ClinicHours { Day = day, Opens = new(9, 0), Closes = new(18, 0) },
            })],
        });
        await db.SaveChangesAsync();
    }

    private static async Task SeedServicesAsync(AppDbContext db)
    {
        if (await db.Services.AnyAsync())
            return;

        db.Services.AddRange(
            new Service { Name = "Muayene", Description = "Genel sağlık kontrolü.", DurationMinutes = 30, Price = 500m },
            new Service { Name = "Aşı", Description = "Karma, kuduz ve diğer aşılar.", DurationMinutes = 15, Price = 350m },
            new Service { Name = "Kısırlaştırma", Description = "Genel anestezi altında operasyon.", DurationMinutes = 90, Price = 3000m },
            new Service { Name = "Diş Temizliği", Description = "Diş taşı temizliği ve kontrol.", DurationMinutes = 60, Price = 1500m },
            new Service { Name = "Tıraş ve Bakım", Description = "Tüy kesimi, banyo ve tırnak bakımı.", DurationMinutes = 45, Price = 600m });
        await db.SaveChangesAsync();
    }

    private static void Ensure(IdentityResult result)
    {
        if (!result.Succeeded)
            throw new InvalidOperationException(string.Join(" ", result.Errors.Select(e => e.Description)));
    }
}
