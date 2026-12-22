using System.IO;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Web.WebView2.Wpf;
using PiPlay.Services;

/// <summary>Another program edits settings.json while a pinned Popout lies over the main window: PiPlay keeps that file, and says so in front.</summary>
internal static partial class Program
{
    static async Task ChangedScenario()
    {
        var browser = Named<WebView2>("Browser");
        Check("the browser starts", await Until(() => browser.CoreWebView2 is not null, 15_000)); browser.CoreWebView2.IsMuted = true;
        await JsUntil(browser, Plays, 15_000); await Click(Named<Button>("PopOutButton"));
        Check("Pop out video opens the Popout", await Until(() => Player is { IsLoaded: true }, 15_000)); if (Player is null) return;
        var p = Player; await Mute(); await JsUntil(PageOf(p), Plays, 15_000);
        // Over the middle of the main window, where a message of the main window opens.
        Native.SetWindowPos(Hwnd(p), IntPtr.Zero, 400, 250, 1000, 600, 0x14); await Task.Delay(400);
        var pin = (FrameworkElement)p.FindName("PinToggle"); await Hover(pin); await Click(pin); await Task.Delay(500);
        Check("PiPlay saves", p.Topmost && new SettingsService().Load().Player.Topmost && Dialog() is null, $"pinned {p.Topmost}, {Dialog()?.Title ?? "no message"}");

        var edited = File.ReadAllText(AppPaths.SettingsFile).Replace("\"Bunny\"", "\"Renamed by hand\""); File.WriteAllText(AppPaths.SettingsFile, edited);
        await Hover(pin); await Click(pin);   // off
        await Hover(pin); await Click(pin);   // and on: the Popout is pinned while the message is up
        Check("PiPlay says that it stopped saving", await Until(() => Dialog() is { IsLoaded: true }, 5_000), Dialog()?.Title); if (Dialog() is not { } message) return;
        await Task.Delay(500); Say("     " + string.Join(" / ", All<TextBlock>(message).Where(t => t.IsVisible).Select(t => t.Text))); Shot("changed-message", message);
        var front = Native.FrontToBack().First(w => w == Hwnd(message) || w == Hwnd(p)); Check("the message lies in front of the Popout", front == Hwnd(message), $"Popout pinned {p.Topmost}, message on top {message.Topmost}");
        await Press(System.Windows.Input.Key.Enter); Check("Enter closes it", await Until(() => Dialog() is null, 3_000));
        await Hover(pin); await Click(pin); await Task.Delay(800); Check("it is said once", Dialog() is null, Dialog()?.Title);

        p.Close(); await Until(() => Player is null, 8_000); s_main.Close(); await Task.Delay(700);
        Check("the edited file is byte for byte as it was", File.ReadAllText(AppPaths.SettingsFile) == edited);
    }
}
