using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media.Imaging;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;
using PiPlay;
using PiPlay.Services;

/// <summary>Every way the Popout can fail to play, what it says then, and that Bring video back works from there.</summary>
internal static partial class Program
{
    static readonly List<string> s_sentAway = [];

    static async Task<string> Quick(WebView2 page, string script)
    {
        try { var asked = Js(page, script); return await Task.WhenAny(asked, Task.Delay(1500)) == asked ? await asked : "no answer in 1.5 s"; }
        catch (Exception ex) { return ex.GetType().Name; }
    }

    /// <summary>What a user sees in the Popout: its bar, its line, any box, and the page.</summary>
    static async Task Seen(string name)
    {
        if (Player is not { } p) { Say($"     {name}: no Popout; card: {Card()}"); return; }
        var page = PageOf(p); var bar = (FrameworkElement)p.FindName("ChromeStrip");
        var line = p.FindName("PopoutNotice") is FrameworkElement { IsVisible: true } n ? string.Join(" | ", All<TextBlock>(n).Where(t => t.IsVisible).Select(t => t.Text)) : "none";
        var box = Dialog() is { } d ? $"{d.Title}: {string.Join(" / ", All<TextBlock>(d).Select(t => t.Text))}" : "none";
        Say($"     {name}: bar {(bar.IsVisible ? "there" : "hidden")}, title \"{((TextBlock)p.FindName("PopoutTitleText")).Text}\", line: {line}; box: {box}");
        Say($"     page: {await Quick(page, "location.href+' | '+document.title+' | '+(document.body?document.body.innerText.replace(/\\s+/g,' ').slice(0,160):'')")}");
        if (Native.Picture(Hwnd(p)) is { } picture) { var png = new PngBitmapEncoder(); png.Frames.Add(BitmapFrame.Create(picture)); using var f = File.Create(Path.Combine(s_out, name + ".png")); png.Save(f); }
        Shot(name + "-bar", (FrameworkElement)p.Content);
    }

    static async Task<PlayerWindow?> OpenPopout()
    {
        await Until(() => Named<Button>("PopOutButton").IsEnabled, 10_000); await Click(Named<Button>("PopOutButton"));
        if (!await Until(() => Player is { IsLoaded: true }, 15_000)) { Check("the Popout opens", false, Dialog()?.Title); return null; }
        var page = PageOf(Player!); await Until(() => page.CoreWebView2 is not null, 10_000);
        await JsUntil(page, "(()=>{const v=document.querySelector('#movie_player video');return !!v&&v.currentTime>0})()", 15_000); await Task.Delay(500); return Player;
    }

    static async Task BringBack(string when)
    {
        if (Player is null) return;
        Dialog()?.Close(); Native.SetWindowPos(Hwnd(Player), IntPtr.Zero, 70, 800, 520, 293, 0x14); await Task.Delay(300);
        var pressed = Ms; await Click(Named<Button>("PlaceholderBringBackButton"));
        var closed = await Until(() => Player is null, 12_000); var took = Ms - pressed;
        var browser = Named<WebView2>("Browser");
        Check($"{when}: Bring video back closes the Popout, and the main window plays", closed && await JsUntil(browser, "(()=>{const v=document.querySelector('#movie_player video');return !!v&&!v.paused})()", 10_000), $"closed after {took} ms");
        if (Player is not null) { Player.Close(); await Until(() => Player is null, 5_000); }
        await Task.Delay(700);
    }

    static Task<string> Tell(WebView2 page, string method, string json = "{}") => page.CoreWebView2.CallDevToolsProtocolMethodAsync(method, json);

    static async Task SendElsewhere(WebView2 page)
    {
        var paused = page.CoreWebView2.GetDevToolsProtocolEventReceiver("Fetch.requestPaused");
        paused.DevToolsProtocolEventReceived += (_, e) =>
        {
            var id = System.Text.Json.JsonDocument.Parse(e.ParameterObjectAsJson).RootElement.GetProperty("requestId").GetString();
            _ = Tell(page, "Fetch.fulfillRequest", $$"""{"requestId":"{{id}}","responseCode":302,"responseHeaders":[{"name":"Location","value":"https://example.com/elsewhere"}]}""");
        };
        await Tell(page, "Fetch.enable", """{"patterns":[{"urlPattern":"*://www.youtube.com/watch*"}]}""");
    }

