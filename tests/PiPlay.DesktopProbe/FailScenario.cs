using System.IO;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;
using PiPlay;
using PiPlay.Services;

/// <summary>Every way the Popout can fail to play, what it says then, and that Bring video back works from there.</summary>
internal static partial class Program
{
    static readonly List<string> s_sentAway = [];
    /// <summary>What happens to the browser of a Popout that opens, before it gets its first address.</summary>
    static Action<WebView2>? s_beforeFirstPage;

    const string IsPlaying = "(()=>{const v=document.querySelector('#movie_player video');return !!v&&!v.paused&&v.currentTime>0})()";
    const string DidNotLoad = "This page did not load. Check your connection.", IsSlow = "YouTube is taking long to answer.", Stopped = "The page stopped working.", Hangs = "The page does not respond.";
    const string Held = """{"patterns":[{"urlPattern":"*://www.youtube.com/watch*"}]}""";
    static Button LineButton => (Button)Player!.FindName("PopoutNoticeButton");
    static string? LineAnswer => Player is not null && LineButton.IsVisible ? (string)LineButton.Content : null;
    static string Told() => Player is null ? "no Popout" : $"line \"{Line ?? "none"}\", button {LineAnswer ?? "none"}, bar {(BarShown ? "there" : "hidden")}, box {Dialog()?.Title ?? "none"}";
    /// <summary>The line comes, with its button, and the bar with its own way out stays with it. No box.</summary>
    static async Task<bool> Tells(string line, string? button, int ms = 8_000) => await Until(() => Line == line, ms) && LineAnswer == button && BarShown && Dialog() is null;

    static async Task<string> Quick(WebView2 page, string script)
    {
        try { var asked = Js(page, script); return await Task.WhenAny(asked, Task.Delay(1500)) == asked ? await asked : "no answer in 1.5 s"; }
        catch (Exception ex) { return ex.GetType().Name; }
    }

    /// <summary>What a user sees in the Popout: its bar, its line, any box, and the page.</summary>
    static async Task ShowPopout(string name)
    {
        if (Player is not { } p) { Say($"     {name}: no Popout; card: {Card()}"); return; }
        var page = PageOf(p); var bar = (FrameworkElement)p.FindName("ChromeStrip");
        var line = p.FindName("PopoutNotice") is FrameworkElement { IsVisible: true } n ? string.Join(" | ", All<TextBlock>(n).Where(t => t.IsVisible).Select(t => t.Text)) : "none";
        var box = Dialog() is { } d ? $"{d.Title}: {string.Join(" / ", All<TextBlock>(d).Select(t => t.Text))}" : "none";
        Say($"     {name}: bar {(bar.IsVisible ? "there" : "hidden")}, title \"{((TextBlock)p.FindName("PopoutTitleText")).Text}\", line: {line}; box: {box}");
        Say($"     page: {await Quick(page, "location.href+' | '+document.title+' | '+(document.body?document.body.innerText.replace(/\\s+/g,' ').slice(0,160):'')")}");
        WindowShot(name, Hwnd(p)); Shot(name + "-bar", (FrameworkElement)p.Content);
    }

    static async Task<PlayerWindow?> OpenPopout()
    {
        await Until(() => Named<Button>("PopOutButton").IsEnabled, 10_000); await Click(Named<Button>("PopOutButton"));
        if (!await Until(() => Player is { IsLoaded: true }, 15_000)) { Check("the Popout opens", false, Dialog()?.Title); return null; }
        var page = PageOf(Player!); await Until(() => page.CoreWebView2 is not null, 10_000);
        await JsUntil(page, "(()=>{const v=document.querySelector('#movie_player video');return !!v&&v.currentTime>0})()", 15_000); await Task.Delay(500); return Player;
    }

    static async Task BringBack(string when, int within = 12_000)
    {
        if (Player is null) return;
        Dialog()?.Close(); Native.SetWindowPos(Hwnd(Player), IntPtr.Zero, 70, 800, 520, 293, 0x14); await Task.Delay(300);
        var pressed = Ms; await Click(Named<Button>("PlaceholderBringBackButton"));
        var closed = await Until(() => Player is null, 12_000); var took = Ms - pressed;
        var browser = Named<WebView2>("Browser");
        Check($"{when}: Bring video back closes the Popout, and the main window plays", closed && took < within && await JsUntil(browser, IsPlaying, 10_000), $"closed after {took} ms");
        if (Player is not null) { Player.Close(); await Until(() => Player is null, 5_000); }
        await Task.Delay(700);
    }

    static Task<string> Tell(WebView2 page, string method, string json = "{}") => page.CoreWebView2.CallDevToolsProtocolMethodAsync(method, json);

    /// <summary>Requests go to YouTube itself, not to the page kept for when there is no network.</summary>
    static void NoOfflinePage(WebView2 page) { _ = Tell(page, "Network.enable"); _ = Tell(page, "Network.setBypassServiceWorker", """{"bypass":true}"""); }
    static Task Network(WebView2 page, bool on) => Tell(page, "Network.emulateNetworkConditions", $$"""{"offline":{{(on ? "false" : "true")}},"latency":0,"downloadThroughput":-1,"uploadThroughput":-1}""");

