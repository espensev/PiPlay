using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;
using PiPlay;

internal static partial class Program
{
    static WebView2 PageOf(PlayerWindow p) => (WebView2)p.FindName("Player");
    static async Task<string> Js(WebView2 v, string script) => await v.CoreWebView2.ExecuteScriptAsync(script);
    static async Task<bool> JsUntil(WebView2 v, string script, int ms) { for (var i = 0; i < ms / 100; i++) { if (await Js(v, script) == "true") return true; await Task.Delay(100); } return false; }
    static async Task PageShot(WebView2 v, string name) { using var f = File.Create(Path.Combine(s_out, name + ".png")); await v.CoreWebView2.CapturePreviewAsync(CoreWebView2CapturePreviewImageFormat.Png, f); }

    /// <summary>A real press inside the page on one of PiPlay's own buttons, named by its action, or on something that the probe itself has put there, such as <c>#probe-link</c>.</summary>
    /// <param name="slideTo">Another of them, where the press is let go.</param>
    static async Task<bool> ClickInPage(WebView2 v, string action, string? slideTo = null)
    {
        async Task<Native.POINT?> Middle(string of)
        {
            var raw = await Js(v, $"(()=>{{const e={(of[0] == '#' ? $"document.querySelector('{of}')" : $"{Overlay}?.querySelector('[data-action={of}]')")};if(!e)return null;const r=e.getBoundingClientRect();return [r.left+r.width/2,r.top+r.height/2,devicePixelRatio]}})()"); if (raw == "null") return null;
            var n = System.Text.Json.JsonSerializer.Deserialize<double[]>(raw)!; var o = v.PointToScreen(new Point(0, 0)); return new Native.POINT { X = (int)(o.X + n[0] * n[2]), Y = (int)(o.Y + n[1] * n[2]) };
        }
        if (await Middle(action) is not { } at) return false; await Hover(v, 0.5, 0.5); await Mouse(at, 0x200, 0, false); await Task.Delay(180); await Mouse(at, 0x200, 0, false);
        s_ownButton = true;
        try { await Mouse(at, 0x201, 1, true); if (slideTo is not null && await Middle(slideTo) is { } there) await Mouse(at = there, 0x200, 1, true); await Mouse(at, 0x202, 0, false); }
        finally { s_ownButton = false; }
        await Task.Delay(250); return true;
    }
    /// <summary>A key into the Popout's page. On a live page only Enter, for the button of PiPlay's that has the keyboard.</summary>
    static async Task KeyToPage(Key key)
    {
        var h = Native.FocusSeenBy(Hwnd(Player!)); if (h == IntPtr.Zero) { Say("     no focus for " + key); return; }
        if (key != Key.Enter && IsYouTubes(h, "the key " + key)) return;
        var vk = (uint)KeyInterop.VirtualKeyFromKey(key); var scan = Native.MapVirtualKeyW(vk, 0);
        Native.PostMessageW(h, 0x100, (IntPtr)vk, (IntPtr)(1u | scan << 16));
        await Task.Delay(40); Native.PostMessageW(h, 0x101, (IntPtr)vk, unchecked((IntPtr)(int)(1u | scan << 16 | 0xC0000000))); await Task.Delay(200);
    }
    const string Active = "(document.activeElement&&(document.activeElement.dataset&&document.activeElement.dataset.action||document.activeElement.id||document.activeElement.tagName))";
    const string Overlay = "document.getElementById('piplay-focused-overlay')";
    static Window? Dialog() => Application.Current.Windows.OfType<Window>().FirstOrDefault(w => w.IsVisible && w is not MainWindow and not PlayerWindow && w.Title != "own page");

    // A fresh browser profile gets the cookie dialog. Take it off the page without answering it. The player is left alone.
    static async Task Clean(WebView2 v)
    {
        await Js(v, "document.querySelectorAll('ytd-consent-bump-v2-lightbox,tp-yt-iron-overlay-backdrop').forEach(e=>e.remove());document.activeElement&&document.activeElement.blur&&document.activeElement.blur()"); await Task.Delay(700);
    }
    static async Task Hover(FrameworkElement e, double fx = 0.5, double fy = 0.5)
    {
        for (var i = 0; i < 4; i++) { var c = e.PointToScreen(new Point(e.ActualWidth * fx + i * 3, e.ActualHeight * fy)); await Mouse(new Native.POINT { X = (int)c.X, Y = (int)c.Y }, 0x200, 0, false); await Task.Delay(90); }
    }

