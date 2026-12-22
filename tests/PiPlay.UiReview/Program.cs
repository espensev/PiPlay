// PiPlay UI review tool. Loads the real windows from PiPlay.dll, lays them out in an off-screen
// host window, and reports renders, layout measurements and contrast for design reviews. A review
// aid only: scripts\Test-LocalCI.ps1 owns verification and nothing here is release evidence.
// See README.md beside this file.
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Text;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Microsoft.Web.WebView2.Core;
using PiPlay.Controls;
using PiPlay.Models;
using PiPlay.Services;
using PiPlay.Theme;

namespace PiPlay.UiReview;

internal static class Program
{
    private const string Usage = """
        PiPlay.UiReview [render|metrics|contrast|intensity|all] [--out <dir>] [--channel Default|Stable]
                        [--scale <n>] [--only <shot-prefix>]

          render    write a PNG of every surface (themes, tabs, widths, dialogs) to the output folder
          metrics   print layout measurements in DIP (Settings fold, header widths, profile pin)
          contrast  print contrast ratios from the app's own theme code
          intensity write one contact sheet per theme: the accent intensity from 0 to 100
          all       the default: render, metrics and contrast

        --out      output folder (default %TEMP%\PiPlayUiReview); the tool's data root lives inside it
        --channel  Default (default) or Stable; the Stable channel wears a longer header title
        --scale    render scale (default 1.5, a 150% display)
        --only     render only the shots whose name starts with this prefix

        """;

    internal static readonly string[] Themes = ["sharp-dark", "minimal", "soft-glass"];
    internal static readonly string[] Tabs = ["appearance", "stage", "privacy"];

    private static double _scale = 1.5;
    private static string _outputDirectory = "";
    private static int _failures;

    private sealed record Options(string Mode, string OutputDirectory, string Channel, double Scale, string? Only);

    /// <summary>Null asks for the usage text.</summary>
    private static Options? ParseOptions(string[] args)
    {
        if (args.Contains("-h") || args.Contains("--help") || args.Contains("-?")) return null;

        var mode = "all";
        string? output = null;
        var channel = "Default";
        var scale = 1.5;
        string? only = null;
        for (var i = 0; i < args.Length; i++)
        {
            var arg = args[i];
            string Next() => ++i < args.Length ? args[i] : throw new ArgumentException($"'{arg}' needs a value.");
            switch (arg)
            {
                case "--out":
                    output = Next();
                    break;
                case "--channel":
                    channel = Next();
                    break;
                case "--scale":
                    if (!double.TryParse(Next(), NumberStyles.Float, CultureInfo.InvariantCulture, out scale))
                        throw new ArgumentException("--scale needs a number.");
                    break;
                case "--only":
                    only = Next();
                    break;
                default:
                    if (arg.StartsWith('-')) throw new ArgumentException($"Unknown option '{arg}'.");
                    mode = arg;
                    break;
            }
        }

        if (mode is not ("render" or "metrics" or "contrast" or "intensity" or "all"))
            throw new ArgumentException($"Unknown mode '{mode}'.");
        if (!string.Equals(channel, "Default", StringComparison.OrdinalIgnoreCase)
            && !string.Equals(channel, "Stable", StringComparison.OrdinalIgnoreCase))
            throw new ArgumentException($"Unknown channel '{channel}'. Use Default or Stable.");
        if (scale is < 0.5 or > 4) throw new ArgumentException("--scale must be between 0.5 and 4.");
        if (only is not null && mode is not ("render" or "all"))
            throw new ArgumentException("--only applies to render.");

        channel = char.ToUpperInvariant(channel[0]) + channel[1..].ToLowerInvariant();
        return new Options(mode, output ?? Path.Combine(Path.GetTempPath(), "PiPlayUiReview"), channel, scale, only);
    }

