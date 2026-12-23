// Layout measurements for the UI review tool, taken on the real window objects laid out off-screen.
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using PiPlay.Models;

namespace PiPlay.UiReview;

internal static class LayoutMetrics
{
    private static readonly double[] HeaderWidths = [1180, 1040, 980, 960, 900, 860, 840, 800, 760];

    public static void Run()
    {
        Console.WriteLine("All values are in DIP (1/96 inch), measured on the real window objects laid out off-screen.");
        Console.WriteLine();
        Guard("Settings fold", SettingsFold);
        Guard("Header widths", HeaderWidthTable);
        Guard("Profile pin", ProfilePin);
        Guard("Display scales", ScaleProbe.Run);
    }

    // One failing table must not hide the others.
    private static void Guard(string what, Action measure)
    {
        try
        {
            measure();
        }
        catch (Exception ex)
        {
            Console.WriteLine($"== {what}: FAILED {ex.GetType().Name}: {ex.Message} ==");
            Console.WriteLine();
        }
    }

    private static void SettingsFold()
    {
        Console.WriteLine("== Settings: content against viewport ==");
        foreach (var theme in Program.Themes)
        {
            foreach (var tab in Program.Tabs)
            {
                Program.SettingsShot("__metrics", Program.Settings(themeId: theme), tab, after: h =>
                {
                    var scroll = (ScrollViewer)h.Source.FindName("SettingsScroll")!;
                    var panel = (FrameworkElement)scroll.Content!;
                    Console.WriteLine($"{theme,-10} {tab,-10} dialog={h.Host.ActualHeight:0} viewport={scroll.ViewportHeight:0} content={scroll.ExtentHeight:0} belowFold={Math.Max(0, scroll.ExtentHeight - scroll.ViewportHeight):0}");
                    foreach (var child in LogicalTreeHelper.GetChildren(panel).OfType<FrameworkElement>())
                    {
                        if (!child.IsVisible) continue;
                        foreach (var section in LogicalTreeHelper.GetChildren(child).OfType<FrameworkElement>())
                        {
                            if (!section.IsVisible) continue;
                            var top = section.TranslatePoint(new Point(0, 0), scroll).Y;
                            var label = !string.IsNullOrEmpty(section.Name) ? section.Name
                                : section is TextBlock text ? "Text: " + (text.Text.Length > 48 ? text.Text[..48] : text.Text)
                                : section is Button button ? "Button: " + button.Content
                                : section.GetType().Name;
                            var bottom = top + section.ActualHeight;
                            var state = bottom <= scroll.ViewportHeight + 0.5 ? "visible"
                                : top < scroll.ViewportHeight ? "CLIPPED at fold"
                                : "HIDDEN below fold";
                            Console.WriteLine($"    y={top,5:0} h={section.ActualHeight,4:0} {state,-18} {label}");
                        }
                    }
                });
            }
        }
        Console.WriteLine();
    }

    // URL box width by window width and preset; the close button's right edge shows header overflow.
    private static void HeaderWidthTable()
    {
        Console.WriteLine($"== Source window header: URL box width by window width and preset (channel {Channel}) ==");
        foreach (var theme in Program.Themes)
        {
            foreach (var width in HeaderWidths)
            {
                Program.MainShot("__metrics", Program.Settings(themeId: theme), width: width, height: 480,
                    prepare: w => w.ApplySourceToolbarLayout(width), after: h =>
                {
                    var url = (FrameworkElement)h.Source.FindName("UrlBox")!;
                    var title = (TextBlock)h.Source.FindName("TitleText")!;
                    var popText = (FrameworkElement)h.Source.FindName("PopOutButtonText")!;
                    var popButton = (FrameworkElement)h.Source.FindName("PopOutButton")!;
                    var profiles = (FrameworkElement)h.Source.FindName("ProfilesButton")!;
                    var toolbar = (FrameworkElement)h.Source.FindName("SourceToolbar")!;
                    var close = (FrameworkElement)h.Source.FindName("CloseButton")!;
                    var closeRight = close.TransformToAncestor(toolbar).Transform(new Point(close.ActualWidth, 0)).X;
                    Console.WriteLine($"{theme,-10} window={width,4:0} toolbar={toolbar.ActualWidth,5:0} urlBox={url.ActualWidth,5:0} profiles={profiles.ActualWidth,4:0} popOutBtn={popButton.ActualWidth,4:0} label={(popText.IsVisible ? "shown" : "HIDDEN")} title={(title.IsVisible ? "shown" : "hidden")} titleText=\"{title.Text}\" closeBtnRight={closeRight:0}{(closeRight > toolbar.ActualWidth + 0.5 ? " OVERFLOW " + (closeRight - toolbar.ActualWidth).ToString("0") + " DIP" : "")}");
                });
            }
        }
        Console.WriteLine();
    }

    // A profile's stored pin against the main window's own pin (spec 6.3 says the two are independent).
    private static void ProfilePin()
    {
        Console.WriteLine("== Profile Topmost applied to the Source window ==");
        (string Label, List<Profile>? Profiles, string? Active, bool SourceTopmost)[] cases =
        [
            ("no profiles, source unpinned", null, null, false),
            ("no profiles, source pinned", null, null, true),
            ("active profile with Topmost=true, source unpinned",
                [new Profile { Name = "Mix", Url = "https://www.youtube.com/watch?v=dQw4w9WgXcQ", Topmost = true }], "Mix", false),
            ("active profile with Topmost=false, source pinned",
                [new Profile { Name = "Mix", Url = "https://www.youtube.com/watch?v=dQw4w9WgXcQ", Topmost = false }], "Mix", true),
            ("active profile with Topmost=null, source unpinned",
                [new Profile { Name = "Mix", Url = "https://www.youtube.com/watch?v=dQw4w9WgXcQ" }], "Mix", false),
        ];
        foreach (var c in cases)
        {
            var label = c.Label;
            // The empty `after` keeps the shot runner from writing a render: metrics only.
            Program.MainShot("__metrics",
                Program.Settings(profiles: c.Profiles, activeProfile: c.Active, sourceTopmost: c.SourceTopmost),
                after: _ => { }, prepare: w =>
            {
                var pin = (ToggleButton)w.FindName("PinToggle")!;
                var hint = (TextBlock)w.FindName("PinnedHint");
                Console.WriteLine($"{label,-60} => Source.Topmost={w.Topmost,-5} pinToggleChecked={pin.IsChecked,-5} pinnedHint={hint!.Visibility}");
            });
        }
    }

    // Set by Program before the metrics run; see Program.Main.
    internal static string Channel = "";
}