    static async Task PopoutScenario()
    {
        var browser = Named<WebView2>("Browser");
        Check("the browser starts", await Until(() => browser.CoreWebView2 is not null, 15_000)); browser.CoreWebView2.IsMuted = true;
        Check("the page plays", await JsUntil(browser, "(()=>{const v=document.querySelector('#movie_player video');return !!v&&!v.paused&&v.currentTime>1})()", 15_000));
        await Clean(browser); var moved = await Seek(browser, Bunny, 60);
        await Task.Delay(1200);
        await Click(Named<Button>("PopOutButton"));
        Check("Pop out video opens the Popout", await Until(() => Player is { IsLoaded: true }, 15_000)); if (Player is null) return;
        var p = Player; var page = PageOf(p); await Mute();
        Check("the video is there", await JsUntil(page, "!!document.querySelector('#movie_player video')", 15_000));
        if (!moved) NotTested("it goes on where it was"); else Check("it goes on where it was", await JsUntil(page, "(()=>{const v=document.querySelector('#movie_player video');return !!v&&v.currentTime>=59&&v.currentTime<90})()", 10_000), await Js(page, "document.querySelector('#movie_player video')?.currentTime"));
        Check("the Source is silent", await Js(browser, "(()=>{const v=document.querySelector('#movie_player video');return v.paused&&v.muted})()") == "true");
        await Clean(page); await Hover(page, 0.5, 0.05); await Task.Delay(400);
        Say($"     strip height {((FrameworkElement)p.FindName("ChromeStrip")).ActualHeight:0}, title \"{((TextBlock)p.FindName("PopoutTitleText")).Text}\""); Shot("popout-standard-strip", (FrameworkElement)p.FindName("ChromeStrip"));

        await Click((FrameworkElement)p.FindName("PinToggle")); Check("the pin works", p.Topmost);
        await Hover((FrameworkElement)p.FindName("PresentationToggle")); await Click((FrameworkElement)p.FindName("PresentationToggle"));
        Check("the view button brings the Focused view", await JsUntil(page, $"(()=>{{const o={Overlay};return !!o&&!o.hidden}})()", 8_000));
        await Clean(page); await Hover(page, 0.5, 0.4); await Task.Delay(300); await PageShot(page, "popout-focused");
        Say("     title: " + await Js(page, "document.querySelector('.piplay-focused-title')?.textContent"));

        Check("click: Pin", await ClickInPage(page, "pinToggle") && !p.Topmost, $"press went to {s_target}");
        Check("the mouse leaves the keyboard alone", await Js(page, Active) is not "\"pinToggle\"", await Js(page, Active));
        await ClickInPage(page, "close", slideTo: "settings"); Check("press Close, slide off: still open, and Settings too", Player is not null && Dialog() is null);
        if (Offline)   // YouTube takes Space for play and pause
        {
            var before = await Js(page, "document.querySelector('#movie_player video').paused"); await KeyToPage(Key.Space); await Task.Delay(400);
            Check("Space then closes nothing", Player is not null, $"paused {before} -> {await Js(page, "document.querySelector('#movie_player video').paused")}");
        }

        // Keyboard: a dialog must not cost the user their place.
        await Js(page, "document.querySelector('[data-action=settings]').focus()"); await Task.Delay(150);
        await KeyToPage(Key.Enter);
        Check("Enter on Settings opens the dialog", await Until(() => Dialog() is not null, 5_000), Dialog()?.Title);
        await Task.Delay(3600);
        Say($"     controls hidden behind the dialog: {await Js(page, $"!{Overlay}.classList.contains('is-visible')")}");
        if (Dialog() is { } d) { Shot("popout-settings", d); d.Close(); }
        await Task.Delay(700);
        Check("closing it leaves the keyboard on Settings", await Js(page, Active) == "\"settings\"" && await Js(page, "document.hasFocus()") == "true", $"{await Js(page, Active)}, page focused {await Js(page, "document.hasFocus()")}, controls visible {await Js(page, $"{Overlay}.classList.contains('is-visible')")}");

        Check("click: Standard view", await ClickInPage(page, "togglePresentation"));
        Check("the top bar is back", await JsUntil(page, $"(()=>{{const o={Overlay};return !o||o.hidden}})()", 5_000), $"press went to {s_target}; page {await Js(page, "location.pathname+' '+!!window.__piplayFocusedSurface")}");
        await Task.Delay(500);

        // Pictures of the accent at its strongest: the whole bar wears it, and the buttons have to stand out.
        await Click(Named<Button>("SettingsButton")); await Until(() => Dialog() is not null, 5_000);
        if (Dialog() is { } s) { var strength = (Slider)s.FindName("AccentIntensitySlider"); await Drag(strength, ThumbAt(strength), 1); Shot("popout-settings-100", s); await Click((Button)s.FindName("DoneButton")); await Until(() => Dialog() is null, 3_000); }
        Check("the accent's intensity is 100", Settings.Theme.AccentIntensity == 100, Settings.Theme.AccentIntensity); await ToBar(); await ShowPopout("popout-100"); Shot("popout-100-strip", (FrameworkElement)p.FindName("ChromeStrip")); Shot("main-100", s_main);
        var at = await Js(page, "document.querySelector('#movie_player video').currentTime"); 
        var bring = Named<Button>("PlaceholderBringBackButton"); Native.SetWindowPos(Hwnd(p), IntPtr.Zero, 70, 800, 520, 293, 0x14); await Task.Delay(300);
        await Click(bring); Check("Bring video back closes the Popout", await Until(() => Player is null, 10_000));
        Check("the Source goes on from there", await JsUntil(browser, $"(()=>{{const v=document.querySelector('#movie_player video');return !!v&&Math.abs(v.currentTime-{at})<12}})()", 8_000), $"Popout {at}, Source {await Js(browser, "document.querySelector('#movie_player video').currentTime")}");
    }

