using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;
using System.Windows.Media;
using PiPlay.Theme;

namespace PiPlay.Tests.Theme;

/// <summary>
/// The accent intensity dial (docs/Theme_Preset_Differences.md). Up to 50 every color is frozen; above
/// it the accent reaches further.
/// </summary>
[Trait(TestCategories.Key, TestCategories.Logic)]
public class AccentIntensityTests
{
    /// <summary>The offered accents, then custom ones at the ends of what can be picked.</summary>
    private static readonly string[] Accents =
    [
        .. ThemeCatalog.AccentOptions.Select(o => o.HexColor),
        "#FFFFFF", "#F2F4F7", "#000000", "#0B0E11", "#FF0000", "#00FF00", "#0000FF", "#FFFF00",
        "#A78BFA", "#808080", "#8B0000",
    ];

    private static string Hex(Color c) => $"{c.A:X2}{c.R:X2}{c.G:X2}{c.B:X2}";

    // Every token there was when the lower half was frozen, by name: a token added later does not
    // belong in the hash.
    private static Color[] FrozenTokens(DerivedAccentSet s) =>
    [
        s.Primary, s.Hover, s.Pressed, s.Muted, s.Border, s.Subtle, s.Glow, s.ShellTint, s.ChromeGlyph,
        s.OnAccent, s.OnAccentHover, s.OnAccentPressed, s.AccentText, s.Letterbox, s.BackgroundWash, s.PopoutEdge,
    ];

    /// <summary>
    /// One theme and accent on a line: a hash over every token at every step from 0 to 50, then the
    /// tokens that the dial moves, at 50, to read when a hash differs.
    /// </summary>
    private static string LowerHalf(string themeId, string accent)
    {
        var preset = ThemeCatalog.PresetFor(themeId);
        var all = new StringBuilder();
        for (var intensity = 0; intensity <= 50; intensity++)
            all.Append(intensity).Append(':')
                .AppendJoin(',', FrozenTokens(ThemeColors.DeriveAccentSet(accent, preset, intensity)).Select(Hex)).Append(';');
        var hash = Convert.ToHexString(SHA256.HashData(Encoding.ASCII.GetBytes(all.ToString())))[..16];
        var at50 = ThemeColors.DeriveAccentSet(accent, preset, 50);
        return $"{themeId} {accent} {hash} tint={Hex(at50.ShellTint)} glyph={Hex(at50.ChromeGlyph)} "
            + $"text={Hex(at50.AccentText)} letterbox={Hex(at50.Letterbox)} wash={Hex(at50.BackgroundWash)} "
            + $"edge={Hex(at50.PopoutEdge)}";
    }

    [Theory]
    [InlineData("sharp-dark")]
    [InlineData("minimal")]
    [InlineData("soft-glass")]
    public void Up_to_50_every_color_is_what_it_was_before_the_upper_half_grew(string themeId)
    {
        var expected = Frozen.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Where(line => line.StartsWith(themeId + " ", StringComparison.Ordinal));
        Assert.Equal(string.Join('\n', expected), string.Join('\n', Accents.Select(accent => LowerHalf(themeId, accent))));
    }

    [Theory]
    [InlineData("sharp-dark")]
    [InlineData("minimal")]
    [InlineData("soft-glass")]
    public void Up_to_50_all_that_the_upper_half_reaches_is_the_themes_own(string themeId)
    {
        var preset = ThemeCatalog.PresetFor(themeId);
        var p = preset.Palette;
        var bar = ThemeColors.Mix(Colors.Black, ThemeColors.ParseColor(p.SurfaceBase), 0.35);
        var own = new[] { p.SurfaceBase, p.SurfaceRaised, p.SurfaceHover, p.BorderSubtle, p.TextSecondary }
            .Select(ThemeColors.ParseColor).Append(bar).Append(bar).ToArray();

        foreach (var accent in Accents)
            for (var intensity = 0; intensity <= 50; intensity++)
            {
                var s = ThemeColors.DeriveAccentSet(accent, preset, intensity);
                Color[] got =
                    [s.ShellBase, s.ShellRaised, s.ShellHover, s.ShellEdge, s.ShellText, s.PopoutHudTint, s.PopoutHudBackground];
                Assert.Equal(own, got);
                Assert.Equal(s.Primary, s.ShellMark);
                Assert.Equal(0, s.ShellOutline.A);
            }
    }

