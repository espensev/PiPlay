namespace PiPlay.Services;

public sealed record FadeDelayOption(string Key, string DisplayName, int Milliseconds);

/// <summary>Allowed Popout Player appearance settings and safe defaults.</summary>
public static class PlayerAppearancePolicy
{
    public const string DefaultAccent = "cyan";
    public const int DefaultFadeIdleDelayMs = FadePolicy.IdleDelayMs;

    private static readonly string[] AllowedAccents = ["cyan", "violet", "green", "amber"];

    private static readonly FadeDelayOption[] FadeDelayOptionsValue =
    [
        new("short", "Short", 700),
        new("normal", "Normal", DefaultFadeIdleDelayMs),
        new("long", "Long", 2200),
    ];

    public static IReadOnlyList<FadeDelayOption> FadeDelayOptions => FadeDelayOptionsValue;

    public static string NormalizeAccent(string? key)
    {
        if (string.IsNullOrWhiteSpace(key)) return DefaultAccent;
        var normalized = key.Trim();
        return AllowedAccents.Contains(normalized, StringComparer.OrdinalIgnoreCase)
            ? normalized.ToLowerInvariant()
            : DefaultAccent;
    }

    public static int NormalizeFadeIdleDelayMs(int milliseconds) =>
        milliseconds switch
        {
            1500 => 700,
            2500 => 1200,
            4000 => 2200,
            _ when FadeDelayOptionsValue.Any(o => o.Milliseconds == milliseconds) => milliseconds,
            _ => DefaultFadeIdleDelayMs,
        };

    public static FadeDelayOption FadeDelayOptionFor(int milliseconds)
    {
        var normalized = NormalizeFadeIdleDelayMs(milliseconds);
        return FadeDelayOptionsValue.First(o => o.Milliseconds == normalized);
    }
}
