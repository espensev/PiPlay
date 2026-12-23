using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Text.Json;
using Microsoft.Web.WebView2.Wpf;
using PiPlay;
using PiPlay.Services;

/// <summary>The view button, its name and the card say what the Popout shows, also when the page does not let the Focused view open (review L-13, L-14).</summary>
internal static partial class Program
{
    static ToggleButton ViewButton => (ToggleButton)Player!.FindName("PresentationToggle");
    static bool BarShown => ((FrameworkElement)Player!.FindName("ChromeStrip")).IsVisible;
    static string? Line => Player?.FindName("PopoutNoticeText") is TextBlock { IsVisible: true } t ? t.Text : null;
    static string CardView => Named<TextBlock>("PlaceholderStateText").Text.Split(' ')[0];
    static bool Says(string view) => AutomationProperties.GetName(ViewButton) == $"Switch to {(view == "Standard" ? "Focused" : "Standard")} view" && ViewButton.IsChecked == (view == "Focused") && CardView == view;
    static string View() => $"button \"{AutomationProperties.GetName(ViewButton)}\" {(ViewButton.IsChecked == true ? "pressed" : "up")}, tip \"{ViewButton.ToolTip}\", card {CardView}, bar {(BarShown ? "there" : "hidden")}, line {Line ?? "none"}";

    /// <summary>The pointer moves at the top edge, so the bar is there, and stays for one hide delay from now.</summary>
    static async Task ToBar() { var page = PageOf(Player!); await Hover(page, 0.5, 0.0); await Hover(page, 0.5, 12 / page.ActualHeight); await Until(() => BarShown, 1_500); }
    static async Task PressView() { if (!BarShown) await ToBar(); await Click(ViewButton); }

    static async Task<bool> OverlayShows(int ms = 10_000) { var page = PageOf(Player!); return await JsUntil(page, $"(()=>{{const o={Overlay};return !!o&&!o.hidden}})()", ms) && await Until(() => !BarShown, 2_000); }

    /// <summary>What the card said, in order, while something went on. With the bar too, when that matters.</summary>
    static async Task<string> CardWhile(Func<Task> work, bool withBar = false)
    {
        string Now() => CardView + (withBar && BarShown ? " with the bar" : "");
        var said = new List<string> { Now() }; var busy = work();
        while (!busy.IsCompleted) { if (said[^1] != Now()) said.Add(Now()); await Task.Delay(15); }
        await busy; if (said[^1] != Now()) said.Add(Now()); return string.Join(" > ", said);
    }

    const string OverlayGone = $"(()=>{{const o={Overlay};return !o||o.hidden}})()";

    /// <summary>The page's thread is taken for a while, from the next moment on.</summary>
    static Task Block(WebView2 page, int ms) => Js(page, $"setTimeout(()=>{{const e=performance.now()+{ms};while(performance.now()<e);}},0);1");

    static async Task<Native.POINT> PlaceInPage(WebView2 page, string selector)
    {
        var n = JsonSerializer.Deserialize<double[]>(await Js(page, $"(()=>{{const r=document.querySelector({JsonSerializer.Serialize(selector)}).getBoundingClientRect();return [r.left+r.width/2,r.top+r.height/2,devicePixelRatio]}})()"))!; var o = page.PointToScreen(new Point(0, 0));
        return new Native.POINT { X = (int)(o.X + n[0] * n[2]), Y = (int)(o.Y + n[1] * n[2]) };
    }

    // Between YouTube's player and PiPlay's buttons, so that a second click which finds no button any more ends here.
    const string Shield = "(()=>{const s=document.createElement('div');s.id='probe-shield';s.style.cssText='position:fixed;inset:0;z-index:2147483500';for(const e of ['pointerdown','pointerup','mousedown','mouseup','click','dblclick'])s.addEventListener(e,x=>{x.stopPropagation();x.preventDefault()});document.body.appendChild(s)})()";

