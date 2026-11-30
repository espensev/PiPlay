using System.Windows;
using System.IO;
using System.Windows.Media;
using PiPlay.Services;
using PiPlay.Theme;

namespace PiPlay.Tests;

[Trait(TestCategories.Key, TestCategories.Logic)]
public class ThemeCatalogTests
{
    [Fact]
    public void Presets_have_unique_stable_ids_and_required_first_pass_options()
    {
        var ids = ThemeCatalog.Presets.Select(p => p.Id).ToArray();

        Assert.Equal(ids.Length, ids.Distinct(StringComparer.Ordinal).Count());
        Assert.Contains("sharp-dark", ids);
        Assert.Contains("minimal", ids);
        Assert.Contains("soft-glass", ids);
        Assert.All(ids, id => Assert.Equal(id, ThemeCatalog.NormalizeThemeId(id.ToUpperInvariant())));
    }

    [Fact]
    public void Accent_options_store_normalized_hex_colors()
    {
        var colors = ThemeCatalog.AccentOptions.Select(o => o.HexColor).ToArray();

        Assert.Equal(colors.Length, colors.Distinct(StringComparer.OrdinalIgnoreCase).Count());
        Assert.All(colors, color =>
        {
            Assert.Equal(color, ThemeCatalog.NormalizeAccentColor(color));
            Assert.StartsWith("#", color);
            Assert.Equal(7, color.Length);
        });
    }

    [Theory]
    [InlineData("#a78bfa", "#A78BFA")]
    [InlineData("38d996", "#38D996")]
    [InlineData("not-a-color", "#2BAED0")]
    [InlineData("#12345", "#2BAED0")]
    public void Accent_hex_is_normalized_or_reset_to_default(string input, string expected)
    {
        Assert.Equal(expected, ThemeCatalog.NormalizeAccentColor(input));
    }

    [Theory]
    [InlineData("#00D4FF", true)]
    [InlineData("#abcdef", true)]
    [InlineData("00D4FF", true)]
    [InlineData("not-a-color", false)]
    [InlineData("#12345", false)]
    [InlineData("#1234567", false)]
    [InlineData(null, false)]
    [InlineData("", false)]
    public void IsValidHex_matches_the_canonical_normalizer(string? input, bool expected)
    {
        Assert.Equal(expected, ThemeCatalog.IsValidHex(input));
    }

    // --- Visual token sets: radii + native corner mode (docs/Theme_Preset_Differences.md) ---

    private static IEnumerable<double> AllRadii(ThemeRadii r) =>
        [r.PopoutFrame, r.Button, r.IconButton, r.Input,
         r.Panel, r.Popup, r.Swatch, r.ScrollbarThumb, r.ToolTip];

    [Fact]
    public void Preset_radii_are_sane_and_ordered_by_softness()
    {
        foreach (var preset in ThemeCatalog.Presets)
        {
            Assert.All(AllRadii(preset.Radii), v =>
                Assert.True(v is >= 0 and <= 24, $"{preset.Id}: radius {v} outside 0..24."));
            Assert.True(Enum.IsDefined(preset.DwmCorners), $"{preset.Id}: undefined DwmCornerMode.");
        }

        // Soft Glass is the floating overlay theme: its popout frame is its roundest window shape.
        var softGlass = ThemeCatalog.PresetFor("soft-glass");
        Assert.True(softGlass.Radii.PopoutFrame >= softGlass.Radii.Panel);

        // Theme personality ordering (docs/Theme_Preset_Differences.md): sharp <= minimal <= soft-glass per token.
        var sharp = AllRadii(ThemeCatalog.PresetFor("sharp-dark").Radii).ToArray();
        var minimal = AllRadii(ThemeCatalog.PresetFor("minimal").Radii).ToArray();
        var soft = AllRadii(softGlass.Radii).ToArray();
        for (var i = 0; i < sharp.Length; i++)
        {
            Assert.True(sharp[i] <= minimal[i], $"sharp token {i} ({sharp[i]}) above minimal ({minimal[i]}).");
            Assert.True(minimal[i] <= soft[i], $"minimal token {i} ({minimal[i]}) above soft-glass ({soft[i]}).");
        }
    }

