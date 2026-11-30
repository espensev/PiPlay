namespace PiPlay.Services;

public sealed record FadeDelayOption(string Key, int Milliseconds);

/// <summary>Allowed Popout Player appearance settings and safe defaults.</summary>
public static class PlayerAppearancePolicy
{
    public const int DefaultFadeDelayMs = FadePolicy.IdleDelayMs;

    private static readonly FadeDelayOption[] FadeDelayOptionsValue =
    [
        new("short", 700),
        new("normal", DefaultFadeDelayMs),
        new("long", 2200),
    ];

    public static IReadOnlyList<FadeDelayOption> FadeDelayOptions => FadeDelayOptionsValue;
}
