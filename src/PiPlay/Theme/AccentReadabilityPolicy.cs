namespace PiPlay.Theme;

public sealed record AccentReadability(bool IsReadable);

/// <summary>Single policy for arbitrary accent hex values before they reach the theme pipeline.</summary>
public static class AccentReadabilityPolicy
{
    public static AccentReadability Evaluate(string? hex)
    {
        if (!ThemeCatalog.IsValidHex(hex)) return new AccentReadability(false);
        return new AccentReadability(true);
    }

    public static string NearestReadable(string? hex)
    {
        if (!ThemeCatalog.IsValidHex(hex)) return ThemeCatalog.DefaultAccentColor;
        return ThemeCatalog.NormalizeAccentColor(hex);
    }
}
