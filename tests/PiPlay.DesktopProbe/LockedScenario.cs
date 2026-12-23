using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Windows;
using System.Windows.Controls.Primitives;
using System.Windows.Interop;
using PiPlay;
using PiPlay.Services;

/// <summary>PiPlay starts while another program has settings.json. A second thread answers the question, as a person would.</summary>
internal static partial class Program
{
    static FileStream? s_held;
    static byte[] s_settingsBefore = [];
    static bool s_asked, s_sourceOpened;
    static string LockedAnswer => Environment.GetEnvironmentVariable("PROBE_SCENARIO")!["locked-".Length..];
    static string HandedOver => $"https://www.youtube.com/watch?v={Sintel}";

    static void HoldSettings()
    {
        var dispatcher = System.Windows.Threading.Dispatcher.CurrentDispatcher;
        s_afterwards = AfterLocked;
        EventManager.RegisterClassHandler(typeof(MainWindow), FrameworkElement.LoadedEvent,
            new RoutedEventHandler((_, _) => s_sourceOpened = true));
        s_settingsBefore = File.ReadAllBytes(AppPaths.SettingsFile);
        s_held = new FileStream(AppPaths.SettingsFile, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
        var ui = Native.GetCurrentThreadId(); var clock = Stopwatch.StartNew();
        new Thread(() =>
        {
            try
            {
                var box = IntPtr.Zero;
                while (box == IntPtr.Zero && clock.ElapsedMilliseconds < 30_000) { Thread.Sleep(20); box = Native.WindowsOf(ui).FirstOrDefault(w => Native.ClassOf(w) == "#32770" && Native.IsWindowVisible(w)); }
                Check("PiPlay asks about the settings", box != IntPtr.Zero, $"{clock.ElapsedMilliseconds} ms after the start"); if (box == IntPtr.Zero) return;
                s_asked = true; Thread.Sleep(400);
                foreach (var part in Native.ChildrenOf(box)) Say($"     {Native.ClassOf(part)} \"{Native.TextOf(part).Replace("\n", " / ")}\"{(part == Native.FocusSeenBy(box) ? "  (has the keyboard)" : "")}");
                WindowShot("question", box);

                var pipe = (string)typeof(App).GetProperty("PipeName", BindingFlags.NonPublic | BindingFlags.Static)!.GetValue(null)!;
                HandoffOutcome Launch(string? link) => SingleInstancePipeTransport.SendOnceAsync(pipe, HandoffRequest.Create(link), CancellationToken.None).GetAwaiter().GetResult();

                try
                {
                    var helper = dispatcher.Invoke(OpenHelper);
                    try { CheckCoveredLaunch(box, () => Launch(null)); }
                    finally { dispatcher.Invoke(helper.Dispose); }
                }
                catch (Exception ex) { Check("SETUP FAILED testing the covered question", false, ex); }

                var sent = Launch(HandedOver);
                Check("a second launch hands over a link", sent == HandoffOutcome.Applied, $"{sent}, {HandedOver}");

                if (LockedAnswer == "retry") s_held.Dispose();
                var id = LockedAnswer switch { "retry" => 10, "continue" => 11, _ => 2 };
                var button = Native.GetDlgItem(box, id);
                Say($"     answer {LockedAnswer}");
                if (button == IntPtr.Zero || !Native.PostMessageW(box, 0x111, id, button))
                    Check("SETUP FAILED answering the question", false);
            }
            catch (Exception ex) { Check("the question can be answered", false, ex); }
        }) { IsBackground = true }.Start();
    }

    static HwndSource OpenHelper()
    {
        // As in SecondLaunchTests, put an ownerless helper above the other windows, off screen.
        // Windows sometimes supplies one itself. Without it even the old code can find the question.
        const int noActivate = 0x08000000, toolWindow = 0x80, topmost = 0x8, popup = unchecked((int)0x80000000), visible = 0x10000000;
        var helper = new HwndSource(new HwndSourceParameters("helper", 10, 10)
        {
            PositionX = -32000, PositionY = -32000, WindowStyle = popup | visible,
            ExtendedWindowStyle = noActivate | toolWindow | topmost
        });
        Say($"     off-screen helper {helper.Handle}");
        return helper;
    }

    static void CheckCoveredLaunch(IntPtr box, Func<HandoffOutcome> launch)
    {
        using var other = Process.Start(new ProcessStartInfo(Environment.ProcessPath!, "cover") { UseShellExecute = false })!;
        try
        {
            bool ItsWindow(IntPtr w) => Native.GetWindowThreadProcessId(w, out var pid) != 0 && pid == other.Id;
            var cover = IntPtr.Zero;
            for (var i = 0; i < 100 && !other.HasExited; i++)
            {
                cover = Native.FrontToBack().FirstOrDefault(w => ItsWindow(w) && Native.TextOf(w) == "cover");
                if (cover != IntPtr.Zero) break;
                Thread.Sleep(50);
            }

            // Wait out the other program's startup, then put its window over the entire question on any display.
            Thread.Sleep(600);
            if (!ItsWindow(cover) || !Native.GetWindowRect(box, out var r) ||
                !Native.SetWindowPos(cover, IntPtr.Zero, r.L - 50, r.T - 50, r.R - r.L + 100, r.B - r.T + 100, 0x10))
                throw new InvalidOperationException($"Could not place cover {cover} of process {other.Id} over {box}.");

            var middle = new Native.POINT { X = (r.L + r.R) / 2, Y = (r.T + r.B) / 2 };
            IntPtr Front() => Native.FrontToBack().FirstOrDefault(w => w == box || w == cover);
            using var self = Process.GetCurrentProcess();
            var chosen = self.MainWindowHandle;
            var windows = $"cover {cover} (pid {other.Id}), question {box} (pid {Environment.ProcessId}), Process.MainWindowHandle {chosen}";
            if (chosen == box || chosen == IntPtr.Zero)
                throw new InvalidOperationException($"No separate helper window: {windows}.");
            var atCenter = Native.WindowFromPoint(middle);
            if (!Native.GetWindowRect(cover, out var c) || c.L > r.L || c.T > r.T || c.R < r.R || c.B < r.B ||
                Front() != cover || !Native.IsWindowVisible(box) || !ItsWindow(atCenter))
                throw new InvalidOperationException($"Not covered: {windows}, {c} over {r}, in front {Front()}, center {atCenter}.");
            Say($"     the question is covered: {windows}, {c} over {r}");
            var outcome = launch();
            Thread.Sleep(200);
            if (!ItsWindow(cover) || !Native.IsWindowVisible(cover)) throw new InvalidOperationException("Lost the cover.");
            var front = Front();
            Check("a second launch brings the question to the front", outcome == HandoffOutcome.Applied && front == box,
                $"{outcome}, in front: {front}");
        }
        finally
        {
            if (!other.HasExited) other.Kill();
            other.WaitForExit(5000);
        }
    }

    static async Task LockedScenario()
    {
        if (LockedAnswer == "cancel") return;
        var auto = Named<ToggleButton>("AutoToggle"); var profiles = Settings.Profiles.Count; var retry = LockedAnswer == "retry";
        Say($"     the window opened with {profiles} profiles, Auto {auto.IsChecked}");
        Check(retry ? "the profiles are there" : "the window opens without the profiles", retry ? profiles == 3 : profiles == 0);
        var browser = Named<Microsoft.Web.WebView2.Wpf.WebView2>("Browser");
        Check("the handed-over link opens", await Until(() => browser.CoreWebView2?.Source == HandedOver, 20_000), browser.CoreWebView2?.Source);
        s_held!.Dispose();   // from here on nothing but PiPlay itself keeps the file as it is
        await Click(Named<ToggleButton>("PinToggle")); Check("Pin works", s_main.Topmost);
        if (!retry) Check("and the file is as it was", File.ReadAllBytes(AppPaths.SettingsFile).SequenceEqual(s_settingsBefore));
    }

    /// <summary>After the app has gone.</summary>
    static void AfterLocked()
    {
        s_held!.Dispose(); var after = File.ReadAllBytes(AppPaths.SettingsFile); var left = new SettingsService().Load();
        Say($"     left: {left.Profiles.Count} profiles, pinned {left.MainWindow.Topmost}, files: {string.Join(", ", Directory.GetFiles(AppPaths.Root).Select(Path.GetFileName))}");
        Check("the question was asked", s_asked);
        Check(LockedAnswer == "cancel" ? "no Source opened" : "the Source opened", s_sourceOpened == (LockedAnswer != "cancel"));
        Check("the original profiles survive", left.Profiles.Select(p => p.Name).SequenceEqual(["Bunny", "Sintel", "Channel"]));
        Say($"     settings: {s_settingsBefore.Length} bytes before, {after.Length} after");
        if (LockedAnswer == "retry") Check("Pin was saved", left.MainWindow.Topmost && !after.SequenceEqual(s_settingsBefore));
        else Check("the file is byte for byte as it was", after.SequenceEqual(s_settingsBefore));
    }
}