    static async Task DoubleClickAt(Native.POINT at, int gap)
    {
        await Mouse(at, 0x200, 0, false); await Task.Delay(120);
        await Mouse(at, 0x201, 1, true); await Mouse(at, 0x202, 0, false);
        var first = s_target;
        await Task.Delay(gap);
        await Mouse(at, 0x201, 1, true); await Mouse(at, 0x202, 0, false);
        Say($"     {gap} ms between the clicks: the first went to {first}, the second to {s_target}");
    }

    /// <summary>
    /// Presses, page loads, profiles, a busy page and lost buttons in any order. What was asked for last is there in the end, whole:
    /// the page's buttons without the bar, or the bar without a trace of them.
    /// </summary>
    static async Task AnyOrder(PlayerWindow p, WebView2 page, int rounds)
    {
        var chance = new Random(20261222); var button = (IToggleProvider)UIElementAutomationPeer.CreatePeerForElement(ViewButton); var wrong = 0; var ends = new List<string>();
        for (var round = 1; round <= rounds; round++)
        {
            var did = new List<string>();
            for (var step = chance.Next(3, 9); step > 0; step--)
            {
                switch (chance.Next(7))
                {
                    case 0 or 1: did.Add("press"); button.Toggle(); break;
                    case 2: did.Add("busy"); _ = Quick(page, $"setTimeout(()=>{{const e=performance.now()+{chance.Next(100, 900)};while(performance.now()<e);}},0);1"); break;
                    case 3: did.Add("buttons lost"); _ = Quick(page, $"{Overlay}?.remove()"); break;
                    case 4: did.Add("another page"); p.TryRetargetForNewWindow($"https://www.youtube.com/watch?v={(chance.Next(2) == 0 ? Sintel : Bunny)}"); break;
                    case 5: var view = chance.Next(3) == 0 ? PopoutPresentation.Standard : PopoutPresentation.Focused; did.Add($"a profile, {view}"); p.RetargetInPlace(new PiPlay.Models.YouTubeTarget { VideoId = chance.Next(2) == 0 ? Sintel : Bunny }, topmost: false, bounds: null, view); break;
                    default: did.Add("Standard in the page"); p.HandleFocusedActionForTests("togglePresentation"); break;
                }
                await Task.Delay(chance.Next(3) == 0 ? 0 : chance.Next(20, 700));
            }
            await p.Dispatcher.InvokeAsync(() => { }, System.Windows.Threading.DispatcherPriority.ContextIdle);   // the page's own button asks a moment later than the press
            var asked = p.AskedViewForTests; var focused = asked == PopoutPresentation.Focused; var from = Ms;
            var there = await Until(() => Says(asked.ToString()) && p.IsFocusedSurfaceActiveForTests == focused, 20_000); var took = Ms - from; await Task.Delay(1_300);
            var stays = Says(asked.ToString()) && p.IsFocusedSurfaceActiveForTests == focused && !(focused && BarShown) && Line is null; var overlay = await Quick(page, OverlayGone) == "false";
            if (!there || !stays || overlay != focused) { wrong++; Say($"     round {round}: {string.Join(", ", did)}: asked for {asked}, after {took} ms {View()}, buttons in the page {overlay}"); }
            ends.Add($"{asked} {took}");
        }
        Check($"in any order, {rounds} times: what was asked for last is there, whole", wrong == 0 && ends.Any(e => e[0] == 'F') && ends.Any(e => e[0] == 'S'), string.Join(", ", ends) + " ms");
    }