    static async Task PressLine(string brings, WebView2? plays = null)
    {
        var pressed = Ms; await Click(LineButton); var browser = Named<WebView2>("Browser");
        if (plays is not null) { Check(brings, await JsUntil(plays, IsPlaying, 15_000) && Line is null, Told()); return; }
        var closed = await Until(() => Player is null, 8_000); var took = Ms - pressed;
        Check(brings, closed && took < 1_500 && await JsUntil(browser, IsPlaying, 10_000), $"closed after {took} ms");
        if (Player is null) await Task.Delay(700);
    }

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
        EventManager.RegisterClassHandler(typeof(Window), FrameworkElement.LoadedEvent, new RoutedEventHandler((w, _) =>
        {
            if (w is PlayerWindow q) PageOf(q).CoreWebView2InitializationCompleted += (_, e) => { if (e.IsSuccess) s_beforeFirstPage?.Invoke(PageOf(q)); };
        }));
        string Watch(string id) => $"https://www.youtube.com/watch?v={id}"; string SentAway() => string.Join(", ", s_sentAway);
        var browser = Named<WebView2>("Browser");
        Check("the browser starts", await Until(() => browser.CoreWebView2 is not null, 15_000));
        await JsUntil(browser, "(()=>{const v=document.querySelector('#movie_player video');return !!v&&!v.paused&&v.currentTime>1})()", 15_000);

        // An address outside YouTube, and one that Windows cannot open.
        if (await OpenPopout() is not { } p) return; var page = PageOf(p); await Clean(page);
        await Js(page, "location.href='https://example.com/elsewhere'");
        Check("an address outside YouTube goes to the browser, and the video plays on", await Until(() => s_sentAway.Count > 0, 3_000) && await JsUntil(page, IsPlaying, 3_000) && Line is null, $"{SentAway()}; {Told()}");
        ExternalLinks.Start = _ => throw new InvalidOperationException("no program for it");
        // Nobody presses: the page goes by itself, six seconds after the last script of the probe. Chromium remembers a press for five.
        string Went(string to) => s_seen.LastOrDefault(x => x.What.Contains(to))?.What ?? "nowhere"; Task<string> Rights() => Js(page, "JSON.stringify([navigator.userActivation.isActive,navigator.userActivation.hasBeenActive])");
        var rights = await Rights(); await Js(page, "setTimeout(()=>{window.rights=[navigator.userActivation.isActive,navigator.userActivation.hasBeenActive];location.href='https://example.com/by-itself'},6000)"); await Until(() => Went("by-itself") != "nowhere", 8_000); await Task.Delay(1_200);
        Check("one that Windows cannot open is not worth a line when nobody pressed it", Line is null, $"{Told()}; {Went("by-itself")}; pressed now and ever: {rights} before, {await Js(page, "JSON.stringify(window.rights)")} then");
        await Js(page, "location.href='https://example.com/by-script'"); await Task.Delay(1_200); Say($"     from a script that the app runs: {Went("by-script")}; {Told()}"); await Until(() => Line is null, 12_000);
        await Js(page, "(()=>{const a=document.createElement('a');a.id='probe-link';a.href='https://example.com/pressed';a.textContent='link';a.style.cssText='position:fixed;left:35%;top:45%;width:30%;height:25%;background:#fff;z-index:2147483647';document.body.appendChild(a)})()");
        await ClickInPage(page, "#probe-link"); Check("a pressed one is", await Tells("PiPlay cannot open this link.", null, 3_000), Told()); await Js(page, "document.getElementById('probe-link').remove()");
        ExternalLinks.Start = url => s_sentAway.Add(url);

        // No network.
        NoOfflinePage(page); await Network(page, on: false);
        p.TryRetargetForNewWindow(Watch(Sintel)); Check("no network: a line with Reload", await Tells(DidNotLoad, "Reload"), Told()); await ShowPopout("offline");
        await Click(LineButton); await Task.Delay(1_200); Check("Reload without a network says it again", await Tells(DidNotLoad, "Reload"), Told());
        await Network(page, on: true); await PressLine("Reload with one plays the video", page); Check("the one that was asked for", page.CoreWebView2.Source.Contains(Sintel), page.CoreWebView2.Source);
        await Network(page, on: false); p.TryRetargetForNewWindow(Watch(Bunny)); await Tells(DidNotLoad, "Reload"); await BringBack("no network", within: 1_500);

        // An address that never answers.
        p = await OpenPopout(); if (p is null) return; page = PageOf(p);
        NoOfflinePage(page); await Tell(page, "Fetch.enable", Held);
        p.TryRetargetForNewWindow(Watch(Sintel)); var asked = Ms; await Until(() => Line is not null, 18_000); var after = Ms - asked;
        Check("no answer: a line with Reload after 15 seconds", await Tells(IsSlow, "Reload", 100) && after is > 14_000 and < 17_500, $"after {after} ms: {Told()}"); await ShowPopout("no-answer");
        await Click(LineButton); Check("Reload gives it another try", await Until(() => Line is null, 1_500), Told());
        await Tell(page, "Fetch.disable"); Check("and the video plays once the answer comes", await JsUntil(page, IsPlaying, 15_000) && page.CoreWebView2.Source.Contains(Sintel) && Line is null, Told());
        await Tell(page, "Fetch.enable", Held); p.TryRetargetForNewWindow(Watch(Bunny)); await Tells(IsSlow, "Reload", 18_000); await BringBack("no answer", within: 1_500);

