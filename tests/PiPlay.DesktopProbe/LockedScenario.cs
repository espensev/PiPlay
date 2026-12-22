using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Interop;
using System.Windows.Media.Imaging;
using PiPlay;
using PiPlay.Services;

/// <summary>PiPlay starts while another program has settings.json. A second thread answers the question, as a person would.</summary>
internal static partial class Program
{
    static FileStream? s_held;
    static byte[] s_settingsBefore = [];
    static bool s_asked;
    static string LockedAnswer => Environment.GetEnvironmentVariable("PROBE_SCENARIO")!["locked-".Length..];
    static string HandedOver => $"https://www.youtube.com/watch?v={Sintel}";

    static void HoldSettings()
    {
        s_afterwards = AfterLocked;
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
                if (Native.Picture(box) is { } picture) { var png = new PngBitmapEncoder(); png.Frames.Add(BitmapFrame.Create(picture)); using var f = File.Create(Path.Combine(s_out, "question.png")); png.Save(f); }

                var pipe = (string)typeof(App).GetProperty("PipeName", BindingFlags.NonPublic | BindingFlags.Static)!.GetValue(null)!;
                HandoffOutcome Launch(string? link) => SingleInstancePipeTransport.SendOnceAsync(pipe, HandoffRequest.Create(link), CancellationToken.None).GetAwaiter().GetResult();

                // Another program's window has come in front, so someone starts PiPlay again.
                using (var other = Process.Start(new ProcessStartInfo(Environment.ProcessPath!, "cover") { UseShellExecute = false })!)
                {
                    bool InFront() => Native.FrontToBack().First(w => w == box || Native.TextOf(w) == "cover") == box;
                    for (var i = 0; i < 100 && InFront(); i++) Thread.Sleep(50);
                    var hidden = !InFront(); var outcome = Launch(null); Thread.Sleep(200);
                    Check("a second launch brings the question to the front", hidden && InFront(), $"behind the other window before: {hidden}, {outcome}"); other.Kill();
                }

                // Someone clicks a link meanwhile: a second launch, which hands it over.
                Say($"     a second launch hands over a link: {Launch(HandedOver)}");

                if (LockedAnswer == "retry") s_held.Dispose();
                var id = LockedAnswer switch { "retry" => 10, "continue" => 11, _ => 2 };
                Native.PostMessageW(box, 0x111, id, Native.GetDlgItem(box, id));
            }
            catch (Exception ex) { Check("the question can be answered", false, ex); }
        }) { IsBackground = true }.Start();
    }

    static async Task LockedScenario()
    {
        var auto = Named<ToggleButton>("AutoToggle"); var profiles = Settings.Profiles.Count; var retry = LockedAnswer == "retry";
        Say($"     the window opened with {profiles} profiles, Auto {auto.IsChecked}");
        Check(retry ? "the profiles are there" : "the window opens without the profiles", retry ? profiles == 3 : profiles == 0);
        var browser = Named<Microsoft.Web.WebView2.Wpf.WebView2>("Browser");
        Check("the handed-over link opens", await Until(() => browser.CoreWebView2?.Source.Contains(Sintel) == true, 20_000), browser.CoreWebView2?.Source);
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
        if (LockedAnswer == "retry") Check("the profiles are still there, and Pin was saved", left.Profiles.Count == 3 && left.MainWindow.Topmost);
        else Check("the file is byte for byte as it was", after.SequenceEqual(s_settingsBefore));
    }
}