    /// <summary>
    /// The bars around the video and the 1 px edge of the Popout, at every step from 0 to 100. The hash was taken from
    /// the code before the upper half grew.
    /// </summary>
    [Theory]
    [InlineData("sharp-dark", "D49360F7E9306FA3")]
    [InlineData("minimal", "F35E16B0A0BEACF1")]
    [InlineData("soft-glass", "2BB39ADDC2BB21D4")]
    public void What_touches_the_video_is_what_it_was_at_every_step(string themeId, string before)
    {
        var preset = ThemeCatalog.PresetFor(themeId);
        var all = new StringBuilder();
        foreach (var accent in Accents)
            for (var intensity = 0; intensity <= 100; intensity++)
            {
                var s = ThemeColors.DeriveAccentSet(accent, preset, intensity);
                all.Append(accent).Append(' ').Append(intensity).Append(' ').Append(Hex(s.Letterbox)).Append(' ')
                    .Append(Hex(s.PopoutEdge)).Append(';');
            }
        Assert.Equal(before, Convert.ToHexString(SHA256.HashData(Encoding.ASCII.GetBytes(all.ToString())))[..16]);
    }

    /// <summary>
    /// A grid over the whole color cube, with the accents above and those that come closest to a limit. The latter are
    /// from a sweep of every fourth value of each channel and of every color with a channel at 0 or 255.
    /// </summary>
    private static IEnumerable<string> AnyAccent()
    {
        int[] steps = [0, 51, 102, 153, 204, 255];
        return Accents.Concat(from r in steps from g in steps from b in steps select $"#{r:X2}{g:X2}{b:X2}")
            .Concat(["#F20C92", "#FF0015", "#204000", "#0C1B20", "#204020"]).Distinct();
    }

    private static readonly ConcurrentDictionary<string, List<(string Accent, DerivedAccentSet[] Sets)>> Swept = new();

    /// <summary>The colors of any accent at every step of the upper half. Index 0 is intensity 50.</summary>
    private static List<(string Accent, DerivedAccentSet[] Sets)> UpperHalf(string themeId) => Swept.GetOrAdd(themeId, id =>
    [
        .. AnyAccent().Select(accent => (accent, Enumerable.Range(50, 51)
            .Select(i => ThemeColors.DeriveAccentSet(accent, ThemeCatalog.PresetFor(id), i)).ToArray())),
    ]);

    /// <summary>
    /// How far the gradient of the title bar has come at the end of the address box, at the end of Profiles and at Pin.
    /// 1 is its own end, the notice and the card.
    /// </summary>
    private static readonly double[] Places = [0.63, 0.86, 0.90, 1];

    private static Color Below(DerivedAccentSet s, double place) => ThemeColors.Mix(s.ShellTint, s.ShellBase, place);

    private static Color Line(DerivedAccentSet s, double place) => ThemeColors.CompositeOver(s.ShellOutline, Below(s, place));

    // The line around the fields and buttons fades in, so it counts as it is seen on what is below it. That mix is
    // rounded twice.
    private static readonly (string Name, Func<DerivedAccentSet, Color> Of, int Rounding)[] Tokens =
    [
        .. typeof(DerivedAccentSet).GetProperties()
            .Where(p => p.PropertyType == typeof(Color) && p.Name != nameof(DerivedAccentSet.ShellOutline))
            .Select(p => (p.Name, p.GetMethod!.CreateDelegate<Func<DerivedAccentSet, Color>>(), 0)),
        .. Places.Select(place => ($"line at {place}", (Func<DerivedAccentSet, Color>)(s => Line(s, place)), 1)),
    ];