    static async Task DoubleClicks(PlayerWindow p, WebView2 page)
    {
        if (!Offline) throw new InvalidOperationException("Page clicks require the offline fixture.");
        // The second click of a double click meets what the first one has brought up.
        var fade = (ToggleButton)p.FindName("FadeToggle"); await Js(page, Shield);
        foreach (var gap in new[] { 20, 80, 160 })
        {
            await Hover(page, 0.5, 0.5); await Task.Delay(700); await DoubleClickAt(await PlaceInPage(page, "[data-action=togglePresentation]"), gap); var bar = await Until(() => BarShown, 700); await Task.Delay(1_000);
            Check($"a double click on Standard view in the page presses nothing on the bar that comes ({gap} ms)", bar && Says("Standard") && fade.IsChecked == true && !p.Topmost && Player is not null && await Js(page, OverlayGone) == "true", View());
            await ToBar(); var c = ViewButton.PointToScreen(new Point(ViewButton.ActualWidth / 2, ViewButton.ActualHeight / 2)); await DoubleClickAt(new Native.POINT { X = (int)c.X, Y = (int)c.Y }, gap); await Task.Delay(1_200);
            Check($"a double click on the bar's view button opens the Focused view ({gap} ms)", await OverlayShows(3_000) && Says("Focused") && Dialog() is null, View()); if (Dialog() is { } d) { d.Close(); await Task.Delay(400); }
            if (!Says("Focused")) { await Task.Delay(700); await PressView(); await OverlayShows(); }
        }

        await Js(page, "document.querySelector('#probe-shield').remove()");
    }