        // YouTube answers with an address elsewhere: with the page before still there, then before there was any.
        p = await OpenPopout(); if (p is null) return; page = PageOf(p);
        NoOfflinePage(page); await SendElsewhere(page); s_sentAway.Clear(); p.TryRetargetForNewWindow(Watch(Sintel)); await Until(() => s_sentAway.Count > 0, 5_000); await Task.Delay(1_000);
        Check("sent elsewhere: the video before plays on, and there is nothing to tell", s_sentAway.Count == 1 && Line is null && await Quick(page, IsPlaying) == "true", $"{SentAway()}; {Told()}"); await BringBack("sent elsewhere");
        s_sentAway.Clear(); s_beforeFirstPage = first => { NoOfflinePage(first); _ = SendElsewhere(first); };
        await Click(Named<Button>("PopOutButton")); await Until(() => Player is { IsLoaded: true }, 15_000);
        Check("the first page sent elsewhere: a line with the way back", await Tells("YouTube sent this page to your browser.", "Bring video back", 12_000) && s_sentAway.Count == 1, $"{SentAway()}; {Told()}"); await ShowPopout("first-page-elsewhere");
        s_beforeFirstPage = null; await PressLine("its button brings the video back");

        // A page that is stuck, and nobody has noticed yet.
        p = await OpenPopout(); if (p is null) return; page = PageOf(p); await Block(page, 12_000); await Task.Delay(1_000); await BringBack("a page that is stuck", within: 3_500);

        // A page that hangs. The browser notices when the pointer moves over the page and nothing answers.
        p = await OpenPopout(); if (p is null) return; page = PageOf(p);
        async Task<long> Hang(int ms)
        {
            await Block(page, ms); var from = Ms;
            for (var n = 0; Line is null && Ms - from < ms; n++) { await Hover(page, n % 2 == 0 ? 0.4 : 0.6, 0.6); await Task.Delay(250); }
            return Ms - from;
        }
        after = await Hang(22_000); Check("a page that hangs: a line with the way back", await Tells(Hangs, "Bring video back", 100), $"after {after} ms: {Told()}"); await ShowPopout("hang");
        Check("the line goes when the page answers again", await Until(() => Line is null, 10_000) && await JsUntil(page, IsPlaying, 5_000) && Line is null, Told());
        after = await Hang(40_000); Check("the next hang is told as well", await Tells(Hangs, "Bring video back", 100), $"after {after} ms: {Told()}"); await PressLine("its button brings the video back while it hangs");

        // The page's process ends, again and again.
        p = await OpenPopout(); if (p is null) return; page = PageOf(p); await Seek(page, Bunny, 60); await Task.Delay(700);
        _ = Tell(page, "Page.crash"); Check("a crash: PiPlay loads the page again and says so", await Tells(Stopped + " PiPlay loaded it again.", null, 4_000), Told()); await ShowPopout("crash-1");
        Check("and the video plays", await JsUntil(page, IsPlaying, 15_000), Told()); Say("     it plays at " + await Quick(page, "document.querySelector('#movie_player video')?.currentTime"));
        _ = Tell(page, "Page.crash"); Check("the next crash: a line with Reload", await Tells(Stopped, "Reload", 4_000), Told()); await ShowPopout("crash-2"); await PressLine("Reload plays the video", page);
        _ = Tell(page, "Page.crash"); await Tells(Stopped, "Reload", 4_000); await BringBack("after a crash", within: 1_500);

        // The browser does not start for the Popout: the environment is one that this data folder refuses.
        var shared = App.SharedWebViewEnvironment; var works = shared.Environment;
        shared.EnvironmentForTests = await CoreWebView2Environment.CreateAsync(null, AppPaths.WebView2UserDataDir, new CoreWebView2EnvironmentOptions("--autoplay-policy=no-user-gesture-required --mute-audio", "nn"));
        await Click(Named<Button>("PopOutButton")); await Until(() => Player is not null, 10_000);
        Check("the browser does not start: a line with the way back, and no box", await Tells("The Popout could not start its browser. Bring the video back and pop it out again.", "Bring video back", 10_000), Told()); await ShowPopout("no-browser");
        shared.EnvironmentForTests = works; if (Player is not null) await PressLine("its button brings the video back");
        if (Dialog() is { } left) { left.Close(); await Until(() => Player is null, 5_000); }
        p = await OpenPopout(); Check("the next Popout plays again", p is not null && await JsUntil(PageOf(p), IsPlaying, 15_000));
        Player?.Close(); await Until(() => Player is null, 8_000);
    }
}