    private static int[] Channels(Color c) => [c.A, c.R, c.G, c.B];

    private static void None(List<string> failures) =>
        Assert.True(failures.Count == 0, $"{failures.Count}: " + string.Join("; ", failures.Take(12)));

    [Theory]
    [InlineData("sharp-dark")]
    [InlineData("minimal")]
    [InlineData("soft-glass")]
    public void From_50_to_100_no_color_jumps_or_turns_back(string themeId)
    {
        const int most = 5;   // of 255 in one step of the dial
        var failures = new List<string>();
        foreach (var (accent, sets) in UpperHalf(themeId))
            foreach (var (name, of, rounding) in Tokens)
            {
                var way = sets.Select(s => Channels(of(s))).ToArray();
                for (var c = 0; c < 4; c++)
                {
                    var forward = way[^1][c] < way[0][c] ? -1 : 1;
                    var furthest = forward * way[0][c];
                    for (var step = 1; step <= 50; step++)
                    {
                        var moved = Math.Abs(way[step][c] - way[step - 1][c]);
                        if (moved > most) failures.Add($"{accent} {name} jumps by {moved} at {50 + step}");
                        furthest = Math.Max(furthest, forward * way[step][c]);
                        if (furthest - forward * way[step][c] > rounding)
                            failures.Add($"{accent} {name} turns back at {50 + step}");
                    }
                }
            }
        None(failures);
    }

    private static int LargestChannelChange(Color a, Color b) =>
        Math.Max(Math.Abs(a.R - b.R), Math.Max(Math.Abs(a.G - b.G), Math.Abs(a.B - b.B)));

    [Theory]
    [InlineData("sharp-dark")]
    [InlineData("minimal")]
    [InlineData("soft-glass")]
    public void The_upper_half_is_plain_to_see_at_75_and_twice_as_much_at_100(string themeId)
    {
        // Before, at most 24 of 255 moved from 50 to 100 at the start of the title bar, and nothing at its far end.
        (string Name, Func<DerivedAccentSet, Color> Of, int At75, int At100)[] least =
        [
            ("start of the title bar", s => s.ShellTint, 12, 24),
            ("its far end, the notice, the card, the head of Settings", s => s.ShellBase, 14, 27),
            ("frame around the browser", s => s.BackgroundWash, 13, 26),
            ("lines", s => s.ShellEdge, 27, 54),
            ("start of the Popout's bar", s => s.PopoutHudTint, 22, 44),
            ("its far end", s => s.PopoutHudBackground, 11, 22),
        ];
        var failures = new List<string>();
        foreach (var (accent, sets) in UpperHalf(themeId))
            foreach (var (name, of, need75, need100) in least)
            {
                var (to75, to100) = (LargestChannelChange(of(sets[0]), of(sets[25])), LargestChannelChange(of(sets[0]), of(sets[50])));
                if (to75 < need75 || to100 < need100) failures.Add($"{accent} {name}: {to75} at 75, {to100} at 100");
            }
        None(failures);
    }

    /// <summary>How far the gradient of the title bar has come where the main button starts. AccentReachTests measures it.</summary>
    internal const double MainButtonStart = 0.855;

