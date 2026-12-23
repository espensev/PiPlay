using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using Microsoft.Web.WebView2.Wpf;
using PiPlay.Services;

/// <summary>Another program edits settings.json while a pinned Popout lies over the main window: PiPlay keeps that file, and says so in front. Without the file it saves again.</summary>
internal static partial class Program
{
    static async Task ChangedScenario()
    {
        var browser = Named<WebView2>("Browser"); var auto = Named<ToggleButton>("AutoToggle"); var pin = Named<ToggleButton>("PinToggle");
        Check("Auto opens the Popout", auto.IsChecked == true && await Until(() => Player is { IsLoaded: true }, 25_000)); if (Player is null) return;
        var p = Player; await Mute(); await JsUntil(PageOf(p), Plays, 15_000);
        // Over the middle of the main window, where a message of the main window opens.
        Native.SetWindowPos(Hwnd(p), IntPtr.Zero, 400, 250, 1000, 600, 0x14); await Task.Delay(400);
        var popoutPin = (FrameworkElement)p.FindName("PinToggle"); await Hover(popoutPin); await Click(popoutPin); Check("the Popout is pinned", p.Topmost && !s_main.Topmost);

        var edited = File.ReadAllText(AppPaths.SettingsFile).Replace("\"Bunny\"", "\"Renamed by hand\""); File.WriteAllText(AppPaths.SettingsFile, edited);
        await Click(auto);   // off, which PiPlay saves at once
        Check("PiPlay says that it stopped saving", auto.IsChecked == false && await Until(() => Dialog() is { IsLoaded: true }, 5_000), Dialog()?.Title); if (Dialog() is not { } message) return;
        await Task.Delay(500); var says = string.Join(" / ", All<TextBlock>(message).Where(t => t.IsVisible).Select(t => t.Text)); Check("and what helps", says.Contains(SettingsService.NotSavedOverAnother), says); Shot("changed-message", message);
        var front = Native.FrontToBack().First(w => w == Hwnd(message) || w == Hwnd(p));
        Check("the message lies in front of the Popout", front == Hwnd(message), $"on top: Popout {p.Topmost}, main window {s_main.Topmost}, message {message.Topmost}");
        await Press(System.Windows.Input.Key.Enter); Check("Enter closes it", await Until(() => Dialog() is null, 3_000));

        p.Close(); await Until(() => Player is null, 8_000); await Task.Delay(500); await Click(pin); await Task.Delay(800);
        Check("it is said once", s_main.Topmost && Dialog() is null, $"pinned {s_main.Topmost}, {Dialog()?.Title ?? "no message"}");
        Check("the edited file is byte for byte as it was", File.ReadAllText(AppPaths.SettingsFile) == edited);

        // One of the two ways out that the message names. A file that has only just gone may be one that is being replaced.
        File.Delete(AppPaths.SettingsFile); await Click(pin); await Task.Delay(800); await Click(pin); await Task.Delay(400);
        Check("without that file PiPlay saves again", File.Exists(AppPaths.SettingsFile) && Dialog() is null, Dialog()?.Title);
        s_afterwards = () => { var left = new SettingsService().Load(); Check("with its own profiles and the last change", left.Profiles.Any(x => x.Name == "Bunny") && left.MainWindow.Topmost, $"{string.Join(", ", left.Profiles.Select(x => x.Name))}, pinned {left.MainWindow.Topmost}"); };
    }

    /// <summary>Another program empties settings.json and still has it open while PiPlay closes.</summary>
    static async Task EmptiedScenario()
    {
        Check("the browser starts", await Until(() => MainPage.CoreWebView2 is not null, 15_000)); Check("the window opens with the profiles", Settings.Profiles.Count == 3, Settings.Profiles.Count); await Task.Delay(1500);
        var other = new FileStream(AppPaths.SettingsFile, FileMode.Truncate, FileAccess.ReadWrite, FileShare.None); await Click(Named<ToggleButton>("PinToggle")); await Task.Delay(1500);
        Say($"     a change that cannot be saved: pinned {s_main.Topmost}, {Dialog()?.Title ?? "no message"}"); Dialog()?.Close();
        s_afterwards = () =>
        {
            Say($"     PiPlay has closed. In its folder: {string.Join(", ", Directory.GetFiles(AppPaths.Root).Select(f => $"{Path.GetFileName(f)} {new FileInfo(f).Length}"))}"); other.Dispose();
            var start = new ProcessStartInfo(Environment.ProcessPath!) { UseShellExecute = false }; (start.Environment["PROBE_SCENARIO"], start.Environment["PROBE_DATA"]) = ("next-start", AppPaths.Root);
            using var next = Process.Start(start)!; if (next.WaitForExit(90_000)) s_failed += next.ExitCode; else { next.Kill(true); Check("the next start comes up", false); }
        };
    }

    /// <summary>PiPlay again, on the same data. A question would hold it up, so a second thread answers it and says so.</summary>
    static void WatchForQuestions()
    {
        var ui = Native.GetCurrentThreadId();
        new Thread(() =>
        {
            for (var i = 0; i < 1500 && !s_asked; i++)
            {
                Thread.Sleep(20); var box = Native.WindowsOf(ui).FirstOrDefault(w => Native.ClassOf(w) == "#32770" && Native.IsWindowVisible(w)); if (box == IntPtr.Zero) continue;
                s_asked = true; Say("     it asks: " + string.Join(" / ", Native.ChildrenOf(box).Select(Native.TextOf))); Native.PostMessageW(box, 0x111, 11, Native.GetDlgItem(box, 11));   // go on without them
            }
        }) { IsBackground = true }.Start();
    }

    static async Task NextStartScenario()
    {
        await Task.Delay(1500); Check("the next start shows the profiles", Settings.Profiles.Count == 3, Settings.Profiles.Count); Check("and asks nothing", !s_asked && Dialog() is null, Dialog()?.Title); Check("even the last change is there", s_main.Topmost, $"pinned {s_main.Topmost}");
    }
}