    [Theory]
    [InlineData(null, "theme")]
    [InlineData("", "theme")]
    [InlineData("THEME", "theme")]
    [InlineData("Square", "square")]
    [InlineData("small", "theme")]   // "small" was dropped 2026-11; stored values follow the theme
    [InlineData("soft", "round")]   // "soft" is a legacy alias for "round" (deduped 2026-06)
    [InlineData("round", "round")]
    [InlineData("bogus", "theme")]
    public void Corner_style_normalizes_to_the_catalog_vocabulary(string? input, string expected)
    {
        Assert.Equal(expected, ThemeCatalog.NormalizeCornerStyle(input));
    }

    [Fact]
    public void Corner_style_override_swaps_the_whole_profile_for_every_preset()
    {
        foreach (var preset in ThemeCatalog.Presets)
        {
            // "theme" follows the preset; the named styles replace radii AND native mode together.
            Assert.Equal(preset.Radii, ThemeCatalog.RadiiFor(preset, "theme"));
            Assert.Equal(preset.DwmCorners, ThemeCatalog.DwmCornersFor(preset, "theme"));

            Assert.All(AllRadii(ThemeCatalog.RadiiFor(preset, "square")), v => Assert.Equal(0, v));
            Assert.Equal(DwmCornerMode.Square, ThemeCatalog.DwmCornersFor(preset, "square"));

            // "small" is a legacy alias for "theme" (the option was dropped 2026-11): it resolves
            // identically to "theme" now — same radii and native corner.
            Assert.Equal(ThemeCatalog.RadiiFor(preset, "theme"), ThemeCatalog.RadiiFor(preset, "small"));
            Assert.Equal(ThemeCatalog.DwmCornersFor(preset, "theme"), ThemeCatalog.DwmCornersFor(preset, "small"));

            // "soft" is a legacy alias for "round" (both were always DWMWCP_ROUND): it resolves
            // identically to "round" now — same radii and native corner.
            Assert.Equal(ThemeCatalog.RadiiFor(preset, "round"), ThemeCatalog.RadiiFor(preset, "soft"));
            Assert.Equal(ThemeCatalog.DwmCornersFor(preset, "round"), ThemeCatalog.DwmCornersFor(preset, "soft"));

            Assert.Equal(ThemeCatalog.PresetFor("soft-glass").Radii, ThemeCatalog.RadiiFor(preset, "round"));
            Assert.Equal(DwmCornerMode.Round, ThemeCatalog.DwmCornersFor(preset, "round"));
        }
    }

    // --- Accent switch rule (docs/Theme_Preset_Differences.md) ---

    [Theory]
    [InlineData("#2BAED0", "sharp-dark", "soft-glass", "#9E84F0")]   // on previous default → adopt next default
    [InlineData("#2baed0", "sharp-dark", "soft-glass", "#9E84F0")]   // lowercase normalizes before comparison
    [InlineData("#FFC857", "sharp-dark", "soft-glass", "#FFC857")]   // custom accent survives the switch
    [InlineData("#ffc857", "sharp-dark", "soft-glass", "#FFC857")]   // …and comes back normalized
    [InlineData("#9E84F0", "soft-glass", "sharp-dark", "#2BAED0")]   // works in both directions
    public void Accent_for_theme_switch_preserves_custom_accents(
        string current, string fromTheme, string toTheme, string expected)
    {
        Assert.Equal(expected, ThemeCatalog.AccentForThemeSwitch(
            current, ThemeCatalog.PresetFor(fromTheme), ThemeCatalog.PresetFor(toTheme)));
    }

    // --- Per-preset palette readability (docs/Theme_Preset_Differences.md), same Wcag gates as the
    // Colors.xaml seed theories in XamlInvariantTests but across EVERY preset palette. ---

    public static IEnumerable<object[]> PresetIds() =>
        ThemeCatalog.Presets.Select(p => new object[] { p.Id });