    [Theory]
    [InlineData("sharp-dark")]
    [InlineData("minimal")]
    [InlineData("soft-glass")]
    public void Text_glyphs_edges_and_focus_marks_stay_readable_on_everything_that_is_tinted(string themeId)
    {
        var preset = ThemeCatalog.PresetFor(themeId);
        var text = ThemeColors.ParseColor(preset.Palette.TextPrimary);
        var secondary = ThemeColors.ParseColor(preset.Palette.TextSecondary);
        var themeHover = ThemeColors.ParseColor(preset.Palette.SurfaceHover);
        var amber = ThemeColors.ParseColor("#D69A2E");
        var failures = new List<string>();

        foreach (var (accent, sets) in UpperHalf(themeId))
            for (var intensity = 51; intensity <= 100; intensity++)
            {
                var s = sets[intensity - 50];
                void Need(double ratio, string what, Color on, params Color[] under)
                {
                    foreach (var surface in under)
                        if (ThemeColors.ContrastRatio(on, surface) is var got && got < ratio)
                            failures.Add($"{accent} @{intensity} {what} on {Hex(surface)}: {got:0.00}");
                }

                // The title bar from its start to its end, the notice, the card and the head of Settings.
                Need(4.5, "text", text, s.ShellTint, s.ShellBase, s.ShellRaised, s.ShellHover);
                Need(4.5, "channel tag, placeholder of Profiles", s.ShellText, s.ShellTint, s.ShellBase, s.ShellRaised, s.ShellHover);
                Need(4.5, "secondary text", secondary, s.ShellBase, s.ShellRaised);   // also a disabled Pop out video
                Need(4.5, "accent text", s.AccentText, s.ShellTint, s.ShellBase);
                Need(4.5, "note on the card", amber, s.ShellBase);
                Need(3.0, "toolbar glyph", s.ChromeGlyph, s.ShellTint, s.ShellBase, s.ShellHover);
                Need(3.0, "Pin and Auto, off", secondary, s.ShellTint, s.ShellBase, s.ShellHover);
                Need(3.0, "Pin and Auto, on", s.Primary, s.ShellRaised);
                Need(3.0, "Pin and Auto, on and hovered", s.OnAccentHover, s.Hover);
                Need(3.0, "underline of a tab", s.Primary, s.ShellBase);
                Need(3.0, "main button and its states", ThemeColors.Mix(s.ShellTint, s.ShellBase, MainButtonStart),
                    s.Primary, s.Hover, s.Pressed);
                Need(3.0, "rail and edge of Profiles", s.ShellMark, s.ShellTint, s.ShellBase, s.ShellRaised, s.ShellHover);
                Need(3.0, "rail in its panel", s.Primary, themeHover);
                Need(3.0, "focus mark", s.Border, s.ShellTint, s.ShellBase, s.ShellRaised, s.ShellHover, themeHover);
                Need(3.0, "focus mark, against the line it replaces", s.Border, [.. Places.Select(place => Line(s, place))]);

                // The Popout's bar. Its buttons stand on the end of the gradient and are hovered like those above.
                Need(4.5, "text on the Popout's bar", text, s.PopoutHudTint, s.PopoutHudBackground);
                Need(4.5, "title of the Popout", secondary, s.PopoutHudTint, s.PopoutHudBackground);
                Need(3.0, "rail of the Popout", s.Primary, s.PopoutHudTint);
                var plate = ThemeColors.CompositeOver(s.Subtle, s.PopoutHudBackground);
                Need(3.0, "Popout toggle, on", s.Primary, plate);
                Need(3.0, "Popout focus mark", s.Border, s.PopoutHudBackground, plate);

                // The title bar can be see-through down to the window behind it, which must not be the lighter one.
                if (ThemeColors.ContrastRatio(s.BackgroundWash, Colors.Black) > ThemeColors.ContrastRatio(s.ShellBase, Colors.Black))
                    failures.Add($"{accent} @{intensity} the frame is lighter than the title bar");
            }
        None(failures);
    }

    [Theory]
    [InlineData("sharp-dark")]
    [InlineData("minimal")]
    [InlineData("soft-glass")]
    public void Buttons_and_fields_stand_out_from_the_tint_below_them(string themeId)
    {
        var failures = new List<string>();
        static double Bright(Color c) => ThemeColors.ContrastRatio(c, Colors.Black);
        foreach (var (accent, sets) in UpperHalf(themeId))
        {
            for (var intensity = 50; intensity <= 100; intensity++)
                if (Bright(sets[intensity - 50].ShellHover) < Bright(sets[intensity - 50].ShellTint))
                    failures.Add($"{accent} @{intensity} a hovered button is darker than the title bar");

            // At 50 a field is a little lighter than the bar, at 100 it is darker, so it has to pass its brightness.
            foreach (var (intensity, field, hovered) in new[] { (75, 1.09, 1.01), (100, 1.40, 1.08) })
            {
                var s = sets[intensity - 50];
                if (Bright(s.ShellBase) / Bright(s.ShellRaised) is var dark && dark < field)
                    failures.Add($"{accent} @{intensity} a field is {dark:0.00}:1 against the bar");
                if (Bright(s.ShellHover) / Bright(s.ShellTint) is var light && light < hovered)
                    failures.Add($"{accent} @{intensity} a hovered button is {light:0.00}:1 against the start of the bar");
            }
        }
        None(failures);
    }

