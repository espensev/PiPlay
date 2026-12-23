// The accent intensity dial in pictures and numbers: each surface it reaches at 0, 25, 50, 75 and 100, one
// contact sheet per theme. Part of the UI review tool; see README.md.
using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using PiPlay.Theme;

namespace PiPlay.UiReview;

internal static class IntensitySweep
{
    private static readonly int[] Steps = [0, 25, 50, 75, 100];

    // A pale and a dark color of the user's own. The contrast rules bend both the most.
    private const string LightAccent = "#F6D7E4";
    private const string DarkAccent = "#4A1230";

    private const double MainWidth = 900, MainHeight = 420;
    private const double PopoutWidth = 480, PopoutHeight = 160;

    // The dark background of a YouTube page, and a night and a day scene, to judge the colors beside.
    private static readonly Brush YouTubePage = new SolidColorBrush(Color.FromRgb(0x0F, 0x0F, 0x0F));
    private static readonly Brush DarkVideo = Scene("#0B0E16", "#1C2536", "#0E100D", "#17130E");
    private static readonly Brush BrightVideo = Scene("#B9DCF5", "#F6F9FA", "#86AE63", "#DDD5B2");

    // Sheet geometry in pixels. The sheet stays below 2000 wide, so it can be read as one picture.
    private const int Gutter = 92, CellWidth = 372, Gap = 6, HeaderHeight = 40;

    /// <summary>One surface: how it is taken, and the parts of it that are measured, in DIP.</summary>
    private sealed record Surface(string Name, Func<string, string, int, BitmapSource> Take, (string Name, Rect Area)[] Parts);

    private static readonly Surface[] Surfaces =
    [
        new("main", TakeMain,
            [("title bar", new(0, 0, MainWidth, 52)), ("window frame", new(0, 60, 12, MainHeight - 72))]),
        new("popped-out", TakePoppedOut,
            [("title bar", new(0, 0, MainWidth, 52)), ("card", new(242, 150, 416, 170))]),
        new("popout,\ndark video", (theme, accent, intensity) => TakePopout(theme, accent, intensity, DarkVideo),
            [("top bar", new(1, 1, PopoutWidth - 2, 37)), ("bars around the video", new(2, 50, 9, PopoutHeight - 60))]),
        new("popout,\nbright video", (theme, accent, intensity) => TakePopout(theme, accent, intensity, BrightVideo), []),
        new("settings", TakeSettings,
            [("header", new(0, 0, 540, 78)), ("body", new(0, 80, 540, 560))]),
    ];

    /// <summary>Writes the sheets, every single render and the numbers to <paramref name="output"/>.</summary>
    public static void Run(string output)
    {
        var folder = Path.Combine(output, "intensity");
        Directory.CreateDirectory(folder);
        Console.WriteLine("== What the upper half of the accent intensity changes, in steps of 255 (typical pixel / largest) ==");
        foreach (var theme in Program.Themes)
        {
            (string Name, string Hex)[] accents =
                [("own", ThemeCatalog.PresetFor(theme).DefaultAccentColor), ("light", LightAccent), ("dark", DarkAccent)];
            var rows = new List<(string Label, Color Swatch, BitmapSource[] Cells)>();
            foreach (var (accentName, hex) in accents)
            {
                foreach (var surface in Surfaces)
                {
                    var cells = Steps.Select(step => surface.Take(theme, hex, step)).ToArray();
                    var name = surface.Name.Replace(",\n", "-").Replace(' ', '-');
                    for (var i = 0; i < Steps.Length; i++)
                        Program.Write(cells[i], Path.Combine(folder, $"{theme}-{accentName}-{name}-{Steps[i]:000}.png"));
                    foreach (var (part, area) in surface.Parts)
                        Console.WriteLine($"{theme,-10} {accentName,-5} {name + ", " + part,-40} "
                            + $"50 to 75: {Change(cells[2], cells[3], area)}   50 to 100: {Change(cells[2], cells[4], area)}");
                    rows.Add(($"{accentName}\n{surface.Name}", ThemeColors.ParseColor(hex), cells));
                }
            }
            var sheet = Path.Combine(output, $"intensity-{theme}.png");
            Program.Write(Sheet(theme, rows), sheet);
            Console.WriteLine($"{theme,-10} {sheet}");
        }
    }

    // --- the surfaces -------------------------------------------------------------------------------------------

    private static BitmapSource TakeMain(string theme, string accent, int intensity)
    {
        BitmapSource? taken = null;
        Program.MainShot("", Program.Settings(theme, accent, intensity, sourceTopmost: true), w =>
        {
            w.SourceAddressChangedForTests("https://www.youtube.com/watch?v=dQw4w9WgXcQ");
            w.SetBrowserReadyForTests(true);
            w.ShowSourceNotice(MainWindow.ProfileDidNotPopOut);
            w.ApplySourceToolbarLayout(MainWidth);
        }, MainWidth, MainHeight, h => taken = Program.Capture(h.Content,
            page: ((FrameworkElement)h.Source.FindName("Browser")!, YouTubePage)));
        return taken!;
    }