    [Theory]
    [MemberData(nameof(PresetIds))]
    public void Preset_palettes_meet_contrast_minimums(string presetId)
    {
        var p = ThemeCatalog.PresetFor(presetId).Palette;

        Assert.True(Wcag.ContrastRatio(p.TextPrimary, p.AppBackground) >= 4.5, $"{presetId}: TextPrimary on AppBackground.");
        Assert.True(Wcag.ContrastRatio(p.TextPrimary, p.SurfaceBase) >= 4.5, $"{presetId}: TextPrimary on SurfaceBase.");
        Assert.True(Wcag.ContrastRatio(p.TextPrimary, p.SurfaceRaised) >= 4.5, $"{presetId}: TextPrimary on SurfaceRaised.");
        Assert.True(Wcag.ContrastRatio(p.TextSecondary, p.SurfaceBase) >= 4.5, $"{presetId}: TextSecondary on SurfaceBase.");

        // DangerButton renders white text on the Danger fill. Gated at the 3.0:1 UI-component
        // level: white-on-red has never met 4.5:1 (the rose #E45D75 used by sharp-dark/soft-glass
        // is 3.43:1; minimal's warmer #E8564C is 3.58:1) and the button is a large bold CTA.
        Assert.True(Wcag.ContrastRatio("#FFFFFF", p.Danger) >= 3.0, $"{presetId}: white text on Danger.");

        // Every offered accent stays readable on every preset's hover surface (glyph gate) and
        // keeps carrying the dark AccentButton text (fill gate).
        foreach (var option in ThemeCatalog.AccentOptions)
        {
            var glyph = Wcag.ContrastRatio(option.HexColor, p.SurfaceHover);
            Assert.True(glyph >= 3.0, $"{presetId}: accent {option.Key} on hover surface = {glyph:F2}:1.");
            var text = Wcag.ContrastRatio("#FF06141A", option.HexColor);
            Assert.True(text >= 4.5, $"{presetId}: dark button text on accent {option.Key} = {text:F2}:1.");
        }
    }

    // --- review 2026-11-29 (M-11): menu/combo highlights and the scrollbar thumb are SurfaceHover
    // on SurfaceBase and were only 1.19-1.47:1, hard to see. The hover fill must stand out. ---

    [Theory]
    [MemberData(nameof(PresetIds))]
    public void Hover_surface_stands_out_from_the_base_surface(string presetId)
    {
        var p = ThemeCatalog.PresetFor(presetId).Palette;
        var ratio = ThemeColors.ContrastRatio(
            ThemeColors.ParseColor(p.SurfaceHover), ThemeColors.ParseColor(p.SurfaceBase));
        Assert.True(ratio >= 1.5,
            $"{presetId}: SurfaceHover ({p.SurfaceHover}) on SurfaceBase ({p.SurfaceBase}) is only {ratio:F2}:1.");
    }

    // --- The shipped palette is stated once, on purpose: the palette table in
    // docs/Theme_Preset_Differences.md. The catalog must agree with it, so a palette edit is a
    // decision made in both places rather than a value copied into a third. ---

    [Theory]
    [MemberData(nameof(PresetIds))]
    public void Shipped_palette_matches_the_design_document(string presetId)
    {
        var preset = ThemeCatalog.PresetFor(presetId);
        var documented = PaletteTable().TryGetValue(preset.DisplayName, out var table)
            ? table
            : throw new InvalidOperationException($"The palette table has no '{preset.DisplayName}' column.");

        var tokens = typeof(ThemePalette).GetProperties()
            .ToDictionary(p => p.Name, p => (string)p.GetValue(preset.Palette)!);

        // Every token the palette defines is stated there, and nothing else is.
        Assert.Equal(tokens.Keys.OrderBy(k => k, StringComparer.Ordinal), documented.Keys.OrderBy(k => k, StringComparer.Ordinal));
        foreach (var (token, hex) in tokens)
            Assert.True(string.Equals(hex, documented[token], StringComparison.OrdinalIgnoreCase),
                $"{presetId}.{token}: catalog says {hex}, the design document says {documented[token]}.");
    }