    /// <summary>CIE 1976. A difference of 2.3 is the least an eye notices.</summary>
    private static double Difference(Color one, Color other)
    {
        static double[] Lab(Color c)
        {
            static double Linear(byte v) => v / 255.0 is var x && x <= 0.04045 ? x / 12.92 : Math.Pow((v / 255.0 + 0.055) / 1.055, 2.4);
            static double Root(double t) => t > 0.008856 ? Math.Cbrt(t) : 7.787 * t + 16.0 / 116;
            var (r, g, b) = (Linear(c.R), Linear(c.G), Linear(c.B));
            var x = Root((0.4124 * r + 0.3576 * g + 0.1805 * b) / 0.95047);
            var y = Root(0.2126 * r + 0.7152 * g + 0.0722 * b);
            var z = Root((0.0193 * r + 0.1192 * g + 0.9505 * b) / 1.08883);
            return [116 * y, 500 * (x - y), 200 * (y - z)];
        }
        return Math.Sqrt(Lab(one).Zip(Lab(other), (p, q) => (p - q) * (p - q)).Sum());
    }

    /// <summary>
    /// Near 60 the fill of a field or button has the brightness of what it stands on. The line around it, which has
    /// come in by then, keeps its shape.
    /// </summary>
    [Theory]
    [InlineData("sharp-dark")]
    [InlineData("minimal")]
    [InlineData("soft-glass")]
    public void Fields_and_buttons_keep_their_shape_at_every_step(string themeId)
    {
        var failures = new List<string>();
        foreach (var (accent, sets) in UpperHalf(themeId))
            foreach (var place in Places)
            {
                var shape = sets.Select(s => Math.Max(Difference(s.ShellRaised, Below(s, place)),
                    Difference(Line(s, place), Below(s, place)))).ToArray();
                for (var step = 0; step <= 50; step++)
                {
                    // On the title bar some of them can hardly be seen at 50. There it holds from 55.
                    var least = step >= 8 ? 4 : place == 1 || step >= 5 ? 2.3 : 0;
                    if (shape[step] < least) failures.Add($"{accent} @{50 + step} at {place}: {shape[step]:0.0}, needs {least}");
                }
            }
        None(failures);
    }

    [Theory]
    [InlineData("sharp-dark")]
    [InlineData("minimal")]
    [InlineData("soft-glass")]
    public void A_loud_accent_tints_the_window_and_does_not_fill_it(string themeId)
    {
        const double rounding = 0.05;   // of a color to 8 bits
        var preset = ThemeCatalog.PresetFor(themeId);
        var surfaceBase = ThemeColors.ParseColor(preset.Palette.SurfaceBase);
        var bar = ThemeColors.Mix(Colors.Black, surfaceBase, 0.35);
        var failures = new List<string>();
        foreach (var (accent, sets) in UpperHalf(themeId))
            for (var intensity = 51; intensity <= 100; intensity++)
            {
                var s = sets[intensity - 50];
                void AtMost(double limit, double got, string what)
                {
                    if (got > limit) failures.Add($"{accent} @{intensity} {what}: {got:0.00}, limit {limit:0.00}");
                }

                AtMost(2.10 + rounding, ThemeColors.ContrastRatio(s.ShellTint, surfaceBase), "brightness of the title bar");
                AtMost(1.45 + rounding, ThemeColors.ContrastRatio(s.ShellBase, surfaceBase), "brightness of the surfaces");
                AtMost(1.60 + rounding, ThemeColors.ContrastRatio(s.PopoutHudTint, bar), "brightness of the Popout's bar");
                AtMost(1.20 + rounding, ThemeColors.ContrastRatio(s.PopoutHudBackground, bar), "brightness of its end");
                // Some loud accents were above 84 at 50 already. They get no louder; 1 is rounding.
                AtMost(Math.Max(84, ThemeColors.Spread(sets[0].ShellTint)) + 1, ThemeColors.Spread(s.ShellTint), "color of the title bar");
                foreach (var surface in new[] { s.ShellBase, s.BackgroundWash, s.PopoutHudTint, s.PopoutHudBackground })
                    AtMost(56 + 1, ThemeColors.Spread(surface), "color of a surface");
                AtMost(120 + 1, ThemeColors.Spread(s.ShellEdge), "color of a line");
            }
        None(failures);
    }

