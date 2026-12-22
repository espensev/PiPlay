using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using Microsoft.Web.WebView2.Wpf;
using PiPlay.Services;

/// <summary>Another program edits settings.json while a pinned Popout lies over the main window: PiPlay keeps that file, and says so in front.</summary>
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
        s_afterwards = () => Check("the edited file is byte for byte as it was", File.ReadAllText(AppPaths.SettingsFile) == edited);
        await Click(auto);   // off, which PiPlay saves at once
        Check("PiPlay says that it stopped saving", auto.IsChecked == false && await Until(() => Dialog() is { IsLoaded: true }, 5_000), Dialog()?.Title); if (Dialog() is not { } message) return;
        await Task.Delay(500); Say("     " + string.Join(" / ", All<TextBlock>(message).Where(t => t.IsVisible).Select(t => t.Text))); Shot("changed-message", message);
        var front = Native.FrontToBack().First(w => w == Hwnd(message) || w == Hwnd(p));
        Check("the message lies in front of the Popout", front == Hwnd(message), $"on top: Popout {p.Topmost}, main window {s_main.Topmost}, message {message.Topmost}");
        await Press(System.Windows.Input.Key.Enter); Check("Enter closes it", await Until(() => Dialog() is null, 3_000));

        p.Close(); await Until(() => Player is null, 8_000); await Task.Delay(500); await Click(pin); await Task.Delay(800);
        Check("it is said once", s_main.Topmost && Dialog() is null, $"pinned {s_main.Topmost}, {Dialog()?.Title ?? "no message"}");
    }
}