    [STAThread]
    private static int Main(string[] args)
    {
        // Deterministic output on every machine: decimal points, not the system locale's separators.
        CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
        CultureInfo.CurrentUICulture = CultureInfo.InvariantCulture;

        Options? parsed;
        try
        {
            parsed = ParseOptions(args);
        }
        catch (ArgumentException ex)
        {
            Console.Error.WriteLine(ex.Message);
            Console.Error.WriteLine(Usage);
            return 2;
        }
        if (parsed is null)
        {
            Console.WriteLine(Usage);
            return 0;
        }
        var options = parsed;
        _scale = options.Scale;

        var output = Path.GetFullPath(options.OutputDirectory);
        Directory.CreateDirectory(output);
        // The tool's own data root lives inside the output folder, so it never reads or writes the
        // owner's PiPlay settings, logs or browser profile (AppPaths honors PIPLAY_DATA_ROOT).
        var dataRoot = Path.Combine(output, "data-root");
        Directory.CreateDirectory(dataRoot);
        Environment.SetEnvironmentVariable("PIPLAY_DATA_ROOT", dataRoot);
        Environment.SetEnvironmentVariable("PIPLAY_CHANNEL", options.Channel);

        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        app.Resources.MergedDictionaries.Add(new ResourceDictionary
        {
            Source = new Uri("pack://application:,,,/PiPlay;component/Theme/Colors.xaml"),
        });
        app.Resources.MergedDictionaries.Add(new ResourceDictionary
        {
            Source = new Uri("pack://application:,,,/PiPlay;component/Theme/ControlStyles.xaml"),
        });

        Console.WriteLine("PiPlay UI review tool");
        Console.WriteLine($"  PiPlay    : {typeof(App).Assembly.GetName().Version}");
        Console.WriteLine($"  Mode      : {options.Mode}");
        Console.WriteLine($"  Channel   : {options.Channel}");
        Console.WriteLine($"  Output    : {output}");
        Console.WriteLine($"  Data root : {dataRoot} (isolated; the app's own data is not touched)");
        Console.WriteLine($"  Render at : {options.Scale:0.##}x (1.5 = a 150% display)");
        Console.WriteLine();

        if ((options.Mode is "render" or "all") && !RenderShots(output, options.Only)) return 2;
        LayoutMetrics.Channel = options.Channel;
        if (options.Mode is "metrics" or "all") Tee(Path.Combine(output, "metrics.txt"), LayoutMetrics.Run);
        if (options.Mode is "contrast" or "all") Tee(Path.Combine(output, "contrast.txt"), ContrastProbe.Run);
        if (options.Mode is "intensity") Tee(Path.Combine(output, "intensity.txt"), () => IntensitySweep.Run(output));

        app.Shutdown();
        return _failures == 0 ? 0 : 1;
    }

    // Console output that also lands in a file next to the renders.
    private static void Tee(string path, Action write)
    {
        using var file = new StreamWriter(path, append: false) { AutoFlush = true };
        var original = Console.Out;
        Console.SetOut(new TeeWriter(original, file));
        try
        {
            write();
        }
        finally
        {
            Console.SetOut(original);
        }
        Console.WriteLine();
        Console.WriteLine($"Also written to {path}");
    }

    private sealed class TeeWriter(TextWriter first, TextWriter second) : TextWriter
    {
        public override Encoding Encoding => first.Encoding;

        public override void Write(char value) { first.Write(value); second.Write(value); }

        public override void Write(string? value) { first.Write(value); second.Write(value); }

        public override void WriteLine(string? value) { first.WriteLine(value); second.WriteLine(value); }
    }

    // --- settings and sample data ------------------------------------------------------------------------------

    internal static AppSettings Settings(
        string themeId = "sharp-dark", string? accent = null, int? intensity = null, string? corner = null,
        double? active = null, double? idle = null, string? fade = null, bool focused = false,
        List<Profile>? profiles = null, string? activeProfile = null, bool sourceTopmost = false)
    {
        var s = new AppSettings();
        s.Theme.ThemeId = themeId;
        if (accent is not null) s.Theme.AccentColor = accent;
        if (intensity is int i) s.Theme.AccentIntensity = i;
        if (corner is not null) s.Theme.CornerStyle = corner;
        s.Theme.ActiveWindowOpacity = active;
        s.Theme.IdleWindowOpacity = idle;
        if (fade is not null) s.Theme.FadeDelayPreset = fade;
        s.Player.FocusedPresentation = focused;
        if (profiles is not null) s.Profiles = profiles;
        s.ActiveProfileName = activeProfile;
        s.MainWindow.Topmost = sourceTopmost;
        return s;
    }

    // Saved-profile samples, one per URL kind the app accepts. Nothing here is ever fetched.
    internal static List<Profile> SampleProfiles() =>
    [
        new() { Name = "Lo-fi mixes", Url = "https://www.youtube.com/watch?v=dQw4w9WgXcQ&list=RDdQw4w9WgXcQ", AccentColor = "#E24A5B" },
        new() { Name = "Deep house 24/7", Url = "https://www.youtube.com/watch?v=dQw4w9WgXcQ", AccentColor = "#2DB57F", Topmost = true },
        new() { Name = "Ambient playlist", Url = "https://www.youtube.com/playlist?list=PLrAXtmErZgOeiKm4sgNOknGvNjby9efdf", AccentColor = "#D69A2E" },
        new() { Name = "A very long profile name that should be trimmed in the selector", Url = "https://www.youtube.com/watch?v=dQw4w9WgXcQ", AccentColor = "#3F84C0" },
    ];

    // --- hosting and rendering ----------------------------------------------------------------------------------

    internal sealed record Hosted(Window Host, FrameworkElement Content, Window Source);

    /// <summary>
    /// Move a window's content into a host window placed far off-screen. The content gets a real
    /// presentation source (so popups and the WebView2 host element behave) while the source window's
    /// own Loaded handlers never run: no browser is created and nothing navigates.
    /// </summary>
    private static Hosted Host(Window source, double width, double height)
    {
        var content = (FrameworkElement)source.Content!;
        source.Content = null;
        var host = new Window
        {
            Content = content,
            Width = width,
            Height = height,
            WindowStyle = WindowStyle.None,
            ResizeMode = ResizeMode.NoResize,
            ShowInTaskbar = false,
            ShowActivated = false,
            WindowStartupLocation = WindowStartupLocation.Manual,
            Left = -30000,
            Top = 30000,
            Background = source.Background,
            UseLayoutRounding = false,
            SnapsToDevicePixels = true,
        };
        host.Show();
        content.UpdateLayout();
        return new Hosted(host, content, source);
    }