    static async Task FailScenario()
    {
        ExternalLinks.Start = url => s_sentAway.Add(url);   // no browser of the user's opens
        var browser = Named<WebView2>("Browser");
        Check("the browser starts", await Until(() => browser.CoreWebView2 is not null, 15_000));
        await JsUntil(browser, "(()=>{const v=document.querySelector('#movie_player video');return !!v&&!v.paused&&v.currentTime>1})()", 15_000);

        // A link that leaves YouTube.
        if (await OpenPopout() is not { } p) return; var page = PageOf(p);
        await Js(page, "location.href='https://example.com/elsewhere'"); await Task.Delay(1500); await Seen("refused"); Say("     sent to the browser: " + string.Join(", ", s_sentAway));

        // No network.
        await Tell(page, "Network.enable"); await Tell(page, "Network.setBypassServiceWorker", """{"bypass":true}""");   // YouTube's own offline page
        await Tell(page, "Network.emulateNetworkConditions", """{"offline":true,"latency":0,"downloadThroughput":-1,"uploadThroughput":-1}""");
        p.TryRetargetForNewWindow($"https://www.youtube.com/watch?v={Sintel}"); await Task.Delay(3500); await Seen("offline");
        await BringBack("offline");

        // An address that never answers.
        p = await OpenPopout(); if (p is null) return; page = PageOf(p);
        await Tell(page, "Network.enable"); await Tell(page, "Network.setBypassServiceWorker", """{"bypass":true}""");
        await Tell(page, "Fetch.enable", """{"patterns":[{"urlPattern":"*://www.youtube.com/watch*"}]}""");
        p.TryRetargetForNewWindow($"https://www.youtube.com/watch?v={Sintel}"); await Task.Delay(3000); await Seen("silent-3s"); await Task.Delay(15_000); await Seen("silent-18s");
        await BringBack("no answer");

        // YouTube answers with an address elsewhere: with the page before still there, then before there was any.
        p = await OpenPopout(); if (p is null) return; page = PageOf(p);
        await Tell(page, "Network.enable"); await Tell(page, "Network.setBypassServiceWorker", """{"bypass":true}"""); await SendElsewhere(page); s_sentAway.Clear();
        p.TryRetargetForNewWindow($"https://www.youtube.com/watch?v={Sintel}"); await Task.Delay(3000); await Seen("sent-elsewhere"); Say("     sent to the browser: " + string.Join(", ", s_sentAway));
        Say("     it plays: " + await Quick(page, "!document.querySelector('#movie_player video').paused")); await BringBack("sent elsewhere");

        // The page's process ends, twice.
        p = await OpenPopout(); if (p is null) return; page = PageOf(p); await Seek(page, 60); await Task.Delay(700);
        _ = Tell(page, "Page.crash"); await Task.Delay(600); await Seen("crash-1"); await Task.Delay(6000); await Seen("crash-1-later");
        Say("     it plays at " + await Quick(page, "document.querySelector('#movie_player video')?.currentTime"));
        _ = Tell(page, "Page.crash"); await Task.Delay(2500); await Seen("crash-2");
        await BringBack("after a crash");

        // The browser does not start for the Popout: the environment is one that this data folder refuses.
        var shared = App.SharedWebViewEnvironment; var works = shared.Environment;
        shared.EnvironmentForTests = await CoreWebView2Environment.CreateAsync(null, AppPaths.WebView2UserDataDir, new CoreWebView2EnvironmentOptions("--autoplay-policy=no-user-gesture-required --mute-audio", "nn"));
        await Click(Named<Button>("PopOutButton")); await Until(() => Player is not null, 10_000); await Task.Delay(4000); await Seen("no-browser");
        shared.EnvironmentForTests = works; await BringBack("no browser");
        if (Dialog() is { } left) { left.Close(); await Until(() => Player is null, 5_000); }
        p = await OpenPopout(); Check("the next Popout plays again", p is not null && await JsUntil(PageOf(p), "(()=>{const v=document.querySelector('#movie_player video');return !!v&&!v.paused})()", 15_000));
        Player?.Close(); await Until(() => Player is null, 8_000);
    }
}
