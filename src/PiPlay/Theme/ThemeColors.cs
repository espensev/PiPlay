using System.Globalization;
using System.Windows.Media;

namespace PiPlay.Theme;

/// <summary>
/// Pure color helpers for the theme resource layer. Turns a normalized accent hex
/// (<see cref="ThemeCatalog.NormalizeAccentColor"/>) into WPF brushes/colors and derives the lighter
/// hover variant. No WPF dispatcher affinity: <see cref="Color"/> is a struct and the math is
/// thread-agnostic; only <see cref="Brush"/> allocates a Freezable (frozen before return so it is
/// safe to share across the source window and popout).
/// </summary>
public static class ThemeColors
{
    private const double MinimumPressedStateContrast = 1.10;

    /// <summary>
    /// The title-bar wash at accent intensity 0 — a contrast ratio of 1.0 against <c>SurfaceBase</c> is
    /// the surface itself, i.e. no wash at all. Intensity 0 means OFF, not "a bit less".
    /// </summary>
    internal const double ShellTintContrastFloor = 1.00;

    /// <summary>The title-bar wash at accent intensity 50, where the upper half of the dial starts.</summary>
    internal const double ShellTintContrastMidpoint = 1.45;

    // The washes at intensity 100 (docs/Theme_Preset_Differences.md), as contrast ratios: a ratio is the same strength
    // for every accent, where a fixed mix would leave blue dark and yellow glaring. Above these a wash stops being a
    // tint and becomes a saturated banner, which re-adds the heavy "framed" look the borderless shell exists to
    // remove — so they are hard ceilings, pinned by the tests.
    internal const double ShellTintContrastCeiling = 2.10;
    /// <summary>The other surfaces end where the start of the title bar is at 50. That is no lighter than any theme's
    /// SurfaceHover, so what is readable there is readable here.</summary>
    internal const double ShellBaseContrastCeiling = ShellTintContrastMidpoint;
    /// <summary>A hovered button stays lighter than the start of the title bar.</summary>
    internal const double ShellHoverContrastCeiling = 2.35;
    internal const double ShellEdgeContrastCeiling = 2.00;
    internal const double BackgroundWashContrastCeiling = 1.40;
    internal const double PopoutHudTintContrastCeiling = 1.60;
    internal const double PopoutHudContrastCeiling = 1.20;

    // How colorful a wash may get: its strongest channel minus its weakest. Pure red would paint the title bar
    // #970609 otherwise.
    internal const int ShellTintSpreadLimit = 84;
    internal const int SurfaceSpreadLimit = 56;
    internal const int ShellEdgeSpreadLimit = 120;