    [Fact]
    public void Palette_tokens_are_defined_hex_colors()
    {
        foreach (var preset in ThemeCatalog.Presets)
        {
            foreach (var p in typeof(ThemePalette).GetProperties())
            {
                var hex = (string)p.GetValue(preset.Palette)!;
                // Six hex digits is one byte per channel, so every channel is defined and in range.
                Assert.Matches("^#[0-9A-Fa-f]{6}$", hex);
            }
        }
    }

    [Fact]
    public void Preset_defaults_are_values_a_settings_file_could_hold()
    {
        foreach (var preset in ThemeCatalog.Presets)
        {
            Assert.Contains(preset.DefaultAccentColor, ThemeCatalog.AccentOptions.Select(o => o.HexColor));
            Assert.Equal(preset.DefaultFadeDelayPreset, ThemeCatalog.NormalizeFadeDelayPreset(preset.DefaultFadeDelayPreset));
            Assert.InRange(preset.DefaultActiveWindowOpacity, WindowOpacityPolicy.UiFloor, WindowOpacityPolicy.Max);
            Assert.InRange(preset.DefaultIdleWindowOpacity, WindowOpacityPolicy.UiFloor, preset.DefaultActiveWindowOpacity);
        }
    }

    [Fact]
    public void Border_subtle_is_fainter_than_border_strong_on_the_base_surface()
    {
        // Control outlines are meant to read as a faint hairline: the subtle border must stand out
        // less from the base surface than the strong one does, in every preset.
        foreach (var preset in ThemeCatalog.Presets)
        {
            var p = preset.Palette;
            var strong = ThemeColors.ContrastRatio(ThemeColors.ParseColor(p.BorderStrong), ThemeColors.ParseColor(p.SurfaceBase));
            var subtle = ThemeColors.ContrastRatio(ThemeColors.ParseColor(p.BorderSubtle), ThemeColors.ParseColor(p.SurfaceBase));
            Assert.True(strong > subtle, $"{preset.Id}: BorderSubtle ({subtle:F2}:1) is not fainter than BorderStrong ({strong:F2}:1).");
        }
    }

    /// <summary>Token -> hex, per preset display name, read from the document's palette table.</summary>
    private static Dictionary<string, Dictionary<string, string>> PaletteTable()
    {
        var document = Path.GetFullPath(Path.Combine(XamlTestFiles.SrcDir, "..", "..", "docs", "Theme_Preset_Differences.md"));
        var rows = File.ReadAllLines(document)
            .SkipWhile(l => !l.StartsWith("## Palette", StringComparison.Ordinal))
            .Skip(1)
            .TakeWhile(l => !l.StartsWith("## ", StringComparison.Ordinal))
            .Where(l => l.StartsWith("|"))
            .ToList();

        // A cell may pair two tokens ("BorderSubtle / BorderStrong"): it splits on both sides alike.
        string[][] Cells(string row) => row.Replace("`", "").Trim().Trim('|').Split('|')
            .Select(c => c.Split(" / ").Select(part => part.Trim()).ToArray())
            .ToArray();
        var names = Cells(rows[0]).Skip(1).Select(c => c[0]).ToList();
        var table = rows.Skip(2).Select(Cells).ToList();

        var palette = names.ToDictionary(n => n, _ => new Dictionary<string, string>(StringComparer.Ordinal), StringComparer.Ordinal);
        foreach (var row in table)
        {
            for (var column = 1; column < row.Length; column++)
            {
                Assert.Equal(row[0].Length, row[column].Length);
                for (var i = 0; i < row[0].Length; i++)
                    palette[names[column - 1]][row[0][i]] = row[column][i];
            }
        }
        return palette;
    }

    // --- Anti-collapse identity gates. The ordering test guarantees only <=, which a
    // regression collapsing presets back to near-identical values would still pass. These assert the
    // presets stay visibly distinct on the axes v2 newly diverges. ---

