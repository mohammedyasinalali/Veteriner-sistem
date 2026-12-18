using VetKlinik.Web.Domain;

namespace VetKlinik.Web.Infrastructure;

/// <summary>
/// Hekimler için gerçek fotoğraf varsa fotoğrafı, yoksa cinsiyetine göre rastgele atanmış
/// Snapchat/Bitmoji tarzı 3B avatar görselini döner.
/// </summary>
public static class VetAvatarResolver
{
    private static readonly string[] MaleKeys = ["vet-mehmet", "vet-erkek-2", "vet-erkek-3"];
    private static readonly string[] FemaleKeys = ["vet-ayse", "vet-zeynep", "vet-default"];

    private static readonly Dictionary<string, string> KeyToUrl = new(StringComparer.OrdinalIgnoreCase)
    {
        ["vet-mehmet"] = "/images/avatars/vet-mehmet.jpg",
        ["vet-erkek-2"] = "/images/avatars/vet-erkek-2.jpg",
        ["vet-erkek-3"] = "/images/avatars/vet-erkek-3.jpg",
        ["vet-ayse"] = "/images/avatars/vet-ayse.jpg",
        ["vet-zeynep"] = "/images/avatars/vet-zeynep.jpg",
        ["vet-default"] = "/images/avatars/vet-default.jpg",
    };

    public static string PickRandomKey(VetGender gender)
    {
        var pool = gender == VetGender.Erkek ? MaleKeys : FemaleKeys;
        return pool[Random.Shared.Next(pool.Length)];
    }

    public static bool BelongsToGender(string? key, VetGender gender)
    {
        if (string.IsNullOrWhiteSpace(key))
            return false;
        var pool = gender == VetGender.Erkek ? MaleKeys : FemaleKeys;
        return pool.Contains(key.Trim(), StringComparer.OrdinalIgnoreCase);
    }

    public static string For(Veterinarian vet)
    {
        if (!string.IsNullOrWhiteSpace(vet.PhotoFileName))
            return $"/hekim-foto/{vet.Id}?v={Uri.EscapeDataString(vet.PhotoFileName)}";

        if (!string.IsNullOrWhiteSpace(vet.AvatarKey) && KeyToUrl.TryGetValue(vet.AvatarKey.Trim(), out var saved))
            return saved;

        var email = (vet.User?.Email ?? "").ToLowerInvariant();
        if (email.Contains("ayse")) return KeyToUrl["vet-ayse"];
        if (email.Contains("mehmet")) return KeyToUrl["vet-mehmet"];
        if (email.Contains("zeynep")) return KeyToUrl["vet-zeynep"];

        var pool = vet.Gender == VetGender.Erkek ? MaleKeys : FemaleKeys;
        return KeyToUrl[pool[Math.Abs(vet.Id) % pool.Length]];
    }

    public static string ServiceIcon(string serviceName)
    {
        var lower = (serviceName ?? "").ToLowerInvariant();
        if (lower.Contains("muayene")) return "🩺";
        if (lower.Contains("aşı") || lower.Contains("asi")) return "💉";
        if (lower.Contains("kısır") || lower.Contains("cerrahi") || lower.Contains("operasyon")) return "🏥";
        if (lower.Contains("diş") || lower.Contains("dis")) return "🦷";
        if (lower.Contains("tıraş") || lower.Contains("tiras") || lower.Contains("bakım") || lower.Contains("bakim")) return "✂️";
        return "🐾";
    }

    public static string ShortDay(DayOfWeek day) => day switch
    {
        DayOfWeek.Monday => "Pzt",
        DayOfWeek.Tuesday => "Sal",
        DayOfWeek.Wednesday => "Çar",
        DayOfWeek.Thursday => "Per",
        DayOfWeek.Friday => "Cum",
        DayOfWeek.Saturday => "Cmt",
        DayOfWeek.Sunday => "Paz",
        _ => "",
    };

    public static string ScheduleSummary(Veterinarian vet)
    {
        if (vet.Availabilities is null || vet.Availabilities.Count == 0)
            return "Esnek çalışma saatleri";

        var ordered = TurkishDays.Week
            .Select(d => vet.Availabilities.FirstOrDefault(a => a.Day == d))
            .Where(a => a is not null)
            .Cast<VetAvailability>()
            .ToList();

        if (ordered.Count == 0)
            return "Esnek çalışma saatleri";

        var days = ordered.Count >= 3
            ? $"{ShortDay(ordered.First().Day)} – {ShortDay(ordered.Last().Day)}"
            : string.Join(", ", ordered.Select(a => ShortDay(a.Day)));

        var earliest = ordered.Min(a => a.Starts);
        var latest = ordered.Max(a => a.Ends);
        return $"{days} · {earliest:HH\\:mm}–{latest:HH\\:mm}";
    }
}