    static async Task ViewScenario()
    {
        const string Refuse = "Object.defineProperty(window,'__piplayFocusedSurface',{value:undefined,writable:false,configurable:true})";
        const string RefuseLater = "document.body.appendChild=function(n){if(n&&n.id==='piplay-focused-overlay')throw new Error('no');return Node.prototype.appendChild.call(this,n)}";
        string Watch(string id) => $"https://www.youtube.com/watch?v={id}";
        var browser = Named<WebView2>("Browser");
        Check("the browser starts", await Until(() => browser.CoreWebView2 is not null, 15_000));
        await JsUntil(browser, "(()=>{const v=document.querySelector('#movie_player video');return !!v&&!v.paused&&v.currentTime>1})()", 15_000);
        if (await OpenPopout() is not { } p) return; var page = PageOf(p); await Clean(page);
        Check("it opens in Standard and says so", Says("Standard"), View());

        await Js(page, Refuse); var pressed = Ms; await PressView();
        Check("the page refuses the Focused view: everything says Standard, and a line says why", await Until(() => Says("Standard") && Line is not null, 9_000) && BarShown, $"after {Ms - pressed} ms: {View()}"); Shot("view-refused", (FrameworkElement)p.Content);
        await Js(page, "delete window.__piplayFocusedSurface"); pressed = Ms; await PressView();
        Check("the next press opens it", await OverlayShows() && await Until(() => Says("Focused") && Line is null, 2_000), $"after {Ms - pressed} ms: {View()}");

        await Block(page, 8_000); pressed = Ms;
        Check("a page that hangs gets the top bar back", await Until(() => BarShown && Says("Standard"), 8_000), $"after {Ms - pressed} ms: {View()}");
        Check("and the Focused view when it answers again", await OverlayShows(9_000) && await Until(() => Says("Focused") && Line is null, 2_000), $"after {Ms - pressed} ms: {View()}");
        p.HandleFocusedActionForTests("togglePresentation"); await Until(() => BarShown, 5_000); await Task.Delay(700);
        await ToBar(); await Block(page, 9_000); pressed = Ms; await Click(ViewButton);
        Check("a page too busy to open it: a line within six seconds", await Until(() => Says("Standard") && Line is not null, 7_000) && Ms - pressed is > 4_500 and < 6_500, $"after {Ms - pressed} ms: {View()}");
        await JsUntil(page, "true", 100); await Task.Delay(1_500);
        Check("and nothing of it in the page when it gets to it", Says("Standard") && BarShown && await Js(page, OverlayGone) == "true", $"after {Ms - pressed} ms: {View()}");
        await PressView(); Check("and the next press opens it", await OverlayShows() && await Until(() => Says("Focused"), 2_000), View());

        await Js(page, $"{Overlay}.remove()"); await Task.Delay(300);
        Check("a page that drops the buttons once gets them back", await OverlayShows(3_000) && Says("Focused"), View());
        await Js(page, RefuseLater); await Js(page, $"{Overlay}.remove()"); pressed = Ms;
        Check("a page that drops them for good gets the top bar back", await Until(() => BarShown, 9_000), $"after {Ms - pressed} ms: {View()}");
        Check("and then everything says Standard, with a line", await Until(() => Says("Standard") && Line is not null, 9_000), $"after {Ms - pressed} ms: {View()}");

        var card = await CardWhile(async () => { p.TryRetargetForNewWindow(Watch(Sintel)); await Until(() => page.CoreWebView2.Source.Contains(Sintel), 10_000); await OverlayShows(12_000); await Task.Delay(400); });
        Check("the next video tries again by itself", Says("Focused") && !BarShown, $"{card}; {View()}");
        card = await CardWhile(async () => { p.TryRetargetForNewWindow(Watch(Bunny)); await Until(() => page.CoreWebView2.Source.Contains(Bunny), 10_000); await OverlayShows(12_000); await Task.Delay(400); });
        Check("from video to video nothing flickers", card == "Focused" && !BarShown, card);

        const string channel = "const a = document.querySelector('ytd-video-owner-renderer a[href^=\"/@\"],ytd-video-owner-renderer a[href^=\"/channel\"]'); if (!a) return 'none'; a.click(); return a.href;";
        if (await Send(page, Bunny, "opens its channel", channel, 20_000) is null or "none") NotTested("a channel page has no Focused view, and a video from there is Focused again");
        else
        {
            await Until(() => !page.CoreWebView2.Source.Contains("/watch"), 10_000);
            Check("a channel page has no Focused view, and a line says so", await Until(() => Says("Standard") && Line is not null, 9_000) && BarShown, $"{page.CoreWebView2.Source}: {View()}"); Shot("view-channel", (FrameworkElement)p.Content);
            var opened = false; for (var end = Ms + 10_000; !opened && Ms < end; await Task.Delay(100)) opened = await OpenFromList(page, "ytd-browse a[href^=\"/watch\"]"); if (!opened) p.TryRetargetForNewWindow(Watch(Bunny));
            await Until(() => page.CoreWebView2.Source.Contains("/watch"), 10_000); var again = await OverlayShows() && await Until(() => Says("Focused"), 2_000);
            if (opened) Check("a video from there is Focused again by itself", again, $"{page.CoreWebView2.Source}: {View()}"); else NotTested("a video from there is Focused again by itself", "something plays on the channel page, or it lists none");
        }
        var was = page.CoreWebView2.Source; string? went = null;
        card = await CardWhile(async () => { went = await Send(page, VideoIn(was), "a recommendation", PickRecommendation, 60_000); if (went is not (null or "none")) { await Until(() => page.CoreWebView2.Source != was, 10_000); await Task.Delay(3_000); } }, withBar: true);
        if (went is null or "none" || page.CoreWebView2.Source == was) NotTested("from video to video inside YouTube nothing changes at all", $"went to {went ?? "nothing"}");
        else Check("from video to video inside YouTube nothing changes at all", card == "Focused" && Line is null && await Js(page, OverlayGone) == "false", $"{page.CoreWebView2.Source}: {card}");

        p.HandleFocusedActionForTests("togglePresentation");
        Check("Standard view comes back", await Until(() => BarShown && Says("Standard") && Line is null, 5_000), View()); await Task.Delay(700);   // what has just come up takes no click
        p.TryRetargetForNewWindow(Watch(Sintel)); await Task.Delay(150); await PressView(); Say("     pressed while the page loads: " + View());
        Check("a press while the page loads opens it once loaded", await OverlayShows(15_000) && await Until(() => Says("Focused") && Line is null, 2_000), View());

        await AnyOrder(p, page, 10);

        await page.CoreWebView2.AddScriptToExecuteOnDocumentCreatedAsync("window.__piplaySurfaceDrag=null;Object.defineProperty(window,'__piplaySurfaceDrag',{get:()=>null,set(){}})");
        p.RetargetInPlace(new PiPlay.Models.YouTubeTarget { VideoId = Bunny }, topmost: false, bounds: null, PopoutPresentation.Focused); await Until(() => page.CoreWebView2.Source.Contains(Bunny), 10_000);
        Check("without a way to move the window by its video it stays Standard", await Until(() => Says("Standard") && Line is not null, 20_000) && BarShown && await JsUntil(page, OverlayGone, 3_000), View());
        await BringBack("after a refused view");
    }
}