    /// <summary>
    /// Render the real visual tree straight into the bitmap after a black stand-in for the WebView2
    /// surface. Deliberately not a VisualBrush: a brush of content that contains a HwndHost smears the
    /// element above it whenever layout changes after the host window appears.
    /// </summary>
    private static void Save(FrameworkElement content, string name) => WriteRender(Capture(content), name);

    /// <param name="backing">What the window shows where its content is bare. Black unless given.</param>
    /// <param name="page">Stands in for the browser. Its element draws nothing here, so what lies behind it
    /// shows otherwise.</param>
    internal static BitmapSource Capture(FrameworkElement content, Brush? backing = null,
        (FrameworkElement Browser, Brush Fill)? page = null, double? scale = null)
    {
        content.UpdateLayout();
        var bitmap = NewBitmap(content.ActualWidth, content.ActualHeight, scale ?? _scale);
        bitmap.Render(Backdrop(new Rect(0, 0, content.ActualWidth, content.ActualHeight), backing));
        bitmap.Render(content);
        if (page is var (browser, fill))
            bitmap.Render(Backdrop(browser.TransformToAncestor(content).TransformBounds(new Rect(browser.RenderSize)), fill));
        return bitmap;
    }

    private static void SaveWindow(Window window, string name)
    {
        window.UpdateLayout();
        var bitmap = NewBitmap(window.ActualWidth, window.ActualHeight);
        bitmap.Render(Backdrop(window.ActualWidth, window.ActualHeight));
        bitmap.Render(window);
        WriteRender(bitmap, name);
    }

    /// <summary>Content plus an open popup (a separate visual tree) drawn where the popup belongs.</summary>
    private static void SaveWithPopup(FrameworkElement content, FrameworkElement anchor, FrameworkElement popupContent,
        double offsetY, string name, double offsetX = 0)
    {
        content.UpdateLayout();
        popupContent.UpdateLayout();
        var w = content.ActualWidth;
        var h = content.ActualHeight;
        var origin = anchor.TransformToAncestor(content).Transform(new Point(0, 0));
        var pw = popupContent.ActualWidth;
        var ph = popupContent.ActualHeight;
        var bitmap = NewBitmap(w, h);
        bitmap.Render(Backdrop(w, h));
        bitmap.Render(content);
        // The popup holds no HwndHost, so a brush is safe for it and keeps its drop shadow.
        var popupLayer = new DrawingVisual();
        using (var dc = popupLayer.RenderOpen())
        {
            dc.DrawRectangle(new VisualBrush(popupContent)
            {
                ViewboxUnits = BrushMappingMode.Absolute,
                Viewbox = new Rect(0, 0, pw, ph),
                Stretch = Stretch.None,
            }, null, new Rect(origin.X + offsetX, origin.Y + offsetY, pw, ph));
        }
        bitmap.Render(popupLayer);
        WriteRender(bitmap, name);
    }

    /// <summary>
    /// The profile panel under its button. A real popup is moved back onto the screen, so the panel is
    /// taken out of it and hosted off-screen like everything else.
    /// </summary>
    private static void ProfilePanelShot(string name, AppSettings settings, double width = 1180) =>
        MainShot(name, settings, width: width, height: 600, prepare: w =>
        {
            w.SourceAddressChangedForTests("https://www.youtube.com/watch?v=dQw4w9WgXcQ");
            w.ApplySourceToolbarLayout(width);
        }, after: h =>
        {
            var button = (Button)h.Source.FindName("ProfilesButton")!;
            var popup = (Popup)h.Source.FindName("ProfilesPopup")!;
            var panel = (ProfilePanel)popup.Child;
            popup.Child = null;
            var active = settings.Profiles.FirstOrDefault(p => p.Name == settings.ActiveProfileName);
            panel.Load(settings.Profiles, active, null);
            panel.MaxListHeight = 460;
            var host = new Window
            {
                Content = panel, SizeToContent = SizeToContent.WidthAndHeight, WindowStyle = WindowStyle.None,
                ResizeMode = ResizeMode.NoResize, AllowsTransparency = true, Background = Brushes.Transparent,
                ShowInTaskbar = false, ShowActivated = false,
                WindowStartupLocation = WindowStartupLocation.Manual, Left = -30000, Top = 30000,
            };
            host.Show();
            panel.FocusHighlight();
            button.Tag = "Open";
            SaveWithPopup(h.Content, button, panel, button.ActualHeight + 2, name,
                (double)Application.Current.FindResource("PopupHorizontalOffset"));
            host.Close();
        });