    [Fact]
    public void Preset_identities_stay_visually_distinct()
    {
        var sharp = ThemeCatalog.PresetFor("sharp-dark");
        var minimal = ThemeCatalog.PresetFor("minimal");
        var soft = ThemeCatalog.PresetFor("soft-glass");

        // Popout-frame rounding strictly increases sharp < minimal < soft-glass.
        Assert.True(sharp.Radii.PopoutFrame < minimal.Radii.PopoutFrame,
            $"sharp PopoutFrame {sharp.Radii.PopoutFrame} not below minimal {minimal.Radii.PopoutFrame}.");
        Assert.True(minimal.Radii.PopoutFrame < soft.Radii.PopoutFrame,
            $"minimal PopoutFrame {minimal.Radii.PopoutFrame} not below soft-glass {soft.Radii.PopoutFrame}.");

        // Soft Glass popout reads as the overlay-soft shape: at least 16 DIP rounder than Sharp.
        Assert.True(soft.Radii.PopoutFrame - sharp.Radii.PopoutFrame >= 16,
            $"soft-glass PopoutFrame only {soft.Radii.PopoutFrame - sharp.Radii.PopoutFrame} DIP above sharp.");

        // Native corner mode is distinct per preset: Sharp pristine, Minimal small, Soft Glass round.
        Assert.Equal(DwmCornerMode.Default, sharp.DwmCorners);
        Assert.Equal(DwmCornerMode.SmallRound, minimal.DwmCorners);
        Assert.Equal(DwmCornerMode.Round, soft.DwmCorners);

        // Each preset ships a distinct default accent identity.
        Assert.Equal(3, new[]
        {
            sharp.DefaultAccentColor, minimal.DefaultAccentColor, soft.DefaultAccentColor,
        }.Distinct(StringComparer.OrdinalIgnoreCase).Count());
    }

    [Fact]
    public void Preset_behavior_defaults_stay_differentiated()
    {
        var sharp = ThemeCatalog.PresetFor("sharp-dark");
        var minimal = ThemeCatalog.PresetFor("minimal");
        var soft = ThemeCatalog.PresetFor("soft-glass");

        // Fade delay diverges across all three. It is NON-MONOTONIC (normal/long/short =
        // 2500/4000/1500), so an ordering inequality would be wrong — assert pairwise distinctness.
        Assert.Equal(3, new[]
        {
            sharp.DefaultFadeDelayPreset, minimal.DefaultFadeDelayPreset, soft.DefaultFadeDelayPreset,
        }.Distinct(StringComparer.Ordinal).Count());

        // Fade reclaims the top-bar row by default under every preset. The explicit override still
        // lets a user reserve it, but a preset-following install never keeps a blank strip.
        Assert.True(soft.DefaultStripAutoHide);
        Assert.True(sharp.DefaultStripAutoHide);
        Assert.True(minimal.DefaultStripAutoHide);

        // Opaque -> quiet -> glass is a strict, visible behavior axis. Every value remains inside
        // the owner's 0-30% transparency direction (>= 0.70).
        Assert.Equal(1.0, sharp.DefaultActiveWindowOpacity);
        Assert.Equal(1.0, sharp.DefaultIdleWindowOpacity);
        Assert.True(sharp.DefaultActiveWindowOpacity > minimal.DefaultActiveWindowOpacity);
        Assert.True(minimal.DefaultActiveWindowOpacity > soft.DefaultActiveWindowOpacity);
        Assert.True(sharp.DefaultIdleWindowOpacity > minimal.DefaultIdleWindowOpacity);
        Assert.True(minimal.DefaultIdleWindowOpacity > soft.DefaultIdleWindowOpacity);
        Assert.True(soft.DefaultIdleWindowOpacity >= 0.70);
    }

    // --- CON-1 (theme-v2 Phase B): derived accent tokens stay WCAG-safe in their PINNED pairings,
    // across every offered accent x every theme profile (see docs/Theme_Preset_Differences.md).
    // The naive derivation reused OnAccent on the darker pressed fill, dropping the dim steel chip to
    // 3.82:1; OnAccentPressed is re-picked against the pressed fill so it stays readable. Uses the
    // independent Wcag oracle (not the production ContrastRatio it polices). AccentMuted/Subtle/Glow
    // are contextual/alpha tokens with no consumer in this pass — gated when a consumer lands, per the
    // spec's conditional-on-use rule (and AccentMuted has a known light-text gap on bright minimal/
    // soft-glass chips that needs a design decision before it ships). ---