    /// <summary>Parse a <c>#RRGGBB</c> hex (the normalized accent form) into an opaque color.</summary>
    public static Color ParseColor(string? hex)
    {
        var value = ThemeCatalog.NormalizeAccentColor(hex)[1..];   // normalize guarantees 6 upper-hex
        var r = byte.Parse(value.AsSpan(0, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture);
        var g = byte.Parse(value.AsSpan(2, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture);
        var b = byte.Parse(value.AsSpan(4, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture);
        return Color.FromRgb(r, g, b);
    }

    /// <summary>A frozen exact-color brush for picker swatches and other raw-color previews.</summary>
    public static SolidColorBrush Brush(string? hex)
    {
        var brush = new SolidColorBrush(ParseColor(hex));
        brush.Freeze();
        return brush;
    }

    /// <summary>
    /// A frozen presentation brush that preserves <paramref name="hex"/> when it is already visible
    /// against <paramref name="adjacent"/>, otherwise applying the minimum contrast correction.
    /// Stored/picker colors continue to use <see cref="Brush"/> and remain exact.
    /// </summary>
    public static SolidColorBrush ContrastBrush(string? hex, Color adjacent, double minimumRatio = 3.0)
    {
        var brush = new SolidColorBrush(EnsureContrast(ParseColor(hex), adjacent, minimumRatio));
        brush.Freeze();
        return brush;
    }

    private static byte Mix(byte from, byte to, double t) =>
        (byte)Math.Round(from + (to - from) * t);

    /// <summary>Blend two colors channel-wise by <paramref name="amount"/> (0..1, clamped).</summary>
    public static Color Mix(Color from, Color to, double amount)
    {
        var t = Math.Clamp(amount, 0.0, 1.0);
        return Color.FromRgb(Mix(from.R, to.R, t), Mix(from.G, to.G, t), Mix(from.B, to.B, t));
    }

    /// <summary>The same RGB at a new alpha — for the subtle/glow accent overlay tokens.</summary>
    public static Color WithAlpha(Color color, byte alpha) =>
        Color.FromArgb(alpha, color.R, color.G, color.B);

    /// <summary>
    /// WCAG 2.x relative-luminance contrast ratio between two opaque colors. Deliberately the SAME
    /// formula as the test oracle (<c>tests/PiPlay.Tests/Infrastructure/Wcag.cs</c>) so the runtime
    /// foreground choice agrees with the contrast gates that police it.
    /// </summary>
    public static double ContrastRatio(Color a, Color b)
    {
        var (la, lb) = (RelativeLuminance(a), RelativeLuminance(b));
        var (hi, lo) = la >= lb ? (la, lb) : (lb, la);
        return (hi + 0.05) / (lo + 0.05);
    }

    /// <summary>
    /// Preserve <paramref name="color"/> byte-for-byte when it already meets the requested contrast.
    /// Otherwise binary-search the smallest mix toward whichever black/white pole contrasts better
    /// with <paramref name="adjacent"/>. This is a presentation transform only; callers persist the
    /// original normalized RGB value.
    /// </summary>
    public static Color EnsureContrast(Color color, Color adjacent, double minimumRatio = 3.0)
    {
        var minimum = Math.Max(1.0, minimumRatio);
        if (ContrastRatio(color, adjacent) >= minimum) return color;

        var pole = ContrastRatio(Colors.White, adjacent) >= ContrastRatio(Colors.Black, adjacent)
            ? Colors.White
            : Colors.Black;
        if (ContrastRatio(pole, adjacent) < minimum) return pole;

        return MixTowardContrast(color, pole, adjacent, minimum);
    }

    /// <summary>
    /// Return the smallest mix from <paramref name="from"/> toward <paramref name="toward"/> that
    /// reaches <paramref name="minimumRatio"/> against <paramref name="adjacent"/>.
    /// </summary>
    public static Color MixTowardContrast(
        Color from, Color toward, Color adjacent, double minimumRatio)
    {
        var minimum = Math.Max(1.0, minimumRatio);
        if (ContrastRatio(from, adjacent) >= minimum) return from;
        if (ContrastRatio(toward, adjacent) < minimum) return toward;

        var low = 0.0;
        var high = 1.0;
        for (var i = 0; i < 24; i++)
        {
            var mid = (low + high) / 2.0;
            if (ContrastRatio(Mix(from, toward, mid), adjacent) >= minimum)
                high = mid;
            else
                low = mid;
        }

        return Mix(from, toward, high);
    }

    /// <summary>
    /// <paramref name="from"/> tinted with <paramref name="accent"/> until it has <paramref name="ratio"/> against
    /// <paramref name="adjacent"/>. A tint more colorful than <paramref name="spreadLimit"/> takes on grey instead.
    /// </summary>
    private static Color Wash(Color from, Color accent, Color adjacent, double ratio, int spreadLimit)
    {
        var tint = MixTowardContrast(from, accent, adjacent, ratio);
        var spread = Spread(tint);
        if (spread <= spreadLimit) return tint;

        var asBright = MixTowardContrast(Colors.Black, Colors.White, Colors.Black, ContrastRatio(tint, Colors.Black));
        var calmer = Mix(tint, asBright, 1.0 - (double)spreadLimit / spread);
        return MixTowardContrast(calmer, Colors.White, adjacent, ratio);   // the grey takes a little brightness away
    }

    /// <summary>How colorful: the strongest channel minus the weakest.</summary>
    internal static int Spread(Color c) => Math.Max(c.R, Math.Max(c.G, c.B)) - Math.Min(c.R, Math.Min(c.G, c.B));

    private static double RelativeLuminance(Color c) =>
        0.2126 * Channel(c.R) + 0.7152 * Channel(c.G) + 0.0722 * Channel(c.B);

    private static double Channel(byte v)
    {
        var s = v / 255.0;
        return s <= 0.03928 ? s / 12.92 : Math.Pow((s + 0.055) / 1.055, 2.4);
    }

    /// <summary>The dark button-text foreground used on light accents.</summary>
    private static readonly Color DarkForeground = Color.FromRgb(0x06, 0x14, 0x1A);

    /// <summary>
    /// Pick the best dark/white foreground for <paramref name="accent"/>. Most colors clear WCAG AA
    /// with one of these; mid-tone colors can fall in the mathematical dead zone, where neither does.
    /// In that case return the higher-contrast candidate instead of rejecting the user's color.
    /// </summary>
    public static Color PickReadableForeground(Color accent)
    {
        var darkContrast = ContrastRatio(DarkForeground, accent);
        var whiteContrast = ContrastRatio(Colors.White, accent);
        return darkContrast >= whiteContrast ? DarkForeground : Colors.White;
    }

    /// <summary>
    /// The text-grade foreground pick: the theme's preferred dark/white
    /// candidate when it already clears WCAG AA 4.5:1 on <paramref name="fill"/>, otherwise the
    /// better black/white pole. Every fill has one pole at >= ~4.58:1, so unlike
    /// <see cref="PickReadableForeground"/> this always reaches 4.5:1 — mid-tone dead-zone fills
    /// trade the branded near-black for pure black/white rather than shipping an unreadable label.
    /// </summary>
    public static Color EnsureReadableForeground(Color fill)
    {
        var preferred = PickReadableForeground(fill);
        if (ContrastRatio(preferred, fill) >= 4.5) return preferred;

        return ContrastRatio(Colors.Black, fill) >= ContrastRatio(Colors.White, fill)
            ? Colors.Black
            : Colors.White;
    }

    /// <summary>
    /// SRGB "source over" compositing, as WPF renders an alpha brush over an opaque backdrop —
    /// the math behind what an <c>AccentSubtle</c> chip actually looks like on its surface.
    /// </summary>
    public static Color CompositeOver(Color source, Color backdrop)
    {
        var a = source.A / 255.0;
        return Color.FromRgb(
            Mix(backdrop.R, source.R, a),
            Mix(backdrop.G, source.G, a),
            Mix(backdrop.B, source.B, a));
    }

    /// <summary>The accent derivation profile for a theme id.</summary>
    public static ThemeAccentProfile AccentProfileFor(string? themeId) =>
        ThemeCatalog.NormalizeThemeId(themeId) switch
        {
            "minimal"    => new ThemeAccentProfile(0.22, 0.14, 0.50, 0.12, 0x26, 0x40),
            "soft-glass" => new ThemeAccentProfile(0.30, 0.12, 0.40, 0.16, 0x33, 0x66),
            _            => new ThemeAccentProfile(0.18, 0.16, 0.58, 0.10, 0x22, 0x33),   // sharp-dark / default
        };

    /// <summary>Accent mixed into the background room tones (docs/Theme_Preset_Differences.md): the letterbox at 100,
    /// the window background at 50.</summary>
    private const double LetterboxMixCeiling = 0.06;
    private const double BackgroundWashMixMidpoint = 0.02;

    /// <summary>The Popout's top bar without an accent: SurfaceBase, darkened.</summary>
    private const double PopoutHudSurfaceMix = 0.35;

    /// <summary>
    /// Derive the accent state tokens for one base accent under a theme (the derivation
    /// algorithm). Each theme reads the same base accent differently via its
    /// <see cref="ThemeAccentProfile"/> and its own raised surface.
    /// </summary>
    public static DerivedAccentSet DeriveAccentSet(
        string? baseAccent, ThemePreset preset, int? accentIntensity = null)
    {
        var profile = AccentProfileFor(preset.Id);
        var requested = ParseColor(baseAccent);
        var surfaceBase = ParseColor(preset.Palette.SurfaceBase);
        var surfaceRaised = ParseColor(preset.Palette.SurfaceRaised);
        var surfaceHover = ParseColor(preset.Palette.SurfaceHover);
        // How far the accent reaches into the chrome (user-set). The lower half of the dial fades the glyphs in
        // and washes the start of the title bar; default 50 reproduces v0.9.0 exactly. ReachFurther is the upper half.
        var intensity = ThemeCatalog.NormalizeAccentIntensity(accentIntensity);
        var reach = intensity / 100.0;
        var lower = Math.Min(reach * 2.0, 1.0);
        // Spec 5: arbitrary stored colors remain exact, while the presentation
        // token clears the 3:1 non-text contrast floor on the lightest shipped dark interaction surface.
        var primary = EnsureContrast(requested, surfaceHover);

        var hover = Mix(primary, Colors.White, profile.HoverWhiteMix);
        var darkerPressed = EnsureContrast(
            Mix(primary, Colors.Black, profile.PressedBlackMix), surfaceHover);
        // Very dark stored colors are lifted to the minimum 3:1 presentation floor. Darkening that
        // boundary color and correcting it back to 3:1 can land on the same RGB as Primary, erasing
        // the pressed state. Keep the normal darker recipe whenever it remains visible; only that
        // collapsed edge case takes the smallest lighter step that clears a 1.10:1 state delta.
        var pressed = ContrastRatio(primary, darkerPressed) >= MinimumPressedStateContrast
            ? darkerPressed
            : MixTowardContrast(primary, Colors.White, primary, MinimumPressedStateContrast);
        var muted = Mix(primary, surfaceRaised, profile.MutedSurfaceMix);
        var border = Mix(primary, Colors.White, profile.BorderWhiteMix);
        var subtle = WithAlpha(primary, profile.SubtleAlpha);
        // A selected card writes secondary text on this tint over these two surfaces, so a pale
        // color gets a thinner one.
        var secondaryText = ParseColor(preset.Palette.TextSecondary);
        Color[] underSecondaryText = [ParseColor(preset.Palette.AppBackground), surfaceBase];
        while (subtle.A > 0
               && underSecondaryText.Any(s => ContrastRatio(secondaryText, CompositeOver(subtle, s)) < 4.5))
            subtle = WithAlpha(primary, (byte)(subtle.A - 1));
        var glow = WithAlpha(primary, profile.GlowAlpha);
        // Decorative shell tint: visibly carries the accent into the title bar without becoming a
        // hard line, full fill, or another control boundary. The user's intensity dial scales it from
        // "no wash at all".
        var shellTarget = ShellTintContrastFloor
                          + (ShellTintContrastMidpoint - ShellTintContrastFloor) * lower;
        var shellTint = MixTowardContrast(surfaceBase, primary, surfaceBase, shellTarget);

        // Toolbar chrome glyphs: neutral text at intensity 0, the full accent by 50.
        // The glyphs sit on the title-bar gradient whose lightest point is the tint
        // itself (the gradient start), so the 3:1 floor is checked against the TINT, not SurfaceHover —
        // checking the wrong surface let Steel blue, Crimson and Steel fall to ~2.4:1 at full reach
        // Re-run EnsureContrast on the BLEND because a midpoint between two
        // individually legible colors is not automatically legible.
        var chromeGlyph = EnsureContrast(
            Mix(ParseColor(preset.Palette.TextPrimary), primary, lower), shellTint);

        var onAccent = EnsureReadableForeground(primary);
        // Each button state paints its own fill, so each state gets its own AA-grade label: the
        // hovered fill is lighter than the resting one and the resting label does not survive the
        // trip. The pressed flip stays for dim accents.
        var onAccentHover = EnsureReadableForeground(hover);
        var onAccentPressed = EnsureReadableForeground(pressed);

        // Background room tones (docs/Theme_Preset_Differences.md): the dial also reaches the letterbox framing
        // the video and the window background, as faint tints — 0 keeps them accent-free (pure
        // black / the flat palette background). The letterbox stays a tone, never a color, up to 100.
        var appBackground = ParseColor(preset.Palette.AppBackground);
        var letterbox = Mix(Colors.Black, primary, LetterboxMixCeiling * reach);
        var backgroundWash = Mix(appBackground, primary, BackgroundWashMixMidpoint * lower);

        // Text-safe accent: AccentPrimary as SMALL text needs 4.5:1, not the
        // 3:1 presentation floor, and it is painted on several surfaces — the title tint ("• Pinned"),
        // the subtle-washed chip/badge backgrounds, and raised surfaces. Lift the requested
        // accent until it clears AA on every one of them; the fill tokens above stay untouched.
        var accentText = requested;
        accentText = EnsureContrast(accentText, shellTint, 4.5);
        accentText = EnsureContrast(accentText, CompositeOver(subtle, surfaceBase), 4.5);
        accentText = EnsureContrast(accentText, CompositeOver(subtle, appBackground), 4.5);
        accentText = EnsureContrast(accentText, surfaceRaised, 4.5);
        // The active-profile popout edge: the Border tone alpha-scaled by the dial, so 0 keeps the
        // popout chrome-free and 100 draws the full identity line.
        var popoutEdge = WithAlpha(border, (byte)Math.Round(0xFF * reach));

        // Up to 50 all that the upper half reaches is the theme's own.
        var hud = Mix(Colors.Black, surfaceBase, PopoutHudSurfaceMix);
        var set = new DerivedAccentSet(
            primary, hover, pressed, muted, border, subtle, glow, shellTint, chromeGlyph,
            onAccent, onAccentHover, onAccentPressed, accentText, letterbox, backgroundWash, popoutEdge,
            ShellBase: surfaceBase, ShellRaised: surfaceRaised, ShellHover: surfaceHover,
            ShellEdge: ParseColor(preset.Palette.BorderSubtle), ShellText: secondaryText, ShellMark: primary,
            ShellOutline: WithAlpha(surfaceHover, 0), PopoutHudTint: hud, PopoutHudBackground: hud);
        return intensity > 50 ? ReachFurther(set, preset, intensity - 50) : set;
    }

    /// <summary>
    /// The upper half of the dial, on top of the colors at 50: the wash of the title bar deepens and spreads to
    /// PiPlay's other surfaces and lines. Each color goes in a straight line from where it is at 50 to where it has
    /// to be at 100, over 50 steps. What touches the video is not among them.
    /// </summary>
    private static DerivedAccentSet ReachFurther(DerivedAccentSet at50, ThemePreset preset, int step)
    {
        var accent = at50.Primary;
        var surfaceBase = at50.ShellBase;

        // The washes at 100. Some loud accents are past the limit at 50 already; they get no louder.
        var tint = Wash(at50.ShellTint, accent, surfaceBase, ShellTintContrastCeiling,
            Math.Max(ShellTintSpreadLimit, Spread(at50.ShellTint)));
        // The main button begins before the title bar's gradient has ended. With 3.25:1 on its end the fill has 3:1 there.
        var room = Math.Min(ContrastRatio(accent, surfaceBase), ContrastRatio(at50.Pressed, surfaceBase)) / 3.25;
        var surface = Wash(surfaceBase, accent, surfaceBase, Math.Min(ShellBaseContrastCeiling, room), SurfaceSpreadLimit);
        var hover = Wash(at50.ShellHover, accent, surfaceBase, ShellHoverContrastCeiling, ShellTintSpreadLimit);
        var edge = Wash(at50.ShellEdge, accent, surface, ShellEdgeContrastCeiling, ShellEdgeSpreadLimit);
        var frame = Wash(at50.BackgroundWash, accent, ParseColor(preset.Palette.AppBackground),
            BackgroundWashContrastCeiling, SurfaceSpreadLimit);
        var hud = at50.PopoutHudBackground;
        var hudTint = Wash(hud, accent, hud, PopoutHudTintContrastCeiling, SurfaceSpreadLimit);
        var hudEnd = Wash(hud, accent, hud, PopoutHudContrastCeiling, SurfaceSpreadLimit);
        // Fields and buttons: a shade of the surface they stand on, as dark as that is without the accent. At 50 they
        // are lighter than it, so on the way there their fill passes its brightness, near 60. ShellOutline keeps their
        // shape there.
        var field = MixTowardContrast(surface, Colors.Black, surface, ShellBaseContrastCeiling);

        static Color At(double step, Color from, Color to) => Mix(from, to, step / 50.0);

        // What is drawn on the washes gets only as light as it has to be at 100, and goes ahead of them.
        static Func<int, Color> Mark(Color mark, Color wash, double ratio)
        {
            var end = EnsureContrast(mark, wash, ratio);
            return s => At(1.5 * s, mark, end);
        }
        var glyph = Mark(at50.ChromeGlyph, hover, 3.0);
        var border = Mark(at50.Border, hover, 3.0);
        var accentText = Mark(at50.AccentText, tint, 4.5);
        var shellText = Mark(at50.ShellText, hover, 4.5);

        // It can lag behind all the same: the first light that pure red takes on hardly counts. Its wash then waits
        // at an earlier step, and catches up by two at a time.
        Color Waiting(Color from, Color to, params (Func<int, Color> Mark, double Ratio)[] on)
        {
            var at = 0;
            for (var s = 1; s <= step; s++)
            {
                var next = Math.Min(at + 2, s);
                while (next > at && on.Any(o => ContrastRatio(o.Mark(s), At(next, from, to)) < o.Ratio)) next--;
                at = next;
            }
            return At(at, from, to);
        }

        var hovered = Waiting(at50.ShellHover, hover, (glyph, 3.0), (border, 3.0), (shellText, 4.5));
        return at50 with
        {
            ShellTint = Waiting(at50.ShellTint, tint, (glyph, 3.0), (accentText, 4.5), (shellText, 4.5)),
            ShellBase = At(step, surfaceBase, surface),
            ShellRaised = At(step, at50.ShellRaised, field),
            ShellHover = hovered,
            // Never lighter than the hover fill, because every focus mark has 3:1 on that. What the hover fill loses of
            // a channel on its way to 100, the line never gets, or it would turn back. It fades in as fast as it can
            // without a jump.
            ShellOutline = WithAlpha(Color.FromRgb(Math.Min(hovered.R, hover.R), Math.Min(hovered.G, hover.G),
                Math.Min(hovered.B, hover.B)), (byte)Math.Min(14 * step, 0xFF)),
            ShellEdge = At(step, at50.ShellEdge, edge),
            BackgroundWash = At(step, at50.BackgroundWash, frame),
            PopoutHudTint = At(step, hud, hudTint),
            PopoutHudBackground = At(step, hud, hudEnd),
            ChromeGlyph = glyph(step),
            ShellMark = glyph(step),
            Border = border(step),
            AccentText = accentText(step),
            ShellText = shellText(step),
        };
    }
}

/// <summary>
/// Per-theme recipe for turning one base accent into the derived accent state tokens (the derivation algorithm). The same base accent reads differently per theme because each
/// preset mixes it toward white/black/its own raised surface by different amounts.
/// </summary>
public sealed record ThemeAccentProfile(
    double HoverWhiteMix,
    double PressedBlackMix,
    double MutedSurfaceMix,
    double BorderWhiteMix,
    byte SubtleAlpha,
    byte GlowAlpha);

/// <summary>
/// The derived accent state colors for one (base accent x theme) pairing. A pure value set — the
/// spec forbids persisting derived colors; the applier turns these into frozen brushes at apply time.
/// </summary>
public sealed record DerivedAccentSet(
    Color Primary,
    Color Hover,
    Color Pressed,
    Color Muted,
    Color Border,
    Color Subtle,
    Color Glow,
    Color ShellTint,
    /// <summary>Toolbar glyph color: ordinary text at accent intensity 0, the full accent from 50 up.</summary>
    Color ChromeGlyph,
    Color OnAccent,
    /// <summary>Hovered accent-button label: picked for the lighter hover fill.</summary>
    Color OnAccentHover,
    Color OnAccentPressed,
    /// <summary>Text-safe accent for small text (the "• Pinned" hint, chip and badge labels): the requested
    /// accent lifted to WCAG AA 4.5:1 on every surface it is painted on.</summary>
    Color AccentText,
    /// <summary>Near-black room tint framing the video (docs/Theme_Preset_Differences.md); pure black at intensity 0.</summary>
    Color Letterbox,
    /// <summary>The window background and the frame it leaves around the browser: washed faintly toward the accent up
    /// to 50, plainly at 100; the flat palette value at intensity 0.</summary>
    Color BackgroundWash,
    /// <summary>The popout's 1px identity edge: Border alpha-scaled by the dial; transparent at 0. It touches the
    /// video, so it keeps the Border tone of 50 above that.</summary>
    Color PopoutEdge,
    /// <summary>SurfaceBase as PiPlay's own surfaces wear it: the far end of the title bar, the notice below it, the
    /// card while the video is in the Popout, the head of Settings.</summary>
    Color ShellBase,
    /// <summary>SurfaceRaised for the fields and buttons on those surfaces.</summary>
    Color ShellRaised,
    /// <summary>SurfaceHover for the buttons on those surfaces and on the Popout's top bar.</summary>
    Color ShellHover,
    /// <summary>BorderSubtle for the lines around and below those surfaces.</summary>
    Color ShellEdge,
    /// <summary>TextSecondary on the title bar: 4.5:1 on a hovered button too.</summary>
    Color ShellText,
    /// <summary>AccentPrimary as a rail, an edge or a marked icon: 3:1 on a hovered button too.</summary>
    Color ShellMark,
    /// <summary>A thin line around the fields and buttons on those surfaces: transparent up to 50, whole from 69.</summary>
    Color ShellOutline,
    /// <summary>The start of the Popout's top bar. The same as its end up to intensity 50.</summary>
    Color PopoutHudTint,
    /// <summary>The Popout's top bar where its buttons stand.</summary>
    Color PopoutHudBackground);