    /// <summary>
    /// The Source while the video plays in the Popout. The Popout is real and never shown: the card
    /// reads its title, view and pin.
    /// </summary>
    internal static void PoppedOutShot(string name, AppSettings? settings = null,
        string? title = "Slowdown 24/7 — lo-fi beats to relax/study to - YouTube", bool pinned = false,
        PopoutPresentation view = PopoutPresentation.Standard, string? note = null,
        double width = 1180, double height = 760, Action<Hosted>? after = null) =>
        MainShot(name, settings, width: width, height: height, after: after, prepare: w =>
        {
            var player = new PlayerWindow(null!, "https://www.youtube.com/watch?v=dQw4w9WgXcQ", pinned, null,
                PlayerWindow.DefaultWidth, PlayerWindow.DefaultHeight, presentation: view);
            w.SetBrowserReadyForTests(true);
            w.AttachPlayerForTests(player);
            player.SetStageTitle(title);
            w.ApplyPopoutActionState(true);
            w.ShowSourcePlaceholder(true, note);
            w.ApplySourceToolbarLayout(width);
        });

    private static RenderTargetBitmap NewBitmap(double width, double height) => NewBitmap(width, height, _scale);

    private static RenderTargetBitmap NewBitmap(double width, double height, double scale) => new(
        (int)Math.Round(width * scale), (int)Math.Round(height * scale), 96 * scale, 96 * scale, PixelFormats.Pbgra32);

    private static DrawingVisual Backdrop(double width, double height) => Backdrop(new Rect(0, 0, width, height));

    private static DrawingVisual Backdrop(Rect area, Brush? fill = null)
    {
        var visual = new DrawingVisual();
        using var dc = visual.RenderOpen();
        dc.DrawRectangle(fill ?? Brushes.Black, null, area);
        return visual;
    }

    private static void WriteRender(BitmapSource bitmap, string name) =>
        Write(bitmap, Path.Combine(_outputDirectory, name + ".png"));

    internal static void Write(BitmapSource bitmap, string path)
    {
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using var stream = File.Create(path);
        encoder.Save(stream);
    }