    public static IEnumerable<object[]> AccentByPreset() =>
        from preset in ThemeCatalog.Presets
        from accent in ThemeCatalog.AccentOptions
        select new object[] { preset.Id, accent.Key };

    private static string Hex(Color c) => $"#{c.R:X2}{c.G:X2}{c.B:X2}";

    [Theory]
    [MemberData(nameof(AccentByPreset))]
    public void Derived_accent_tokens_meet_contrast_minimums(string presetId, string accentKey)
    {
        var preset = ThemeCatalog.PresetFor(presetId);
        var accent = ThemeCatalog.AccentOptions.Single(o => o.Key == accentKey).HexColor;
        var set = ThemeColors.DeriveAccentSet(accent, preset);

        // OnAccent must read on both the primary fill and the (lighter) hover fill.
        var onPrimary = Wcag.ContrastRatio(Hex(set.OnAccent), Hex(set.Primary));
        Assert.True(onPrimary >= 4.5, $"{presetId}/{accentKey}: OnAccent on AccentPrimary = {onPrimary:F2}:1.");
        var onHover = Wcag.ContrastRatio(Hex(set.OnAccent), Hex(set.Hover));
        Assert.True(onHover >= 4.5, $"{presetId}/{accentKey}: OnAccent on AccentHover = {onHover:F2}:1.");

        // CON-1: OnAccentPressed must read on the DARKER pressed fill. Steel on soft-glass is the
        // tightest pair at 4.52:1 (white foreground) — only ~0.02 above the floor — so a future
        // PressedBlackMix increase for any dim accent must not silently push it under 4.5 here.
        var onPressed = Wcag.ContrastRatio(Hex(set.OnAccentPressed), Hex(set.Pressed));
        Assert.True(onPressed >= 4.5, $"{presetId}/{accentKey}: OnAccentPressed on AccentPressed = {onPressed:F2}:1 (CON-1).");

        // AccentBorder is a focus/checked outline drawn on the dark surfaces: UI-component 3.0:1.
        var borderOnBase = Wcag.ContrastRatio(Hex(set.Border), preset.Palette.SurfaceBase);
        Assert.True(borderOnBase >= 3.0, $"{presetId}/{accentKey}: AccentBorder on SurfaceBase = {borderOnBase:F2}:1.");
        var borderOnRaised = Wcag.ContrastRatio(Hex(set.Border), preset.Palette.SurfaceRaised);
        Assert.True(borderOnRaised >= 3.0, $"{presetId}/{accentKey}: AccentBorder on SurfaceRaised = {borderOnRaised:F2}:1.");
    }

    // --- TG-3: density + elevation exact-value gates (docs/Theme_Preset_Differences.md).
    // Like the palette/radii literals above, these pin the canonical values
    // target tables as HARDCODED literals, independent of the catalog. TG-3: a <= ordering gate is NOT
    // enough — it passes when all three presets collapse to the identical "Safe fallback" column, the
    // exact "Sharp compact / Soft Glass airy" regression the density pass exists to prevent — and
    // strict < is wrong because several axes legitimately tie (ScrollbarThickness 8/10/10,
    // BorderThicknessDefault 1/1/1, several padding components). So: exact literals per preset PLUS a
    // strict-distinctness check on ONLY the axes the spec actually diverges. ---

