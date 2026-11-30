// Contrast numbers computed with the app's own theme implementation (ThemeColors and ThemeCatalog
// from PiPlay.dll), so they match what the windows paint. Part of the UI review tool; see README.md.
using System.Windows.Media;
using PiPlay.Theme;

namespace PiPlay.UiReview;

internal static class ContrastProbe
{
    public static void Run()
    {
        var white = Colors.White;
        var def = ThemeColors.DeriveAccentSet(
            ThemeCatalog.DefaultAccentColor, ThemeCatalog.PresetFor(ThemeCatalog.DefaultThemeId));
        Console.WriteLine("== default derived seeds (Colors.xaml) ==");
        Console.WriteLine($"  OnAccentHover={Hex(def.OnAccentHover)} AccentText={Hex(def.AccentText)} OnDanger={Hex(ThemeColors.EnsureReadableForeground(ThemeColors.ParseColor(ThemeCatalog.PresetFor(ThemeCatalog.DefaultThemeId).Palette.Danger)))}");
        foreach (var preset in ThemeCatalog.Presets)
        {
            var surfaceBase = ThemeColors.ParseColor(preset.Palette.SurfaceBase);
            var surfaceRaised = ThemeColors.ParseColor(preset.Palette.SurfaceRaised);
            var appBackground = ThemeColors.ParseColor(preset.Palette.AppBackground);
            Console.WriteLine($"== {preset.Id} ==");
            Console.WriteLine("  accent        hoverLbl  pressedLbl   restLbl  badge(Base)  chipText(AppBg)  comboSel(Raised)  glyph@tint0/50  glyph@tint100");
            foreach (var option in ThemeCatalog.AccentOptions)
            {
                var s50 = ThemeColors.DeriveAccentSet(option.HexColor, preset, 50);
                var s100 = ThemeColors.DeriveAccentSet(option.HexColor, preset, 100);
                var badge = ThemeColors.ContrastRatio(s50.Primary, Over(s50.Subtle, surfaceBase));
                var chip = ThemeColors.ContrastRatio(s50.Primary, Over(s50.Subtle, appBackground));
                var combo = ThemeColors.ContrastRatio(s50.Primary, surfaceRaised);
                // The toolbar glyphs sit on the title-bar gradient; sample it at its start (the tint) and
                // halfway to the surface, because that is where the contrast is lowest.
                var tintMid = ThemeColors.Mix(s50.ShellTint, surfaceBase, 0.5);
                Console.WriteLine(
                    $"  {option.DisplayName,-12} {ThemeColors.ContrastRatio(s50.OnAccent, s50.Hover),8:0.00} {ThemeColors.ContrastRatio(s50.OnAccentPressed, s50.Pressed),11:0.00} {ThemeColors.ContrastRatio(s50.OnAccent, s50.Primary),8:0.00} {badge,12:0.00} {chip,15:0.00} {combo,16:0.00}   {ThemeColors.ContrastRatio(s50.ChromeGlyph, s50.ShellTint),5:0.00}/{ThemeColors.ContrastRatio(s50.ChromeGlyph, tintMid),5:0.00} {ThemeColors.ContrastRatio(s100.ChromeGlyph, s100.ShellTint),12:0.00}");
            }
            var danger = ThemeColors.ParseColor(preset.Palette.Danger);
            var amber = ThemeColors.ParseColor("#D69A2E");
            Console.WriteLine($"  White on Danger = {ThemeColors.ContrastRatio(white, danger):0.00} | Danger as text on AppBackground = {ThemeColors.ContrastRatio(danger, appBackground):0.00} | AccentAmber on SurfaceBase = {ThemeColors.ContrastRatio(amber, surfaceBase):0.00} | TextSecondary on SurfaceRaised = {ThemeColors.ContrastRatio(ThemeColors.ParseColor(preset.Palette.TextSecondary), surfaceRaised):0.00}");
            Console.WriteLine($"  Borders: Subtle vs Base {ThemeColors.ContrastRatio(ThemeColors.ParseColor(preset.Palette.BorderSubtle), surfaceBase):0.00} | Subtle vs Raised {ThemeColors.ContrastRatio(ThemeColors.ParseColor(preset.Palette.BorderSubtle), surfaceRaised):0.00} | Strong vs Base {ThemeColors.ContrastRatio(ThemeColors.ParseColor(preset.Palette.BorderStrong), surfaceBase):0.00} | SurfaceRaised vs AppBackground {ThemeColors.ContrastRatio(surfaceRaised, appBackground):0.00}");
        }

        Console.WriteLine("== custom-accent sweep (hue 0-345 step 15, sat 0.25-1.0 step 0.25, val 0.25-1.0 step 0.25) ==");
        foreach (var preset in ThemeCatalog.Presets)
        {
            var surfaceBase = ThemeColors.ParseColor(preset.Palette.SurfaceBase);
            int total = 0, hover45 = 0, hover30 = 0, glyph50 = 0, glyph100 = 0, badge45 = 0;
            double minHover = 99, minGlyph = 99;
            var worstHover = "";
            var worstGlyph = "";
            for (var h = 0; h < 360; h += 15)
            for (var s = 0.25; s <= 1.001; s += 0.25)
            for (var v = 0.25; v <= 1.001; v += 0.25)
            {
                var c = ColorMath.HsvToRgb(h, s, v);
                var hex = $"#{c.R:X2}{c.G:X2}{c.B:X2}";
                var s50 = ThemeColors.DeriveAccentSet(hex, preset, 50);
                var s100 = ThemeColors.DeriveAccentSet(hex, preset, 100);
                var hover = ThemeColors.ContrastRatio(s50.OnAccentHover, s50.Hover);
                var g50 = ThemeColors.ContrastRatio(s50.ChromeGlyph, s50.ShellTint);
                var g100 = ThemeColors.ContrastRatio(s100.ChromeGlyph, s100.ShellTint);
                var badge = ThemeColors.ContrastRatio(s50.Primary, Over(s50.Subtle, surfaceBase));
                total++;
                if (hover < 4.5) { hover45++; if (hover < minHover) { minHover = hover; worstHover = hex; } }
                if (hover < 3.0) hover30++;
                if (g50 < 3.0) glyph50++;
                if (g100 < 3.0) { glyph100++; if (g100 < minGlyph) { minGlyph = g100; worstGlyph = hex; } }
                if (badge < 4.5) badge45++;
            }
            Console.WriteLine($"  {preset.Id,-10} n={total} | hovered label <4.5: {hover45} (<3.0: {hover30}, min {minHover:0.00} at {worstHover}) | toolbar glyph on tint <3.0: @50 {glyph50}, @100 {glyph100} (min {minGlyph:0.00} at {worstGlyph}) | badge text <4.5: {badge45}");
        }
    }

    // sRGB over-compositing, as WPF renders an alpha brush over an opaque surface.
    private static Color Over(Color src, Color dst)
    {
        var a = src.A / 255.0;
        return Color.FromRgb(Ch(src.R, dst.R, a), Ch(src.G, dst.G, a), Ch(src.B, dst.B, a));
    }

    private static byte Ch(byte s, byte d, double a) => (byte)Math.Round(s * a + d * (1 - a));

    private static string Hex(Color c) => $"#{c.A:X2}{c.R:X2}{c.G:X2}{c.B:X2}";
}
