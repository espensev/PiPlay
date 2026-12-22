using System.Globalization;
using System.Windows.Media;

namespace PiPlay.Theme;

/// <summary>
/// What a typed color means. Text that is only not finished yet is normal editing and gets no message.
/// A real mistake gets one plain line that names it.
/// </summary>
internal static class AccentInput
{
    /// <summary>A <c>#RRGGBB</c> color once six digits are there. Null twice means not finished.</summary>
    public static (string? Color, string? Problem) ReadHex(string? text)
    {
        var digits = (text ?? string.Empty).Trim();
        if (digits.StartsWith('#')) digits = digits[1..];
        foreach (var rune in digits.EnumerateRunes())
            if (!rune.IsAscii || !char.IsAsciiHexDigit((char)rune.Value))
                return (null, $"“{rune}” is not a hex digit. Use 0 to 9 and A to F.");
        return digits.Length switch
        {
            6 => (ThemeCatalog.NormalizeAccentColor(digits), null),
            > 6 => (null, "A hex color has six digits."),
            _ => (null, null),
        };
    }

    /// <param name="channel">"Red", "Green" or "Blue", as the message names it.</param>
    public static (byte? Value, string? Problem) ReadChannel(string? text, string channel)
    {
        var digits = (text ?? string.Empty).Trim();
        if (digits.Length == 0) return (null, null);
        if (!digits.All(char.IsAsciiDigit)) return (null, $"{channel} takes digits only.");
        return byte.TryParse(digits, NumberStyles.None, CultureInfo.InvariantCulture, out var value)
            ? (value, null)
            : (null, $"{channel} goes from 0 to 255.");
    }

    /// <summary>
    /// The color PiPlay paints when <paramref name="color"/> is too dark to stand out on its surfaces, or
    /// null when it paints the color itself. The rule is <see cref="ThemeColors.DeriveAccentSet"/>'s.
    /// </summary>
    public static string? PaintedInstead(string color, Color lightestSurface)
    {
        var stored = ThemeColors.ParseColor(color);
        var painted = ThemeColors.EnsureContrast(stored, lightestSurface);
        return painted == stored ? null : Hex(painted);
    }

    public static string Hex(Color color) => $"#{color.R:X2}{color.G:X2}{color.B:X2}";
}