    private static void AssertDensityMatchesSpec(
        string id, double controlHeight, double iconButtonSize, double scrollbarThickness,
        Thickness buttonPadding, Thickness inputPadding, Thickness menuItemPadding,
        Thickness presetChipPadding, Thickness toolTipPadding, Thickness borderThicknessDefault)
    {
        var d = ThemeCatalog.PresetFor(id).Density;
        Assert.Equal(controlHeight, d.ControlHeight);
        Assert.Equal(iconButtonSize, d.IconButtonSize);
        Assert.Equal(scrollbarThickness, d.ScrollbarThickness);
        Assert.Equal(buttonPadding, d.ButtonPadding);
        Assert.Equal(inputPadding, d.InputPadding);
        Assert.Equal(menuItemPadding, d.MenuItemPadding);
        Assert.Equal(presetChipPadding, d.PresetChipPadding);
        Assert.Equal(toolTipPadding, d.ToolTipPadding);
        Assert.Equal(borderThicknessDefault, d.BorderThicknessDefault);
    }

    [Fact]
    public void Sharp_dark_density_matches_the_v2_spec_literals() => AssertDensityMatchesSpec(
        "sharp-dark", controlHeight: 30, iconButtonSize: 30, scrollbarThickness: 8,
        buttonPadding: new Thickness(10, 5, 10, 5), inputPadding: new Thickness(8, 0, 8, 0),
        menuItemPadding: new Thickness(8, 5, 8, 5), presetChipPadding: new Thickness(8, 0, 8, 0),
        toolTipPadding: new Thickness(7, 4, 7, 4), borderThicknessDefault: new Thickness(1));

    [Fact]
    public void Minimal_density_matches_the_v2_spec_literals() => AssertDensityMatchesSpec(
        "minimal", controlHeight: 34, iconButtonSize: 32, scrollbarThickness: 10,
        buttonPadding: new Thickness(12, 6, 12, 6), inputPadding: new Thickness(10, 0, 10, 0),
        menuItemPadding: new Thickness(10, 6, 10, 6), presetChipPadding: new Thickness(10, 0, 10, 0),
        toolTipPadding: new Thickness(8, 5, 8, 5), borderThicknessDefault: new Thickness(1));

    [Fact]
    public void Soft_glass_density_matches_the_v2_spec_literals() => AssertDensityMatchesSpec(
        "soft-glass", controlHeight: 38, iconButtonSize: 36, scrollbarThickness: 10,
        buttonPadding: new Thickness(16, 9, 16, 9), inputPadding: new Thickness(14, 2, 14, 2),
        menuItemPadding: new Thickness(14, 9, 14, 9), presetChipPadding: new Thickness(14, 0, 14, 0),
        toolTipPadding: new Thickness(10, 7, 10, 7), borderThicknessDefault: new Thickness(1));

    [Fact]
    public void Density_diverges_on_the_axes_that_must_and_ties_the_uniform_axes()
    {
        var sharp = ThemeCatalog.PresetFor("sharp-dark").Density;
        var minimal = ThemeCatalog.PresetFor("minimal").Density;
        var soft = ThemeCatalog.PresetFor("soft-glass").Density;

        // The "compact -> airy" axes increase STRICTLY (Sharp compact, Soft Glass airy). A <= gate
        // would pass on a collapse to one shared value, so assert strict < on the axes that diverge.
        Assert.True(sharp.ControlHeight < minimal.ControlHeight && minimal.ControlHeight < soft.ControlHeight,
            $"ControlHeight not strictly increasing: {sharp.ControlHeight}/{minimal.ControlHeight}/{soft.ControlHeight}.");
        Assert.True(sharp.IconButtonSize < minimal.IconButtonSize && minimal.IconButtonSize < soft.IconButtonSize,
            $"IconButtonSize not strictly increasing: {sharp.IconButtonSize}/{minimal.IconButtonSize}/{soft.IconButtonSize}.");
        // Horizontal button padding (the most visible control) opens up Sharp < Minimal < Soft Glass.
        Assert.True(sharp.ButtonPadding.Left < minimal.ButtonPadding.Left && minimal.ButtonPadding.Left < soft.ButtonPadding.Left,
            $"ButtonPadding horizontal not strictly increasing: {sharp.ButtonPadding.Left}/{minimal.ButtonPadding.Left}/{soft.ButtonPadding.Left}.");

        // Scrollbar thickens off Sharp but Minimal/Soft Glass intentionally TIE (8/10/10): assert that
        // exact shape, never an ordering a collapse could satisfy.
        Assert.True(sharp.ScrollbarThickness < minimal.ScrollbarThickness, "Scrollbar must thicken off Sharp.");
        Assert.Equal(minimal.ScrollbarThickness, soft.ScrollbarThickness);

        // BorderThicknessDefault is a uniform 1 across all three this pass: border weight is not a v2
        // differentiation axis until pixel-snapping/layout-rounding risk has its own gate.
        Assert.Equal(new Thickness(1), sharp.BorderThicknessDefault);
        Assert.Equal(sharp.BorderThicknessDefault, minimal.BorderThicknessDefault);
        Assert.Equal(minimal.BorderThicknessDefault, soft.BorderThicknessDefault);
    }