    static async Task ShortsScenario()
    {
        const string videos = "JSON.stringify([...document.querySelectorAll('video')].map(v=>{const r=v.getBoundingClientRect();return {in:(v.closest('[id]')||{}).id,shown:r.width>0&&r.height>0,paused:v.paused,muted:v.muted,t:Math.round(v.currentTime*10)/10}}))";
        const string shown = "[...document.querySelectorAll('video')].find(v=>{const r=v.getBoundingClientRect();return r.width>0&&r.height>0})";
        var browser = Named<WebView2>("Browser"); var button = Named<Button>("PopOutButton");
        Check("the browser starts", await Until(() => browser.CoreWebView2 is not null, 15_000)); browser.CoreWebView2.IsMuted = true;
        Check("a watch page plays first", await JsUntil(browser, "(()=>{const v=document.querySelector('#movie_player video');return !!v&&!v.paused&&v.currentTime>1})()", 15_000));
        foreach (var way in new[] { "from a watch page, inside YouTube", "opened directly" })
        {
            if (way.StartsWith("from")) { if (await Send(browser, Bunny, "opens a Short", OpenShort, 30_000) is null) { NotTested("a Short, " + way); continue; } }
            else { await Js(browser, "window.__before=true"); browser.CoreWebView2.Navigate(browser.CoreWebView2.Source); }
            await Until(() => browser.CoreWebView2.Source.Contains("/shorts/"), 10_000);
            if (!await JsUntil(browser, $"(()=>{{const v={shown};return !!v&&!window.__before&&!v.paused&&v.currentTime>2}})()", 20_000)) { NotTested("a Short, " + way, "it did not play: " + await Js(browser, videos)); continue; }
            var sound = await Js(browser, $"!{shown}.muted") == "true"; if (!sound) Say("     YouTube itself has muted it");
            var url = browser.CoreWebView2.Source; Say($"  == {way}: {url}"); Say("     Source before: " + await Js(browser, videos));
            await Click(button); Check("the Popout opens", await Until(() => Player is { IsLoaded: true }, 12_000), Dialog()?.Title); if (Player is null) { Dialog()?.Close(); continue; }
            await Mute(); var page = PageOf(Player); await JsUntil(page, "(()=>{const v=document.querySelector('#movie_player video');return !!v&&v.currentTime>0})()", 10_000);
            Say("     Popout: " + page.CoreWebView2.Source); await Task.Delay(1500);
            // Should YouTube start it again, PiPlay stops it within a second. It makes no sound meanwhile.
            Check("the Short stops in the Source", await JsUntil(browser, $"(()=>{{const v={shown};return !!v&&v.paused&&v.muted}})()", 1_500), await Js(browser, videos));
            await Seek(page, VideoIn(url), 5); await Task.Delay(700);
            Native.SetWindowPos(Hwnd(Player), IntPtr.Zero, 70, 800, 520, 293, 0x14); await Task.Delay(300);
            await Click(Named<Button>("PlaceholderBringBackButton")); Check("Bring video back closes the Popout", await Until(() => Player is null, 8_000)); await Task.Delay(1200);
            Check("the Short plays on in the Source, with the sound it had", await Js(browser, $"(()=>{{const v={shown};return !!v&&!v.paused&&v.muted===!{(sound ? "true" : "false")}}})()") == "true", await Js(browser, videos));
        }
    }
}
