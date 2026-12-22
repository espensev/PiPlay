using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using Microsoft.Web.WebView2.Wpf;
using PiPlay;

internal static partial class Program
{
    static async Task Hold(Key key, int repeats)
    {
        var vk = (uint)KeyInterop.VirtualKeyFromKey(key); var scan = Native.MapVirtualKeyW(vk, 0);
        for (var i = 0; i < repeats; i++) { Native.PostMessageW(Native.GetFocus(), 0x100, (IntPtr)vk, (IntPtr)(1u | scan << 16 | (i > 0 ? 1u << 30 : 0))); await Task.Delay(35); }
        Native.PostMessageW(Native.GetFocus(), 0x101, (IntPtr)vk, unchecked((IntPtr)(int)(1u | scan << 16 | 0xC0000000))); await Task.Delay(200);
    }

    static async Task PanelScenario()
    {
        var browser = Named<WebView2>("Browser"); Check("the browser starts", await Until(() => browser.CoreWebView2 is not null, 15_000)); browser.CoreWebView2.IsMuted = true;
        await Until(() => browser.CoreWebView2.Source.Contains(Bunny), 15_000); await Task.Delay(1500);
        var button = Named<Button>("ProfilesButton"); var popup = Named<Popup>("ProfilesPopup"); var panel = Named<Control>("ProfilePanel"); var list = (ListBox)panel.FindName("List"); var box = Named<TextBox>("UrlBox");
        async Task Closed() { if (popup.IsOpen) { list.Focus(); await Press(Key.Escape); await Task.Delay(150); } }

        // The pointer rests where the list will appear.
        button.Focus(); var c = button.PointToScreen(new Point(60, button.ActualHeight + 60)); await Mouse(new Native.POINT { X = (int)c.X, Y = (int)c.Y }, 0x200, 0, false);
        await Press(Key.F4); await Task.Delay(500); Check("a resting pointer leaves the highlight on the active row", list.SelectedItem?.ToString() == "No profile", list.SelectedItem);
        await Mouse(new Native.POINT { X = (int)c.X + 3, Y = (int)c.Y + 2 }, 0x200, 0, false); await Mouse(new Native.POINT { X = (int)c.X + 9, Y = (int)c.Y + 5 }, 0x200, 0, false); await Task.Delay(120);
        Check("moving it does move the highlight", list.SelectedItem?.ToString() != "No profile", list.SelectedItem); await Closed();

        // Enter held down on the button.
        Native.Pointer(5, 5); Settings.ActiveProfileName = "Sintel"; button.Focus(); var page = browser.CoreWebView2.Source; await Hold(Key.Enter, 6); await Task.Delay(700);
        Check("holding Enter on the button opens the panel and nothing else", browser.CoreWebView2.Source == page && Player is null, $"panel open {popup.IsOpen}, page {browser.CoreWebView2.Source}");
        await Closed(); if (Player is { } stray) { stray.Close(); await Task.Delay(800); }

        button.Focus(); await Press(Key.F4); Check("the panel is open", popup.IsOpen); await Press(Key.F6); await Task.Delay(200);
        Check("F6 goes to the address box and closes the panel", box.IsKeyboardFocused && !popup.IsOpen, $"{Focused()}, panel open {popup.IsOpen}"); await Closed();

        button.Focus(); await Press(Key.F4); await Task.Delay(150); Native.GetWindowRect(Hwnd(s_main), out var r); Native.SetWindowPos(Hwnd(s_main), IntPtr.Zero, r.L + 200, r.T + 60, r.R - r.L, r.B - r.T, 0x14); await Task.Delay(300);
        Check("moving the window closes the panel", !popup.IsOpen); await Closed();
        button.Focus(); await Press(Key.F4); await Task.Delay(150); s_main.WindowState = WindowState.Minimized; await Task.Delay(400);
        Check("minimizing the window closes the panel", !popup.IsOpen); s_main.WindowState = WindowState.Normal; await Task.Delay(300); s_main.Activate(); await Closed();

        await Click(Named<Button>("PopOutButton")); await Until(() => Player is { IsLoaded: true }, 12_000); await Mute(); await Task.Delay(1200); s_main.Activate();
        button.Focus(); await Press(Key.F4); await Task.Delay(150); Check("the panel opens beside a Popout", popup.IsOpen); Player!.Activate(); await Task.Delay(400);
        Check("switching to the Popout closes the panel", !popup.IsOpen); await Closed();

        // YouTube's own Home inside the Popout.
        var star = Named<Button>("SaveProfileButton");
        if (await Send(PageOf(Player), Bunny, "goes to Home", "location.href = 'https://www.youtube.com/'", 10_000) is null) NotTested("Home in the Popout cannot be saved");
        else { await Until(() => PageOf(Player).CoreWebView2.Source.TrimEnd('/') == "https://www.youtube.com", 10_000); await Task.Delay(800); Check("Home in the Popout cannot be saved", !star.IsEnabled, $"enabled {star.IsEnabled}, {star.ToolTip}"); }
        Player!.Close(); await Until(() => Player is null, 8_000);
    }
}