    private static T? Find<T>(DependencyObject root, Func<T, bool>? predicate = null) where T : DependencyObject
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is T match && (predicate is null || predicate(match))) return match;
            if (child is Visual visual)
            {
                var nested = Find(visual, predicate);
                if (nested is not null) return nested;
            }
        }
        return null;
    }

    private static void Click(FrameworkElement scope, object content)
    {
        var button = Find<Button>(scope, b => Equals(b.Content, content))
            ?? throw new InvalidOperationException($"No button with content '{content}'.");
        button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent, button));
    }

    // --- shot runners -------------------------------------------------------------------------------------------

    internal static void MainShot(string name, AppSettings? settings = null, Action<MainWindow>? prepare = null,
        double width = 1180, double height = 760, Action<Hosted>? after = null)
    {
        settings ??= Settings();
        ThemeResourceApplier.Apply(Application.Current.Resources, settings.Theme);
        var window = new MainWindow(settings)
        {
            WindowStartupLocation = WindowStartupLocation.Manual,
            Left = -31000,
            Top = 31000,
            ShowInTaskbar = false,
            ShowActivated = false,
        };
        prepare?.Invoke(window);
        var hosted = Host(window, width, height);
        try
        {
            if (after is null) Save(hosted.Content, name);
            else after(hosted);
        }
        finally
        {
            hosted.Host.Close();
        }
    }

    internal static void SettingsShot(string name, AppSettings? settings = null, string tab = "appearance",
        bool browserReady = true, string? accentContext = null, Action<Hosted>? after = null)
    {
        settings ??= Settings();
        var s = settings.Theme;
        ThemeResourceApplier.Apply(Application.Current.Resources, s);
        var dialog = new SettingsWindow(
            isBrowserReady: browserReady,
            clearBrowserDataUnavailableHint: null,
            themeId: s.ThemeId,
            accentColor: ProfileAccentService.ResolvedAccentColor(settings, s.AccentColor),
            fadeDelayPreset: s.FadeDelayPreset,
            activeOpacityOverride: s.ActiveWindowOpacity,
            idleOpacityOverride: s.IdleWindowOpacity,
            stripAutoHideOverride: s.StripAutoHide,
            cornerStyle: s.CornerStyle,
            accentEditContext: accentContext,
            accentIntensity: s.AccentIntensity,
            accentFollowsThemePreset: ProfileAccentService.AccentOverridingProfile(settings) is null,
            focusedPresentation: settings.Player.FocusedPresentation)
        {
            WindowStartupLocation = WindowStartupLocation.Manual,
            Left = -31000,
            Top = 31000,
        };
        dialog.SelectSettingsTab(tab);
        var hosted = Host(dialog, dialog.Width, dialog.Height);
        try
        {
            if (after is null) Save(hosted.Content, name);
            else after(hosted);
        }
        finally
        {
            hosted.Host.Close();
        }
    }

    internal static void PlayerShot(string name, double width = 960, double height = 540, AppSettings? settings = null,
        Action<PlayerWindow>? prepare = null, Action<Hosted>? after = null)
    {
        settings ??= Settings();
        var s = settings.Theme;
        ThemeResourceApplier.Apply(Application.Current.Resources, s);
        var window = new PlayerWindow(
            null!,                      // the environment is only used once a navigation starts; nothing navigates here
            "about:blank",
            topmost: true,
            placement: null,
            (int)width,
            (int)height,
            accentColor: ProfileAccentService.ResolvedAccentColor(settings, s.AccentColor),
            fadeDelayMs: ThemeCatalog.FadeDelayMillisecondsForPreset(s.FadeDelayPreset),
            null,
            constantWindowOpacity: ThemePreferenceResolver.ActiveWindowOpacity(s),
            idleWindowOpacity: ThemePreferenceResolver.IdleWindowOpacity(s),
            stripAutoHide: ThemePreferenceResolver.StripAutoHide(s),
            dwmCornerMode: ThemePreferenceResolver.DwmCorners(s),
            popoutCornerRadiusDip: ThemePreferenceResolver.Radii(s).PopoutFrame,
            presentation: PopoutPresentation.Standard)
        {
            WindowStartupLocation = WindowStartupLocation.Manual,
            Left = -31000,
            Top = 31000,
        };
        prepare?.Invoke(window);
        var hosted = Host(window, width, height);
        try
        {
            if (after is null) Save(hosted.Content, name);
            else after(hosted);
        }
        finally
        {
            hosted.Host.Close();
        }
    }

    /// <summary>
    /// Prompt dialogs open themselves modally. A dispatcher tick inside the modal loop captures the
    /// dialog and closes it, so the call returns as if the user cancelled.
    /// </summary>
    private static void DialogShot(string name, Window owner, Action open, Action<Window>? beforeCapture = null)
    {
        Window? dialog = null;
        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(600) };
        var phase = 0;
        timer.Tick += (_, _) =>
        {
            dialog ??= Application.Current.Windows.Cast<Window>().FirstOrDefault(x => x.IsVisible && x.Owner == owner);
            if (dialog is null) return;
            if (phase == 0 && beforeCapture is not null)
            {
                phase = 1;
                beforeCapture(dialog);
                return;
            }
            timer.Stop();
            SaveWindow(dialog, name);
            try
            {
                dialog.DialogResult = false;
            }
            catch (InvalidOperationException)
            {
                dialog.Close();
            }
        };
        timer.Start();
        open();
    }

    // --- the shot list ------------------------------------------------------------------------------------------

    private static List<(string Name, Action Run)> Shots()
    {
        var list = new List<(string Name, Action Run)>();

        // Source window: header layout, profiles, placeholder card, error panel, themes, accent reach.
        list.Add(("M01-main-sharp-default", () => MainShot("M01-main-sharp-default")));
        list.Add(("M02-main-sharp-narrow-760", () => MainShot("M02-main-sharp-narrow-760", width: 760, height: 480,
            prepare: w => w.ApplySourceToolbarLayout(760))));
        list.Add(("M03-main-sharp-pinned", () => MainShot("M03-main-sharp-pinned", Settings(sourceTopmost: true))));
        list.Add(("M04-main-sharp-profiles", () => MainShot("M04-main-sharp-profiles", Settings(profiles: SampleProfiles()))));
        list.Add(("M05-main-sharp-active-profile", () => MainShot("M05-main-sharp-active-profile",
            Settings(profiles: SampleProfiles(), activeProfile: "Lo-fi mixes"))));
        list.Add(("M06-main-sharp-placeholder", () => PoppedOutShot("M06-main-sharp-placeholder")));
        list.Add(("M07-main-sharp-placeholder-note", () => PoppedOutShot("M07-main-sharp-placeholder-note",
            Settings(profiles: SampleProfiles(), activeProfile: "Deep house 24/7"),
            title: "Deep house 24/7 — live radio", pinned: true, view: PopoutPresentation.Focused,
            note: "Bring the video back before opening a browse-only profile.")));
        list.Add(("M08-main-sharp-runtime-error", () => MainShot("M08-main-sharp-runtime-error", prepare: w =>
        {
            // The one private member the tool reaches by reflection: the recovery panel's only writer.
            // Type.Missing with OptionalParamBinding fills its optional parameters, so a later optional
            // addition cannot break this shot again (a title parameter did).
            typeof(MainWindow).GetMethod("ShowRuntimeError", BindingFlags.NonPublic | BindingFlags.Instance)!.Invoke(
                w, BindingFlags.InvokeMethod | BindingFlags.OptionalParamBinding, null,
                new object[]
                {
                    "PiPlay could not start its browser (0x80004005). Retry, or reinstall the WebView2 Runtime.",
                    false,
                    Type.Missing,
                },
                CultureInfo.InvariantCulture);
        })));
        list.Add(("M09-main-minimal-default", () => MainShot("M09-main-minimal-default", Settings(themeId: "minimal"))));
        list.Add(("M10-main-softglass-default", () => MainShot("M10-main-softglass-default", Settings(themeId: "soft-glass"))));
        list.Add(("M11-main-sharp-intensity-0", () => MainShot("M11-main-sharp-intensity-0", Settings(intensity: 0))));
        list.Add(("M12-main-sharp-intensity-100", () => MainShot("M12-main-sharp-intensity-100", Settings(intensity: 100))));
        list.Add(("M13-main-softglass-narrow-760", () => MainShot("M13-main-softglass-narrow-760", Settings(themeId: "soft-glass"),
            width: 760, height: 480, prepare: w => w.ApplySourceToolbarLayout(760))));
        list.Add(("M14-main-sharp-900-compact-toolbar", () => MainShot("M14-main-sharp-900-compact-toolbar", width: 900, height: 600,
            prepare: w => w.ApplySourceToolbarLayout(900))));
        list.Add(("M15-main-profile-panel", () => ProfilePanelShot("M15-main-profile-panel",
            Settings(profiles: [.. SampleProfiles(), new() { Name = "Blender Studio", Url = "https://www.youtube.com/@blender", AccentColor = "#9E84F0" }],
                activeProfile: "Lo-fi mixes"))));
        list.Add(("M16-main-profile-panel-empty", () => ProfilePanelShot("M16-main-profile-panel-empty", Settings())));
        list.Add(("M19-main-minimal-profile-panel", () => ProfilePanelShot("M19-main-minimal-profile-panel",
            Settings(themeId: "minimal", profiles: SampleProfiles(), activeProfile: "Ambient playlist"))));
        list.Add(("M20-main-softglass-profile-panel", () => ProfilePanelShot("M20-main-softglass-profile-panel",
            Settings(themeId: "soft-glass", profiles: SampleProfiles(), activeProfile: "Deep house 24/7"))));
        list.Add(("M21-main-sharp-profile-panel-760-long-name", () => ProfilePanelShot(
            "M21-main-sharp-profile-panel-760-long-name",
            Settings(profiles: SampleProfiles(), activeProfile: SampleProfiles()[^1].Name), width: 760)));
        list.Add(("M22-main-softglass-profile-panel-many", () => ProfilePanelShot("M22-main-softglass-profile-panel-many",
            Settings(themeId: "soft-glass", activeProfile: "Profile 18", profiles: Enumerable.Range(1, 24)
                .Select(i => new Profile { Name = $"Profile {i}", Url = SampleProfiles()[i % 3].Url }).ToList()))));
        list.Add(("M23-main-sharp-video-open", () => MainShot("M23-main-sharp-video-open", prepare: w =>
        {
            w.SourceAddressChangedForTests("https://www.youtube.com/watch?v=dQw4w9WgXcQ");
            w.SetBrowserReadyForTests(true);
        })));
        list.Add(("M24-main-sharp-placeholder-title-unknown", () => PoppedOutShot(
            "M24-main-sharp-placeholder-title-unknown", title: null)));
        // The longest title, both button labels and the note, at the smallest window, under each preset.
        foreach (var theme in Themes)
        {
            foreach (var saved in new[] { false, true })
            {
                var name = $"M25-main-{theme}-placeholder-760-{(saved ? "saved" : "unsaved")}";
                list.Add((name, () => PoppedOutShot(name, Settings(themeId: theme, profiles: saved ? SampleProfiles() : null),
                    title: "BEST OF 1990s UK GARAGE: two hours of old school classics, remastered and mixed",
                    pinned: saved, note: saved ? "Bring the video back before opening a browse-only profile." : null,
                    width: 760, height: 480)));
            }
        }
        foreach (var theme in Themes)
        {
            var name = $"M26-main-{theme}-760-notice";
            list.Add((name, () => MainShot(name, Settings(themeId: theme), width: 760, height: 480, prepare: w =>
            {
                w.ApplySourceToolbarLayout(760);
                w.ShowSourceNotice(MainWindow.ProfileDidNotPopOut);
            })));
        }
        list.Add(("M17-main-minimal-active-amber", () => MainShot("M17-main-minimal-active-amber",
            Settings(themeId: "minimal", profiles: SampleProfiles(), activeProfile: "Ambient playlist"))));
        list.Add(("M18-main-softglass-active-green", () => MainShot("M18-main-softglass-active-green",
            Settings(themeId: "soft-glass", profiles: SampleProfiles(), activeProfile: "Deep house 24/7"))));

        // Settings: every tab under every preset, then one-option variants.
        foreach (var theme in Themes)
        {
            foreach (var tab in Tabs)
            {
                list.Add(($"S-{theme}-{tab}", () => SettingsShot($"S-{theme}-{tab}", Settings(themeId: theme), tab)));
            }
        }
        list.Add(("S-sharp-intensity-0", () => SettingsShot("S-sharp-intensity-0", Settings(intensity: 0))));
        list.Add(("S-sharp-intensity-100", () => SettingsShot("S-sharp-intensity-100", Settings(intensity: 100))));
        list.Add(("S-softglass-corner-square", () => SettingsShot("S-softglass-corner-square", Settings(themeId: "soft-glass", corner: "square"))));
        list.Add(("S-sharp-corner-round", () => SettingsShot("S-sharp-corner-round", Settings(corner: "round"))));
        list.Add(("S-minimal-corner-small", () => SettingsShot("S-minimal-corner-small", Settings(themeId: "minimal", corner: "small"))));
        list.Add(("S-minimal-accent-crimson", () => SettingsShot("S-minimal-accent-crimson", Settings(themeId: "minimal", accent: "#E24A5B"))));
        list.Add(("S-softglass-accent-amber", () => SettingsShot("S-softglass-accent-amber", Settings(themeId: "soft-glass", accent: "#D69A2E"))));
        list.Add(("S-sharp-active-profile-context", () => SettingsShot("S-sharp-active-profile-context",
            Settings(profiles: SampleProfiles(), activeProfile: "Lo-fi mixes"),
            accentContext: "Editing the profile color for \"Lo-fi mixes\".")));
        list.Add(("S-sharp-stage-opacity-low", () => SettingsShot("S-sharp-stage-opacity-low",
            Settings(active: 0.60, idle: 0.45), tab: "stage")));
        foreach (var theme in Themes)
        {
            list.Add(($"S-{theme}-stage-focused", () => SettingsShot($"S-{theme}-stage-focused",
                Settings(themeId: theme, focused: true), tab: "stage")));
        }
        var barStays = Settings();
        barStays.Theme.StripAutoHide = false;
        list.Add(("S-sharp-stage-bar-stays", () => SettingsShot("S-sharp-stage-bar-stays", barStays, tab: "stage")));
        list.Add(("S-softglass-privacy-clear-unavailable", () => SettingsShot("S-softglass-privacy-clear-unavailable",
            Settings(themeId: "soft-glass"), tab: "privacy", browserReady: false)));
        list.Add(("S-sharp-invalid-hex", () => SettingsShot("S-sharp-invalid-hex", after: h =>
        {
            var hex = Find<TextBox>(h.Content, t => AutomationProperties.GetName(t) == "Hex accent color")!;
            hex.Text = "#2B";
            Save(h.Content, "S-sharp-invalid-hex");
        })));

        // Popout strip at several widths and options (the video area renders black).
        list.Add(("P01-popout-sharp-960", () => PlayerShot("P01-popout-sharp-960")));
        list.Add(("P02-popout-minimal-960", () => PlayerShot("P02-popout-minimal-960", settings: Settings(themeId: "minimal"))));
        list.Add(("P03-popout-softglass-960", () => PlayerShot("P03-popout-softglass-960", settings: Settings(themeId: "soft-glass"))));
        list.Add(("P04-popout-sharp-320", () => PlayerShot("P04-popout-sharp-320", width: 320, height: 180)));
        list.Add(("P05-popout-sharp-480", () => PlayerShot("P05-popout-sharp-480", width: 480, height: 270)));
        list.Add(("P06-popout-sharp-320-long-title", () => PlayerShot("P06-popout-sharp-320-long-title", width: 320, height: 180,
            prepare: p => p.SetStageTitle("BEST OF 1990s UK GARAGE / OLD SCHOOL CLASSICS MIX 2024"))));
        list.Add(("P07-popout-sharp-toggles", () => PlayerShot("P07-popout-sharp-toggles", prepare: p =>
        {
            ((ToggleButton)p.FindName("PinToggle")!).IsChecked = true;
            ((ToggleButton)p.FindName("PresentationToggle")!).IsChecked = true;
            ((ToggleButton)p.FindName("FadeToggle")!).IsChecked = false;
        })));
        list.Add(("P08-popout-softglass-480", () => PlayerShot("P08-popout-softglass-480", width: 480, height: 270,
            settings: Settings(themeId: "soft-glass"))));
        list.Add(("P09-popout-sharp-intensity-0", () => PlayerShot("P09-popout-sharp-intensity-0", settings: Settings(intensity: 0))));
        list.Add(("P10-popout-sharp-intensity-100", () => PlayerShot("P10-popout-sharp-intensity-100", settings: Settings(intensity: 100))));
        list.Add(("P12-popout-sharp-page-saved", () => PlayerShot("P12-popout-sharp-page-saved", prepare: p => p.ShowPageSaved(true))));
        // A long title beside the bar's full, middle and smallest button sets, under each preset.
        foreach (var theme in Themes)
        {
            foreach (var width in new[] { 320, 400, 640 })
            {
                var name = $"P11-popout-{theme}-{width}-title";
                list.Add((name, () => PlayerShot(name, width: width, height: 180, settings: Settings(themeId: theme),
                    prepare: p => p.SetStageTitle("BEST OF 1990s UK GARAGE: two hours of old school classics"))));
            }
        }
        // The line about something that does not work: the longest one with its button, and one without.
        foreach (var theme in Themes)
        {
            foreach (var width in new[] { 320, 640 })
            {
                var name = $"P13-popout-{theme}-{width}-line";
                list.Add((name, () => PlayerShot(name, width: width, height: 180, settings: Settings(themeId: theme), prepare: p =>
                {
                    p.StartBrowserForTests = () => Task.FromException(new InvalidOperationException("No browser here."));
                    _ = p.InitializePlayerAsync();
                })));
            }
        }
        list.Add(("P14-popout-sharp-line-without-button", () => PlayerShot("P14-popout-sharp-line-without-button", width: 480, height: 270,
            prepare: p => p.HandlePlayerProcessFailedForTests(CoreWebView2ProcessFailedKind.RenderProcessExited))));

        // Dialogs, each under all three presets.
        DialogShots("sharp-dark", "D-sharp");
        DialogShots("minimal", "D-minimal");
        DialogShots("soft-glass", "D-softglass");
        return list;

        void DialogShots(string theme, string prefix)
        {
            void Add(string dialog, Action<Window> open, Action<Window>? beforeCapture = null) => list.Add(
                ($"{prefix}-{dialog}", () => MainShot($"{prefix}-{dialog}", Settings(themeId: theme), after: h =>
                    DialogShot($"{prefix}-{dialog}", h.Host, () => open(h.Host), beforeCapture))));

            const string mix = "https://www.youtube.com/watch?v=dQw4w9WgXcQ&list=RDdQw4w9WgXcQ";
            var popoutPlace = new PlacementData { X = 120, Y = 120, Width = 1440, Height = 810, DpiScale = 1.5 };

            void Edit(string dialog, Profile profile, Action<Window>? beforeCapture = null) => Add(dialog,
                owner => ProfileDialogs.AskEdit(owner, new EditProfileRequest(
                    profile, "#2BAED0", DefaultFocused: false, DefaultTopmost: false,
                    OpenPopoutPlace: popoutPlace, DefaultPlace: popoutPlace, AccentPreview: null,
                    ConfirmDelete: _ => false)),
                beforeCapture);

            Edit("edit-profile", new Profile
            {
                Name = "Lo-fi mixes", Url = mix, AccentColor = "#E24A5B", Presentation = "focused", Topmost = true,
                Bounds = popoutPlace,
            });
            Edit("edit-profile-custom-color", new Profile { Name = "Lo-fi mixes", Url = mix, AccentColor = "#C86BD6" });
            Edit("edit-profile-no-color", new Profile { Name = "Deep house 24/7", Url = mix });
            Edit("edit-profile-error", new Profile { Name = "Deep house 24/7", Url = mix }, dialog =>
            {
                Find<TextBox>(dialog)!.Text = "";
                Click(dialog, "Save");
            });

            void SaveAs(string dialog, PopoutSnapshot? popout, string? updatable,
                Action<Window>? beforeCapture = null) => Add(dialog,
                owner => ProfileDialogs.AskSave(owner, new SaveProfileRequest(
                    mix, "Slowdown 24/7 \u2014 lo-fi beats to relax/study to", "Slowdown 24/7", "#2BAED0", "#2BAED0",
                    popout, updatable, (_, _) => true)),
                beforeCapture);

            SaveAs("save-profile", new PopoutSnapshot(true, popoutPlace), "Lo-fi mixes");
            SaveAs("save-profile-long-name", new PopoutSnapshot(false, popoutPlace), SampleProfiles()[^1].Name);
            SaveAs("save-profile-no-popout", null, null);
            SaveAs("save-profile-error", null, null, dialog =>
            {
                Find<TextBox>(dialog)!.Text = "";
                Click(dialog, "Save");
            });
            Add("confirm-overwrite", owner => Prompt.AskConfirm(owner, "Overwrite profile?",
                "A profile named \"Lo-fi mixes\" already exists. Overwrite it?", "Overwrite"));
            Add("confirm-delete", owner => Prompt.AskConfirm(owner, "Delete profile?",
                "Delete the profile \"Lo-fi mixes\"? This can't be undone.", "Delete", danger: true));
            Add("confirm-reset", owner => Prompt.AskConfirm(owner, PrivacyService.ResetConfirmTitle,
                PrivacyService.ResetConfirmBody, PrivacyService.ResetConfirmButton));
            Add("confirm-clear", owner => Prompt.AskConfirm(owner, PrivacyService.ClearConfirmTitle,
                PrivacyService.ClearConfirmBody, PrivacyService.ClearConfirmButton, danger: true));
            Add("info-not-written", owner => Prompt.ShowInfo(owner, "Not saved", SettingsService.NotWritten));
            Add("info-not-written-yet", owner => Prompt.ShowInfo(owner, "Not saved", SettingsService.NotWrittenYet));
            Add("info-not-saved-this-session",
                owner => Prompt.ShowInfo(owner, "Not saved", SettingsService.NotSavedThisSession));
        }
    }

    /// <returns>False when no shot matches the prefix.</returns>
    private static bool RenderShots(string output, string? only)
    {
        var renders = Path.Combine(output, "renders");
        Directory.CreateDirectory(renders);
        _outputDirectory = renders;

        var shots = Shots()
            .Where(shot => only is null || shot.Name.StartsWith(only, StringComparison.Ordinal))
            .ToList();
        if (shots.Count == 0)
        {
            Console.Error.WriteLine($"No shot starts with '{only}'.");
            return false;
        }

        var failed = 0;
        Console.WriteLine($"Renders ({shots.Count})");
        foreach (var (name, run) in shots)
        {
            try
            {
                run();
                Console.WriteLine($"  {name}.png");
            }
            catch (Exception ex)
            {
                failed++;
                _failures++;
                Console.WriteLine($"  FAILED {name}: {ex.GetType().Name}: {ex.Message}");
            }
        }
        Console.WriteLine($"{shots.Count - failed} of {shots.Count} renders written to {renders}");
        Console.WriteLine();
        return true;
    }
}