    private const string Frozen = """
        sharp-dark #2BAED0 7B66FAFFFC2C2A89 tint=FF12343F glyph=FF2BAED0 text=FF2BAED0 letterbox=FF010506 wash=FF06090D edge=8040B6D5
        sharp-dark #3F84C0 97F1E6E1656C786B tint=FF1B3246 glyph=FF3F84C0 text=FF649CCC letterbox=FF020406 wash=FF06090D edge=805290C6
        sharp-dark #4A8FAB 9C76F40C8B00DBAB tint=FF1D323D glyph=FF4A8FAB text=FF639EB6 letterbox=FF020405 wash=FF06090C edge=805C9AB3
        sharp-dark #9E84F0 887691C066D3DB3F tint=FF302C4A glyph=FF9E84F0 text=FF9F86F0 letterbox=FF050407 wash=FF08090E edge=80A890F2
        sharp-dark #2DB57F 8C6C0B8983C2D1BA tint=FF13362C glyph=FF2DB57F text=FF2DB57F letterbox=FF010504 wash=FF060A0B edge=8042BC8C
        sharp-dark #D69A2E 311C4F619991235A tint=FF392E18 glyph=FFD69A2E text=FFD69A2E letterbox=FF060501 wash=FF09090A edge=80DAA443
        sharp-dark #E24A5B DED1B1BD7547C7F8 tint=FF4F2129 glyph=FFE24A5B text=FFE8727F letterbox=FF070203 wash=FF09070B edge=80E55C6B
        sharp-dark #FFFFFF BA7F12D8E0D1AC2A tint=FF2D3033 glyph=FFFFFFFF text=FFFFFFFF letterbox=FF080808 wash=FF0A0B0E edge=80FFFFFF
        sharp-dark #F2F4F7 DF57B8BFF12DF21B tint=FF2D3033 glyph=FFF2F4F7 text=FFF2F4F7 letterbox=FF070707 wash=FF0A0B0E edge=80F3F5F8
        sharp-dark #000000 43D23D9FB5B10B45 tint=FF2D3032 glyph=FF7D7D7D text=FF979797 letterbox=FF040404 wash=FF07080B edge=808A8A8A
        sharp-dark #0B0E11 47C398CEB970CE5C tint=FF2D3033 glyph=FF7B7D7F text=FF959798 letterbox=FF040404 wash=FF07080B edge=80888A8C
        sharp-dark #FF0000 0411171C1E43D78A tint=FF63090C glyph=FFFF0000 text=FFFF6060 letterbox=FF080000 wash=FF0A0609 edge=80FF1A1A
        sharp-dark #00FF00 9393F7F09E377EC4 tint=FF09380F glyph=FF00FF00 text=FF00FF00 letterbox=FF000800 wash=FF050B09 edge=801AFF1A
        sharp-dark #0000FF 96992E10D6BBF0F4 tint=FF282B5B glyph=FF6A6AFF text=FF8A8AFF letterbox=FF030308 wash=FF07080E edge=807979FF
        sharp-dark #FFFF00 2BB32820C46DAD46 tint=FF2F320F glyph=FFFFFF00 text=FFFFFF00 letterbox=FF080800 wash=FF0A0B09 edge=80FFFF1A
        sharp-dark #A78BFA A2226701B7F2F411 tint=FF302C49 glyph=FFA78BFA text=FFA78BFA letterbox=FF050408 wash=FF08090E edge=80B097FA
        sharp-dark #808080 003090AE134BAF01 tint=FF2D3032 glyph=FF808080 text=FF979797 letterbox=FF040404 wash=FF07080B edge=808D8D8D
        sharp-dark #8B0000 F016D6789C668264 tint=FF41292C glyph=FFB96565 text=FFC78585 letterbox=FF060303 wash=FF09080B edge=80C07474
        minimal #2BAED0 561E738512824794 tint=FF1F383B glyph=FF2BAED0 text=FF2BAED0 letterbox=FF010506 wash=FF12110F edge=8044B8D6
        minimal #3F84C0 C719DD4ADD4A89EB tint=FF263644 glyph=FF3F84C0 text=FF6BA1CF letterbox=FF020406 wash=FF13100F edge=805693C8
        minimal #4A8FAB C6C9A35F848AB75F tint=FF28373B glyph=FF4A8FAB text=FF6BA4BB letterbox=FF020405 wash=FF13110E edge=80609CB5
        minimal #9E84F0 D7C0E811283CC1EE tint=FF3A3045 glyph=FF9E84F0 text=FFA48CF1 letterbox=FF050407 wash=FF151010 edge=80AA93F2
        minimal #2DB57F D2E8AEE72D8CF040 tint=FF1F3A29 glyph=FF2DB57F text=FF2DB57F letterbox=FF010504 wash=FF13110D edge=8046BE8E
        minimal #D69A2E 09504F958376D2AA tint=FF433116 glyph=FFD69A2E text=FFD69A2E letterbox=FF060501 wash=FF16110C edge=80DBA647
        minimal #E24A5B 2A8B62D39FAA0D72 tint=FF562526 glyph=FFE24A5B text=FFEA7A86 letterbox=FF070203 wash=FF160F0D edge=80E5606F
        minimal #FFFFFF 95B20437BB34FFBD tint=FF39332F glyph=FFFFFFFF text=FFFFFFFF letterbox=FF080808 wash=FF171310 edge=80FFFFFF
        minimal #F2F4F7 D4C72B4A81027F1D tint=FF383330 glyph=FFF2F4F7 text=FFF2F4F7 letterbox=FF070707 wash=FF161310 edge=80F4F5F8
        minimal #000000 242E94A2CB014BF7 tint=FF383330 glyph=FF808080 text=FF9C9C9C letterbox=FF040404 wash=FF14100D edge=808F8F8F
        minimal #0B0E11 1A56810ACB04507A tint=FF373430 glyph=FF7E8081 text=FF9B9C9D letterbox=FF040404 wash=FF14100D edge=808D8F90
        minimal #FF0000 78C0605CE6632E22 tint=FF6B0E0A glyph=FFFF0000 text=FFFF6D6D letterbox=FF080000 wash=FF170E0B edge=80FF1F1F
        minimal #00FF00 2627953E7DCFC6FF tint=FF173C0D glyph=FF00FF00 text=FF00FF00 letterbox=FF000800 wash=FF12130B edge=801FFF1F
        minimal #0000FF F52342D58673F187 tint=FF332F57 glyph=FF6D6DFF text=FF9090FF letterbox=FF030308 wash=FF141010 edge=807F7FFF
        minimal #FFFF00 40D10C6A28E57093 tint=FF3A350E glyph=FFFFFF00 text=FFFFFF00 letterbox=FF080800 wash=FF17130B edge=80FFFF1F
        minimal #A78BFA BAE72349A471123C tint=FF3A3045 glyph=FFA78BFA text=FFA78BFA letterbox=FF050408 wash=FF151010 edge=80B299FB
        minimal #808080 242E94A2CB014BF7 tint=FF383330 glyph=FF808080 text=FF9C9C9C letterbox=FF040404 wash=FF14100D edge=808F8F8F
        minimal #8B0000 F0983E937A745228 tint=FF492D29 glyph=FFBA6868 text=FFCA8C8C letterbox=FF060303 wash=FF15100D edge=80C27A7A
        soft-glass #2BAED0 F37F57E27D305D1D tint=FF14384B glyph=FF2BAED0 text=FF2BAED0 letterbox=FF010506 wash=FF080F18 edge=804DBBD8
        soft-glass #3F84C0 41D5AAE08E85D65B tint=FF1C3651 glyph=FF3F84C0 text=FF6CA1CF letterbox=FF020406 wash=FF080E17 edge=805E98CA
        soft-glass #4A8FAB B6BF9497B19C4D97 tint=FF1E3749 glyph=FF4A8FAB text=FF6BA4BA letterbox=FF020405 wash=FF080F17 edge=8067A1B8
        soft-glass #9E84F0 CBAC8310675B521A tint=FF303155 glyph=FF9E84F0 text=FFA58DF1 letterbox=FF050407 wash=FF0A0E18 edge=80AE98F2
        soft-glass #2DB57F 91593DC774738382 tint=FF153A39 glyph=FF2DB57F text=FF2DB57F letterbox=FF010504 wash=FF080F16 edge=804FC193
        soft-glass #D69A2E 1D6E40C29FCC880C tint=FF3A3428 glyph=FFD69A2E text=FFD69A2E letterbox=FF060501 wash=FF0B0F15 edge=80DDAA4F
        soft-glass #E24A5B FE8E7DA6D94F4058 tint=FF522737 glyph=FFE24A5B text=FFEA7B87 letterbox=FF070203 wash=FF0B0D15 edge=80E76775
        soft-glass #FFFFFF E84D8E85600B27EF tint=FF2D3542 glyph=FFFFFFFF text=FFFFFFFF letterbox=FF080808 wash=FF0C1119 edge=80FFFFFF
        soft-glass #F2F4F7 5E8EA9D927E23A05 tint=FF2D3542 glyph=FFF2F4F7 text=FFF2F4F7 letterbox=FF070707 wash=FF0C1119 edge=80F4F6F8
        soft-glass #000000 9F7F88178AAA8DBC tint=FF2E353F glyph=FF808080 text=FF9C9C9C letterbox=FF040404 wash=FF090E16 edge=80949494
        soft-glass #0B0E11 20A089D1D9E5D47C tint=FF2E3540 glyph=FF7E8081 text=FF9B9D9E letterbox=FF040404 wash=FF090E16 edge=80939495
        soft-glass #FF0000 2A588A4C9BFB911D tint=FF6A1019 glyph=FFFF0404 text=FFFF6D6D letterbox=FF080000 wash=FF0C0C14 edge=80FF2C2C
        soft-glass #00FF00 AFDAC476DF65FB39 tint=FF0C3D20 glyph=FF00FF00 text=FF00FF00 letterbox=FF000800 wash=FF071114 edge=8029FF29
        soft-glass #0000FF BDDB467BDCC948EF tint=FF293064 glyph=FF6D6DFF text=FF9191FF letterbox=FF030308 wash=FF090E19 edge=808484FF
        soft-glass #FFFF00 1DD6A012988EACFD tint=FF303821 glyph=FFFFFF00 text=FFFFFF00 letterbox=FF080800 wash=FF0C1114 edge=80FFFF29
        soft-glass #A78BFA 8E034EE7CFECB28E tint=FF303155 glyph=FFA78BFA text=FFA78BFA letterbox=FF050408 wash=FF0A0F19 edge=80B59EFB
        soft-glass #808080 9F7F88178AAA8DBC tint=FF2E353F glyph=FF808080 text=FF9C9C9C letterbox=FF040404 wash=FF090E16 edge=80949494
        soft-glass #8B0000 7DF58D79BE59CAB0 tint=FF422F3A glyph=FFBA6868 text=FFCB8C8C letterbox=FF060303 wash=FF0B0E16 edge=80C58080
        """;
}
