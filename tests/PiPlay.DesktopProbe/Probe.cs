using System.IO;
using System.Reflection;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;
using PiPlay;

using PiPlay.Models;
using PiPlay.Services;

internal static partial class Program
{
    static string Bunny => Offline ? One : "aqz-KE-bpKQ";
    static string Sintel => Offline ? Two : "eRsGyueVLvQ";
    static string s_out = "", s_log = "";
    static int s_failed;

    [STAThread]
    static int Main(string[] a)
    {
        if (a is ["cover"]) return new Application().Run(new Window { Title = "cover", Left = 0, Top = 0, Width = 1500, Height = 1000, ShowActivated = true });
        if (a.Length > 0)
        {
            var outDir = Path.GetFullPath(a[0]); Directory.CreateDirectory(outDir);
            var log = Path.Combine(outDir, "log.txt"); File.Delete(log); File.Delete(Path.Combine(outDir, "record.txt"));
            Environment.SetEnvironmentVariable("PROBE_OUT", outDir); Environment.SetEnvironmentVariable("PROBE_SCENARIO", a.Length > 1 ? a[1] : "profiles");
            var code = Native.RunOnHiddenDesktop(Environment.ProcessPath!, "", a.Length > 1 && a[1] is "live-long" or "offline" ? 1_200_000 : a.Length > 1 && (a[1].StartsWith("live") || a[1] is "watch" or "view" or "fail" or "hide") ? 480_000 : 240_000);
            if (File.Exists(log)) Console.Write(File.ReadAllText(log));
            Console.WriteLine($"exit {code}");
            return code;
        }

        s_out = Environment.GetEnvironmentVariable("PROBE_OUT")!; s_log = Path.Combine(s_out, "log.txt");
        // Only the second half of the restart check reuses data. Never seed an inherited profile.
        var root = Wanted == "next-start"
            ? Environment.GetEnvironmentVariable("PROBE_DATA") ?? throw new InvalidOperationException("Missing restart data.")
            : Path.Combine(s_out, "data-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        Environment.SetEnvironmentVariable("PIPLAY_DATA_ROOT", root);
        Environment.SetEnvironmentVariable("PIPLAY_CHANNEL", "Default");
        try
        {
            Native.OwnPointer(); if (Wanted == "next-start") WatchForQuestions(); else Seed();
            var app = new App(); app.InitializeComponent();
            app.DispatcherUnhandledException += (_, e) => { Say("UNHANDLED " + e.Exception); s_failed++; };
            // The app's own environment, made here with one more switch: no sound, from the first moment.
            var frame = new DispatcherFrame();
            var muted = MuteAsync(frame);
            if (!muted.IsCompleted) Dispatcher.PushFrame(frame);
            muted.GetAwaiter().GetResult(); // Do not let the app create an ordinary browser on setup failure.
            EventManager.RegisterClassHandler(typeof(Window), FrameworkElement.LoadedEvent, new RoutedEventHandler((w, _) =>
            {
                foreach (var (name, page) in new[] { ("Browser", "Source"), ("Player", "Popout") })
                    if (((FrameworkElement)w).FindName(name) is WebView2 v) v.CoreWebView2InitializationCompleted += (_, _) =>
                    {
                        if (v.CoreWebView2 is not { } c) return; c.IsMuted = true; if (Offline) Serve(c, page); Record(c, page);
                        if (page == "Source") c.CookieManager.AddOrUpdateCookie(c.CookieManager.CreateCookie("SOCS", "CAI", ".youtube.com", "/"));   // the cookie question: declined
                    };
            }));
            app.Startup += (_, _) => app.Dispatcher.InvokeAsync(async () =>
            {
                try { if (!await Until(() => app.MainWindow is MainWindow, 40_000)) { Check("the main window opens", false); return; } s_main = (MainWindow)app.MainWindow; WatchPiPlaysWrites(); await Scenario(); } catch (Exception ex) { Say("PROBE FAILED " + ex); s_failed++; }
                finally { app.Shutdown(); }   // closing the main window ends the app too, before anything after it runs
            }, DispatcherPriority.ApplicationIdle);
            if (Wanted.StartsWith("locked-")) HoldSettings();
            app.Run(); s_afterwards();
            var appLog = Path.Combine(root, "logs", "piplay.log");
            if (File.Exists(appLog)) foreach (var l in ReadShared(appLog).Where(l => l.Contains("ERROR") || l.Contains("WARN"))) Say("     app log: " + l);
            SayFollows(); SaySpeeds(); if (!Offline) SayAds();
            File.AppendAllLines(Path.Combine(s_out, "record.txt"), s_seen.OrderBy(x => x.At).Select(x => $"{DateTimeOffset.FromUnixTimeMilliseconds(x.At).LocalDateTime:HH:mm:ss.fff}  {x.Page,-9} {x.What,-34} {x.State}"));
            Say($"{s_failed} failed, {s_notTested} not tested"); return s_failed;
        }
        catch (Exception ex) { Say("PROBE FAILED " + ex); return 99; }
    }

    static async Task MuteAsync(DispatcherFrame frame)
    {
        try
        {
            Directory.CreateDirectory(AppPaths.WebView2UserDataDir);
            var env = await CoreWebView2Environment.CreateAsync(null, AppPaths.WebView2UserDataDir, new CoreWebView2EnvironmentOptions("--autoplay-policy=no-user-gesture-required --mute-audio" + (Offline ? " --host-resolver-rules=\"MAP * ~NOTFOUND\"" : "")));
            typeof(WebViewEnvironmentService).GetField("_environment", BindingFlags.NonPublic | BindingFlags.Instance)!.SetValue(App.SharedWebViewEnvironment, env);
        }
        finally { frame.Continue = false; }
    }

    static readonly object s_logLock = new();
    static void Say(string line) { if (Offline) line = line.Length > 5 && line[..5] is "ok   " or "FAIL " or "     " ? line[..5] + "OFFLINE " + line[5..] : "OFFLINE " + line; lock (s_logLock) File.AppendAllText(s_log, $"{DateTime.Now:HH:mm:ss.f} {line}{Environment.NewLine}"); }
    static void Check(string what, bool ok, object? detail = null) { Say($"{(ok ? "ok  " : "FAIL")} {what}{(detail is null ? "" : $"   [{detail}]")}"); if (ok) return; s_failed++; SayRecord(Math.Max(s_since, Ms - 12_000)); }

    static MainWindow s_main = null!;
    static T Named<T>(string name) where T : class => (T)s_main.FindName(name);
    static AppSettings Settings => (AppSettings)typeof(MainWindow).GetField("_settings", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(s_main)!;
    static PlayerWindow? Player => (PlayerWindow?)typeof(MainWindow).GetField("_player", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(s_main);
    static IntPtr Hwnd(Visual v) => PresentationSource.FromVisual(v) is HwndSource s ? s.Handle : IntPtr.Zero;

    static async Task<bool> Until(Func<bool> done, int ms)
    {
        for (var waited = 0; waited < ms; waited += 50) { if (done()) return true; await Task.Delay(50); }
        return done();
    }

    // --- input as Windows delivers it: to the window that has captured the mouse in that input queue, else to the one under the pointer ---
    static async Task Mouse(Native.POINT at, uint message, int buttons, bool left)
    {
        if (message != 0x200 && s_refused) { s_refused = message != 0x202; return; }
        Native.Pointer(at.X, at.Y); var under = Native.WindowFromPoint(at); var captured = Native.CaptureSeenBy(under); var target = captured != IntPtr.Zero ? captured : under;
        s_target = $"{Native.ClassOf(target).Split('[')[0]}{(captured != IntPtr.Zero && captured != under ? " (captured; under the pointer: " + Native.ClassOf(under).Split('[')[0] + ")" : "")}";
        if (message == 0x201 && IsYouTubes(target, $"a press at {at.X},{at.Y}")) { s_refused = true; return; }
        Native.Button(left);
        var p = at; Native.ScreenToClient(target, ref p);
        Native.PostMessageW(target, message, buttons, (p.Y << 16) | (p.X & 0xFFFF));
        await Task.Delay(45);
    }
    static string s_target = "";
    static bool s_refused;   // the press of a click, and so its release
    static async Task ClickAt(int x, int y)
    {
        var at = new Native.POINT { X = x, Y = y };
        await Mouse(at, 0x200, 0, false); await Mouse(at, 0x201, 1, true); var went = s_target; await Mouse(at, 0x202, 0, false); s_target = went; await Task.Delay(130);
    }
    static Task Click(FrameworkElement e)
    {
        var c = e.PointToScreen(new Point(e.ActualWidth / 2, e.ActualHeight / 2)); return ClickAt((int)c.X, (int)c.Y);
    }
    static async Task Press(Key key)
    {
        var vk = (uint)KeyInterop.VirtualKeyFromKey(key); var scan = Native.MapVirtualKeyW(vk, 0);
        var extended = key is Key.Up or Key.Down or Key.Left or Key.Right or Key.Home or Key.End ? 1u << 24 : 0;
        var focus = Native.GetFocus(); if (focus == IntPtr.Zero) { Say("     (no Win32 focus for the key " + key + ")"); focus = Hwnd(s_main); }
        if (IsYouTubes(focus, "the key " + key)) return;
        if (Native.LetGo() is { Length: > 0 } stray) Say($"     held on the real keyboard as this run began, and let go here: {string.Join(", ", stray.Select(KeyInterop.KeyFromVirtualKey))}");
        Native.PostMessageW(focus, 0x100, (IntPtr)vk, (IntPtr)(1u | scan << 16 | extended));
        await Task.Delay(30);
        Native.PostMessageW(focus, 0x101, (IntPtr)vk, unchecked((IntPtr)(int)(1u | scan << 16 | extended | 0xC0000000)));
        await Task.Delay(90);
    }

    static string Focused() => Keyboard.FocusedElement switch
    {
        null => "nothing",
        ListBoxItem i => "row " + i.Content,
        FrameworkElement f => $"{f.GetType().Name} {f.Name}".Trim(),
        var o => o.GetType().Name,
    };

    static void Shot(string name, FrameworkElement e)
    {
        var dpi = VisualTreeHelper.GetDpi(e); var w = (int)(e.ActualWidth * dpi.DpiScaleX); var h = (int)(e.ActualHeight * dpi.DpiScaleY);
        if (w < 1 || h < 1) return;
        var bmp = new RenderTargetBitmap(w, h, dpi.PixelsPerInchX, dpi.PixelsPerInchY, PixelFormats.Pbgra32); bmp.Render(e); Save(name, bmp);
    }
    /// <summary>A whole window as Windows draws it, with the page in it.</summary>
    static void WindowShot(string name, IntPtr window) { if (Native.Picture(window) is { } picture) Save(name, picture); }
    static void Save(string name, BitmapSource picture) { var png = new PngBitmapEncoder(); png.Frames.Add(BitmapFrame.Create(picture)); using var f = File.Create(Path.Combine(s_out, name + ".png")); png.Save(f); }

    static void Seed()
    {
        var seed = new AppSettings
        {
            LastUrl = $"https://www.youtube.com/watch?v={Bunny}" + (Wanted is "start" ? "&t=60s" : ""),
            Profiles =
            [
                new Profile { Name = "Bunny", Url = $"https://www.youtube.com/watch?v={Bunny}", AccentColor = "#2DB57F" },
                new Profile { Name = "Sintel", Url = $"https://www.youtube.com/watch?v={Sintel}", AccentColor = "#E24A5B", Topmost = true, Bounds = Place(300, 200, 800, 450) },
                new Profile { Name = "Channel", Url = "https://www.youtube.com/@BlenderOfficial" },
            ],
        };
        seed.Player.Topmost = false; seed.Player.Placement = Place(100, 100, 640, 360);
        seed.MainWindow.Placement = Place(60, 60, 1770, 1050);
        seed.AutoPopout = Wanted is "start" or "changed";
        new SettingsService().Save(seed);
    }

    /// <summary>What a scenario checks once the app has gone.</summary>
    static Action s_afterwards = () => { };

    static async Task Scenario()
    {
        s_main.Activate();
        await (Wanted switch { "offline-popout" => PopoutScenario(), _ when Offline => OfflineScenario(), "popout" => PopoutScenario(), "shorts" => ShortsScenario(), "settings" => SettingsScenario(), "controls" => ControlsScenario(), "panel" => PanelScenario(), "window" => WindowScenario(), "watch" => WatchScenario(), "race" => RaceScenario(), "start" => StartScenario(), "position" => PositionScenario(), "ad" => AdScenario(), "real-ad" => RealAdScenario(), "real-ad-60" => RealAdScenario(start: 60), "begin" => BeginScenario(), "picked" => PickedScenario(), "changed" => ChangedScenario(), "emptied" => EmptiedScenario(), "next-start" => NextStartScenario(), "live" or "live-locked" or "live-young" or "live-long" => LiveScenario(), "live-back" or "live-back-locked" or "live-back-young" => LiveBackScenario(), "live-begin" => LiveBeginScenario(), "live-far" => LiveFarScenario(), "small" => SmallScenario(), "hide" => HideScenario(), "fail" => FailScenario(), "view" => ViewScenario(), "locked-continue" or "locked-retry" or "locked-cancel" => LockedScenario(), _ => ProfileScenario() });
        s_main.Close();
    }

    static async Task ProfileScenario()
    {
        var browser = Named<WebView2>("Browser");
        if (!await Until(() => browser.CoreWebView2 is not null, 12_000))
        {
            Check("the browser starts", false);
            Say($"     my thread is on {Native.DesktopOf(Native.GetCurrentThreadId())}");
            foreach (var p in System.Diagnostics.Process.GetProcessesByName("msedgewebview2").Where(p => p.StartTime > System.Diagnostics.Process.GetCurrentProcess().StartTime))
                Say($"     browser process {p.Id}: " + string.Join(", ", p.Threads.Cast<System.Diagnostics.ProcessThread>().Select(t => Native.DesktopOf((uint)t.Id)).Distinct()));
            return;
        }
        Check("the browser starts", true);
        if (browser.CoreWebView2 is { } core) core.IsMuted = true;
        Check("the page is there", await Until(() => browser.CoreWebView2?.Source.Contains(Bunny) == true, 20_000), browser.CoreWebView2?.Source);
        await Task.Delay(2500);
        Say($"     window active={s_main.IsActive}, focus={Focused()}, win32 focus={(Native.GetFocus() == IntPtr.Zero ? "none" : "yes")}");

        var button = Named<Button>("ProfilesButton"); var popup = Named<Popup>("ProfilesPopup"); var panel = Named<Control>("ProfilePanel");
        var list = (ListBox)panel.FindName("List");
        string? Row() => list.SelectedItem?.ToString();
        var star = Named<Button>("SaveProfileButton");
        Check("the star knows this page is saved", (string)star.ToolTip == "Saved. Edit this profile", star.ToolTip);

        // Mouse.
        browser.Focus(); await Task.Delay(200);
        Say($"     focus before the click: {Focused()}");
        await Click(button);
        Check("a click opens the panel", popup.IsOpen);
        await Task.Delay(150);
        var popupWindow = Hwnd(panel); Native.GetWindowRect(popupWindow, out var pr); Native.GetWindowRect(Hwnd(s_main), out var mr);
        var br = button.PointToScreen(new Point(0, button.ActualHeight));
        Say($"     panel window {pr}, main window {mr}, button's lower left {br.X:0},{br.Y:0}, visible={Native.IsWindowVisible(popupWindow)}, own window={popupWindow != Hwnd(s_main)}");
        Check("the keyboard is in the list, on the active row", Focused().StartsWith("row"), Focused());
        Shot("panel", panel);

        await Press(Key.Up); await Press(Key.Up);
        Check("arrows move the highlight and open nothing", popup.IsOpen && Settings.ActiveProfileName is null && Player is null, $"row {Row()}, active {Settings.ActiveProfileName ?? "none"}");
        await Press(Key.Home); Check("Home goes to the first row", Row() == "Bunny", Row());
        await Press(Key.End); Check("End goes to the last row", Row() == "No profile", Row());
        await Press(Key.S); Check("a letter finds a name", Row() == "Sintel", $"{Row()}, modifiers {Keyboard.Modifiers}");

        await Click(button);
        await Task.Delay(250);
        Check("a click on the button closes the panel and leaves it closed", !popup.IsOpen, $"focus {Focused()}");

        await Click(button); Check("it opens again", popup.IsOpen);
        var page = browser.PointToScreen(new Point(browser.ActualWidth * 0.8, browser.ActualHeight * 0.8));
        await ClickAt((int)page.X, (int)page.Y); await Task.Delay(400);
        Check("a click on the page closes the panel", !popup.IsOpen, $"the press went to {s_target}; focus {Focused()}");
        if (popup.IsOpen) { await Press(Key.Escape); await Task.Delay(200); }

        await Click(button);
        Native.ReleaseCapture(); await Task.Delay(300);   // what Windows does when another program comes to the front
        Check("losing the mouse to another program closes the panel", !popup.IsOpen);
        if (popup.IsOpen) { await Press(Key.Escape); await Task.Delay(200); }

        // Keyboard.
        button.Focus(); await Task.Delay(100);
        await Press(Key.F4); Check("F4 opens the panel", popup.IsOpen);
        await Press(Key.Escape); Check("Escape closes it and returns to the button", !popup.IsOpen && button.IsKeyboardFocused, Focused());
        await Press(Key.Down); Check("Down opens the panel", popup.IsOpen);

        // Open a playable profile with its own window.
        await Press(Key.S); Check("the highlight is on Sintel", Row() == "Sintel", Row());
        await Press(Key.Enter);
        Check("Enter closes the panel and makes the profile active", !popup.IsOpen && Settings.ActiveProfileName == "Sintel", Settings.ActiveProfileName);
        Check("its Popout opens", await Until(() => Player is { IsLoaded: true }, 30_000));
        await Mute(); await Task.Delay(2500);
        Say($"     Popout at {Where()}, on top={Player?.Topmost}");
        Check("in its own window, pinned as its row says", Near(Where(), 300, 200, 800, 450) && Player!.Topmost, Where());
        Shot("source-card", s_main);

        // To a profile without its own window: back to the default one.
        await Click(button); Check("the panel opens while a Popout is out", popup.IsOpen);
        Shot("panel-popped-out", panel);
        await Press(Key.B); await Press(Key.Enter); await Task.Delay(1500);
        Check("Bunny takes the Popout over in the default window", Near(Where(), 100, 100, 640, 360) && !Player!.Topmost, $"{Where()}, on top={Player?.Topmost}");
        Check("Sintel keeps its window", Near(Rect(Settings.Profiles[1].Bounds), 300, 200, 800, 450), Rect(Settings.Profiles[1].Bounds));

        // Leave it somewhere else, go to Sintel, leave that somewhere else, close.
        Move(180, 160, 700, 394); await Task.Delay(400);
        await Click(button); await Press(Key.S); await Press(Key.Enter); await Task.Delay(1500);
        Check("the default window learned where it was left", Near(Rect(Settings.Player.Placement), 180, 160, 700, 394), Rect(Settings.Player.Placement));
        Check("Sintel opens in its own window again", Near(Where(), 300, 200, 800, 450), Where());
        Move(70, 800, 520, 293); await Task.Delay(400);
        var bring = Named<Button>("PlaceholderBringBackButton");
        Native.GetWindowRect(Hwnd(Player!), out var pop); Say($"     Popout now at {pop}"); await Click(bring);
        Check("Bring video back closes the Popout", await Until(() => Player is null, 15_000));
        await Task.Delay(800);
        var stored = new SettingsService().Load();
        Check("Sintel's window is stored where it was left", Near(Rect(stored.Profiles[1].Bounds), 70, 800, 520, 293), Rect(stored.Profiles[1].Bounds));
        Check("the default window is not", Near(Rect(stored.Player.Placement), 180, 160, 700, 394), Rect(stored.Player.Placement));
        Check("Sintel's pin is still its own", stored.Profiles[1].Topmost == true && !stored.Player.Topmost);
    }

    static IEnumerable<string> ReadShared(string path) { using var s = new StreamReader(new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite)); while (s.ReadLine() is { } l) yield return l; }
    static async Task Mute() { await Until(() => (Player?.FindName("Player") as WebView2)?.CoreWebView2 is not null, 10_000); if ((Player?.FindName("Player") as WebView2)?.CoreWebView2 is { } c) c.IsMuted = true; }
    static void Move(int x, int y, int w, int h) => Native.SetWindowPos(Hwnd(Player!), IntPtr.Zero, x, y, w, h, 0x0014);
    static PlacementData Place(int x, int y, int w, int h) => new() { X = x, Y = y, Width = w, Height = h, DpiScale = 1 };
    static string Rect(PlacementData? p) => p is null ? "none" : $"{p.X},{p.Y} {p.Width}x{p.Height} @{p.DpiScale}";
    static string Where() { if (Player is null) return "no Popout"; Native.GetWindowRect(Hwnd(Player), out var r); return r.ToString(); }
    static bool Near(string rect, int x, int y, int w, int h)
    {
        var n = System.Text.RegularExpressions.Regex.Matches(rect, @"-?\d+").Select(m => int.Parse(m.Value)).Take(4).ToArray();
        return n.Length == 4 && Math.Abs(n[0] - x) <= 2 && Math.Abs(n[1] - y) <= 2 && Math.Abs(n[2] - w) <= 2 && Math.Abs(n[3] - h) <= 2;
    }
}
