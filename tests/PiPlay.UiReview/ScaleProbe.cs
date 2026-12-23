// The smallest windows at each display scale: what is cut off, what overlaps and whether lines stay sharp. And
// what a larger default font does. Part of the UI review tool; see README.md.
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace PiPlay.UiReview;

internal static class ScaleProbe
{
    private static readonly double[] Scales = [1, 1.25, 1.5, 1.75, 2, 2.5];
    private const string LongTitle = "BEST OF 1990s UK GARAGE: two hours of old school classics, remastered and mixed";

    /// <summary>One window at its smallest. A line runs across the picture in DIP, and changes color where an edge is.</summary>
    private sealed record Subject(string Name, Action<string, Action<Program.Hosted>> Show, (string Name, Point From, Point To, int Colors)[] Lines);

    private static readonly Subject[] Subjects =
    [
        new("main 760x480", (theme, after) => Program.MainShot("", Program.Settings(theme, sourceTopmost: true),
                w =>
                {
                    w.SourceAddressChangedForTests("https://www.youtube.com/watch?v=dQw4w9WgXcQ");
                    w.SetBrowserReadyForTests(true);
                    w.ShowSourceNotice(MainWindow.ProfileDidNotPopOut);
                }, 760, 480, after),
            [("title bar and notice", new(3, 2), new(3, 110), 5)]),
        new("main 760x480, popped out", (theme, after) => Program.PoppedOutShot("",
                Program.Settings(theme, profiles: Program.SampleProfiles()), LongTitle, pinned: true,
                note: "Bring the video back before opening a browse-only profile.", width: 760, height: 480, after: after),
            [("title bar", new(3, 2), new(3, 80), 3)]),
        new("Popout 320x180", (theme, after) => Program.PlayerShot("", 320, 180, Program.Settings(theme),
                p => p.SetStageTitle(LongTitle), after),
            [("top bar", new(8, 3), new(8, 60), 3)]),
        .. Program.Tabs.Select(tab => new Subject($"Settings, {tab}",
            (theme, after) => Program.SettingsShot("", Program.Settings(theme), tab, after: after),
            [("head", new(8, 2), new(8, 100), 3), ("foot", new(8, 600), new(8, 718), 3)])),
    ];

    public static void Run()
    {
        Console.WriteLine("== The smallest windows at each display scale ==");
        foreach (var theme in Program.Themes)
        {
            foreach (var subject in Subjects)
            {
                foreach (var scale in Scales)
                {
                    subject.Show(theme, h =>
                    {
                        VisualTreeHelper.SetRootDpi(h.Host, new DpiScale(scale, scale));
                        Remeasure(h.Host);
                        if (h.Source is MainWindow main) main.ApplySourceToolbarLayout(h.Content.ActualWidth);
                        h.Content.UpdateLayout();
                        var cut = Cut(h.Content).Distinct().ToList();
                        var overlaps = Overlaps(h.Content);
                        var picture = Program.Capture(h.Content, h.Source.Background, scale: scale);
                        var lines = subject.Lines.Select(line => $"{line.Name} {Edges(picture, line.From, line.To, line.Colors)}");
                        Console.WriteLine($"{theme,-10} {subject.Name,-25} {scale * 100,3:0}%  cut off: {List(cut)}  "
                            + $"overlapping: {List(overlaps)}  edges: {string.Join(", ", lines)}");
                    });
                }
            }
        }
        Console.WriteLine();
        LargerFont();
    }