    private static BitmapSource TakePoppedOut(string theme, string accent, int intensity)
    {
        BitmapSource? taken = null;
        Program.PoppedOutShot("", Program.Settings(theme, accent, intensity), pinned: true,
            width: MainWidth, height: MainHeight, after: h => taken = Program.Capture(h.Content));
        return taken!;
    }

    // Sky down to the horizon and the ground below it.
    private static LinearGradientBrush Scene(string sky, string horizon, string ground, string front) => new(
        [
            new(ThemeColors.ParseColor(sky), 0), new(ThemeColors.ParseColor(horizon), 0.6),
            new(ThemeColors.ParseColor(ground), 0.6), new(ThemeColors.ParseColor(front), 1),
        ], 90);

    private static BitmapSource TakePopout(string theme, string accent, int intensity, Brush video)
    {
        BitmapSource? taken = null;
        Program.PlayerShot("", PopoutWidth, PopoutHeight, Program.Settings(theme, accent, intensity), p =>
        {
            p.SetStageTitle("Slowdown 24/7");
            ((ToggleButton)p.FindName("PinToggle")!).IsChecked = true;
        }, h => taken = Program.Capture(h.Content, h.Source.Background,
            ((FrameworkElement)h.Source.FindName("Player")!, video)));
        return taken!;
    }

    private static BitmapSource TakeSettings(string theme, string accent, int intensity)
    {
        BitmapSource? taken = null;
        Program.SettingsShot("", Program.Settings(theme, accent, intensity), after: h =>
            taken = Program.Capture(h.Content, h.Source.Background));
        return taken!;
    }

    // --- the numbers --------------------------------------------------------------------------------------------

    /// <summary>
    /// For each pixel the channel that moved most. The middle one says what the surface does; the largest one is
    /// mostly a glyph or a line.
    /// </summary>
    private static string Change(BitmapSource before, BitmapSource after, Rect area)
    {
        var scale = before.DpiX / 96;
        var part = new Int32Rect((int)(area.X * scale), (int)(area.Y * scale), (int)(area.Width * scale), (int)(area.Height * scale));
        var a = Pixels(before, part);
        var b = Pixels(after, part);
        var changes = new int[a.Length / 4];
        for (var i = 0; i < changes.Length; i++)
            changes[i] = Enumerable.Range(4 * i, 3).Max(c => Math.Abs(a[c] - b[c]));
        Array.Sort(changes);
        return $"{changes[changes.Length / 2],3} / {changes[^1],3}";
    }

    private static byte[] Pixels(BitmapSource bitmap, Int32Rect part)
    {
        var pixels = new byte[part.Width * part.Height * 4];
        bitmap.CopyPixels(part, pixels, part.Width * 4, 0);
        return pixels;
    }

    // --- the sheet ----------------------------------------------------------------------------------------------

    private static BitmapSource Sheet(string theme, List<(string Label, Color Swatch, BitmapSource[] Cells)> rows)
    {
        int CellHeight(BitmapSource cell) => (int)Math.Round((double)CellWidth * cell.PixelHeight / cell.PixelWidth);

        var width = Gutter + Steps.Length * (CellWidth + Gap);
        var height = HeaderHeight + rows.Sum(row => CellHeight(row.Cells[0]) + Gap);
        var visual = new DrawingVisual();
        RenderOptions.SetBitmapScalingMode(visual, BitmapScalingMode.HighQuality);
        using (var dc = visual.RenderOpen())
        {
            dc.DrawRectangle(new SolidColorBrush(Color.FromRgb(0x46, 0x46, 0x46)), null, new Rect(0, 0, width, height));
            Text(dc, theme, new Point(8, 12), 13);
            for (var i = 0; i < Steps.Length; i++)
                Text(dc, Steps[i].ToString(CultureInfo.InvariantCulture), new Point(Gutter + i * (CellWidth + Gap), 8), 18);
            var y = HeaderHeight;
            foreach (var (label, swatch, cells) in rows)
            {
                dc.DrawRectangle(new SolidColorBrush(swatch), new Pen(Brushes.White, 1), new Rect(8, y + 4, 22, 22));
                Text(dc, label, new Point(8, y + 32), 12);
                var cellHeight = CellHeight(cells[0]);
                for (var i = 0; i < cells.Length; i++)
                    dc.DrawImage(cells[i], new Rect(Gutter + i * (CellWidth + Gap), y, CellWidth, cellHeight));
                y += cellHeight + Gap;
            }
        }
        var sheet = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
        sheet.Render(visual);
        return sheet;
    }

    private static void Text(DrawingContext dc, string text, Point at, double size) => dc.DrawText(
        new FormattedText(text, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, new Typeface("Segoe UI"), size,
            Brushes.White, 1), at);
}