    [Fact]
    public void Sharp_dark_has_no_inner_elevation()
    {
        // Sharp is the flat utility shell: no inner popup/panel shadow at all. The applier writes a
        // literal null Effect, never a no-op DropShadowEffect (which would still cost per-frame raster).
        Assert.Null(ThemeCatalog.PresetFor("sharp-dark").Elevation);
    }

    [Fact]
    public void Minimal_elevation_matches_the_v2_spec_literals()
    {
        var e = ThemeCatalog.PresetFor("minimal").Elevation;
        Assert.NotNull(e);
        Assert.Equal(8, e!.PopupBlurRadius);
        Assert.Equal(1, e.PopupShadowDepth);
        Assert.Equal(0.22, e.PopupOpacity);
        Assert.Equal(6, e.PanelBlurRadius);
        Assert.Equal(1, e.PanelShadowDepth);
        Assert.Equal(0.16, e.PanelOpacity);
    }

    [Fact]
    public void Soft_glass_elevation_matches_the_v2_spec_literals()
    {
        var e = ThemeCatalog.PresetFor("soft-glass").Elevation;
        Assert.NotNull(e);
        Assert.Equal(16, e!.PopupBlurRadius);
        Assert.Equal(2, e.PopupShadowDepth);
        Assert.Equal(0.34, e.PopupOpacity);
        Assert.Equal(12, e.PanelBlurRadius);
        Assert.Equal(2, e.PanelShadowDepth);
        Assert.Equal(0.26, e.PanelOpacity);
    }

    [Fact]
    public void Inner_elevation_strengthens_from_minimal_to_soft_glass()
    {
        // Sharp has none; Soft Glass is the airy overlay shell, so every elevation axis is at least as
        // strong as Minimal's and the blur (the most visible axis) is strictly stronger.
        var minimal = ThemeCatalog.PresetFor("minimal").Elevation!;
        var soft = ThemeCatalog.PresetFor("soft-glass").Elevation!;
        Assert.True(soft.PopupBlurRadius > minimal.PopupBlurRadius, "Soft Glass popup blur must exceed Minimal.");
        Assert.True(soft.PanelBlurRadius > minimal.PanelBlurRadius, "Soft Glass panel blur must exceed Minimal.");
        Assert.True(soft.PopupOpacity > minimal.PopupOpacity && soft.PanelOpacity > minimal.PanelOpacity,
            "Soft Glass shadow opacity must exceed Minimal.");
    }

    // --- review 2026-11-29 (M-10 / M-11, §3.2): the destructive fill's label is chosen for the fill ---

    [Fact]
    public void Danger_fill_carries_an_AA_readable_label_in_every_preset()
    {
        // White on the shipped reds is only 3.43–3.58:1. The label must be picked for the Danger
        // fill itself, the way accent-button labels are picked per state.
        foreach (var preset in ThemeCatalog.Presets)
        {
            var danger = ThemeColors.ParseColor(preset.Palette.Danger);
            var label = ThemeColors.EnsureReadableForeground(danger);
            var ratio = ThemeColors.ContrastRatio(label, danger);
            Assert.True(ratio >= 4.5,
                $"{preset.Id}: label on Danger ({preset.Palette.Danger}) is only {ratio:F2}:1.");
        }
    }
}