    // A new scale changes how lines are rounded, but only a real window measures everything again for it.
    private static void Remeasure(DependencyObject at)
    {
        if (at is UIElement element)
        {
            element.InvalidateMeasure();
            element.InvalidateArrange();
            element.InvalidateVisual();
        }
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(at); i++) Remeasure(VisualTreeHelper.GetChild(at, i));
    }

    private static string List(IReadOnlyCollection<string> items) => items.Count == 0 ? "none" : string.Join(" + ", items);

    /// <summary>
    /// WPF has no notion of Windows' text size. The one thing PiPlay's windows take from the system is the default
    /// font of a control, so make that huge and see what grows.
    /// </summary>
    private static void LargerFont()
    {
        Console.WriteLine($"== Text that follows the system font ({SystemFonts.MessageFontSize} DIP here) ==");
        foreach (var subject in Subjects)
        {
            subject.Show("sharp-dark", h =>
            {
                var before = Texts(h.Content).ToDictionary(t => t, t => t.FontSize);
                h.Host.FontSize = 40;
                h.Content.UpdateLayout();
                var grown = before.Where(t => t.Key.FontSize != t.Value).Select(t => Describe(t.Key)).ToList();
                Console.WriteLine($"{subject.Name,-25} {before.Count} texts, following: {List(grown)}");
            });
        }
        Console.WriteLine();
    }

    private static IEnumerable<TextBlock> Texts(DependencyObject root) => Shown(root).OfType<TextBlock>().Where(t => t.Text.Length > 0);

    private static IEnumerable<FrameworkElement> Shown(DependencyObject root)
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            if (VisualTreeHelper.GetChild(root, i) is not FrameworkElement { IsVisible: true, Opacity: > 0 } child) continue;
            yield return child;
            foreach (var nested in Shown(child)) yield return nested;
        }
    }

    // Layout gives an element that wants more than it gets a clip. A trimmed text wants no more than it gets.
    private static IEnumerable<string> Cut(FrameworkElement content)
    {
        var window = new Rect(content.RenderSize);
        foreach (var element in Shown(content))
        {
            if (element is ScrollContentPresenter || element.RenderSize.Width == 0 || element.RenderSize.Height == 0) continue;
            var all = new Rect(element.RenderSize);
            if (LayoutInformation.GetLayoutClip(element) is { } clip
                && (clip.Bounds.Width < all.Width - 0.5 || clip.Bounds.Height < all.Height - 0.5))
                yield return $"{Describe(element)} {all.Width:0}x{all.Height:0} to {clip.Bounds.Width:0}x{clip.Bounds.Height:0}";
            else if (element is ButtonBase or TextBox or TextBlock && !Scrolls(element, content)
                     && !Inflated(window, 0.5).Contains(element.TransformToAncestor(content).TransformBounds(all)))
                yield return $"{Describe(element)} outside the window";
        }
    }

    private static bool Scrolls(DependencyObject element, DependencyObject root)
    {
        for (var at = element; at is not null && at != root; at = VisualTreeHelper.GetParent(at))
            if (at is ScrollContentPresenter) return true;
        return false;
    }

    private static List<string> Overlaps(FrameworkElement content)
    {
        var controls = Shown(content).Where(e => e is ButtonBase or TextBox or Slider && e.TemplatedParent is null)
            .Select(e => (Element: e, Area: Inflated(e.TransformToAncestor(content).TransformBounds(new Rect(e.RenderSize)), -0.5)))
            .ToList();
        return
        [
            .. from a in Enumerable.Range(0, controls.Count)
               from b in Enumerable.Range(a + 1, controls.Count - a - 1)
               where controls[a].Area.IntersectsWith(controls[b].Area)
                     && !controls[a].Element.IsAncestorOf(controls[b].Element)
               select $"{Describe(controls[a].Element)} and {Describe(controls[b].Element)}",
        ];
    }

    private static Rect Inflated(Rect rect, double by) => rect.Width + 2 * by <= 0 || rect.Height + 2 * by <= 0
        ? Rect.Empty
        : Rect.Inflate(rect, by, by);

    private static string Describe(FrameworkElement element) =>
        !string.IsNullOrEmpty(element.Name) ? element.Name
        : element is TextBlock text ? $"\"{(text.Text.Length > 20 ? text.Text[..20] : text.Text)}\""
        : element is ContentControl { Content: string words } ? $"\"{words}\""
        : element.GetType().Name;

    /// <summary>
    /// How many pixels thick each color along the line is. A line that falls between pixels shows one color more
    /// than the <paramref name="colors"/> that are there.
    /// </summary>
    private static string Edges(BitmapSource picture, Point from, Point to, int colors)
    {
        var scale = picture.DpiX / 96;
        var area = new Int32Rect((int)(from.X * scale), (int)(from.Y * scale), 1, (int)((to.Y - from.Y) * scale));
        var pixels = new int[area.Height];
        picture.CopyPixels(area, pixels, 4, 0);
        var runs = new List<int> { 1 };
        for (var i = 1; i < pixels.Length; i++)
        {
            if (pixels[i] == pixels[i - 1]) runs[^1]++;
            else runs.Add(1);
        }
        return $"{(runs.Count == colors ? "sharp" : "BLURRED")} ({string.Join('/', runs)} px)";
    }
}
