using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using Microsoft.Web.WebView2.Wpf;
using PiPlay;

/// <summary>The view button, its name and the card say what the Popout shows, also when the page does not let the Focused view open (review L-13, L-14).</summary>
internal static partial class Program
{
    static ToggleButton ViewButton => (ToggleButton)Player!.FindName("PresentationToggle");
    static bool BarShown => ((FrameworkElement)Player!.FindName("ChromeStrip")).IsVisible;
    static string? Line => Player?.FindName("PopoutNoticeText") is TextBlock { IsVisible: true } t ? t.Text : null;
    static string CardView => Named<TextBlock>("PlaceholderStateText").Text.Split(' ')[0];
    static bool Says(string view) => AutomationProperties.GetName(ViewButton) == $"Switch to {(view == "Standard" ? "Focused" : "Standard")} view" && ViewButton.IsChecked == (view == "Focused") && CardView == view;
    static string View() => $"button \"{AutomationProperties.GetName(ViewButton)}\" {(ViewButton.IsChecked == true ? "pressed" : "up")}, tip \"{ViewButton.ToolTip}\", card {CardView}, bar {(BarShown ? "there" : "hidden")}, line {Line ?? "none"}";

    static async Task PressView()
    {
        var page = PageOf(Player!);
        if (!BarShown) { await Hover(page, 0.5, 0.0); await Hover(page, 0.5, 12 / page.ActualHeight); await Until(() => BarShown, 1_500); }
        await Click(ViewButton);
    }

    static async Task<bool> OverlayShows(int ms = 10_000) { var page = PageOf(Player!); return await JsUntil(page, $"(()=>{{const o={Overlay};return !!o&&!o.hidden}})()", ms) && await Until(() => !BarShown, 2_000); }

    /// <summary>What the card said, in order, while something went on.</summary>
    static async Task<string> CardWhile(Func<Task> work)
    {
        var said = new List<string> { CardView }; var busy = work();
        while (!busy.IsCompleted) { if (said[^1] != CardView) said.Add(CardView); await Task.Delay(15); }
        await busy; if (said[^1] != CardView) said.Add(CardView); return string.Join(" > ", said);
    }

    static async Task ViewScenario()
    {
        const string Refuse = "Object.defineProperty(window,'__piplayFocusedSurface',{value:undefined,writable:false,configurable:true})";
        const string RefuseLater = "(()=>{const add=Node.prototype.appendChild;Node.prototype.appendChild=function(n){if(n&&n.id==='piplay-focused-overlay')throw new Error('no');return add.call(this,n)}})()";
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

        await Js(page, $"{Overlay}.remove()"); await Task.Delay(300);
        Check("a page that drops the buttons once gets them back", await OverlayShows(3_000) && Says("Focused"), View());
        await Js(page, RefuseLater); await Js(page, $"{Overlay}.remove()"); pressed = Ms;
        Check("a page that drops them for good gets the top bar back", await Until(() => BarShown, 9_000), $"after {Ms - pressed} ms: {View()}");
        Check("and then everything says Standard, with a line", await Until(() => Says("Standard") && Line is not null, 9_000), $"after {Ms - pressed} ms: {View()}");

        var card = await CardWhile(async () => { p.TryRetargetForNewWindow(Watch(Sintel)); await Until(() => page.CoreWebView2.Source.Contains(Sintel), 10_000); await OverlayShows(12_000); await Task.Delay(400); });
        Check("the next video tries again by itself", Says("Focused") && !BarShown, $"{card}; {View()}");
        card = await CardWhile(async () => { p.TryRetargetForNewWindow(Watch(Bunny)); await Until(() => page.CoreWebView2.Source.Contains(Bunny), 10_000); await OverlayShows(12_000); await Task.Delay(400); });
        Check("from video to video nothing flickers", card == "Focused" && !BarShown, card);

        await Js(page, "document.querySelector('ytd-video-owner-renderer a[href^=\"/@\"],ytd-video-owner-renderer a[href^=\"/channel\"]')?.click()"); await Until(() => !page.CoreWebView2.Source.Contains("/watch"), 10_000);
        Check("a channel page has no Focused view, and a line says so", await Until(() => Says("Standard") && Line is not null, 9_000) && BarShown, $"{page.CoreWebView2.Source}: {View()}"); Shot("view-channel", (FrameworkElement)p.Content);
        await JsUntil(page, "(()=>{const a=[...document.querySelectorAll('ytd-browse a[href^=\"/watch\"]')].find(a=>a.getClientRects().length);if(!a)return false;a.click();return true})()", 10_000); await Until(() => page.CoreWebView2.Source.Contains("/watch"), 10_000);
        Check("a video from there is Focused again by itself", await OverlayShows() && await Until(() => Says("Focused"), 2_000), $"{page.CoreWebView2.Source}: {View()}");

        await ClickInPage(page, "[data-action=togglePresentation]");
        Check("Standard view comes back", await Until(() => BarShown && Says("Standard") && Line is null, 5_000), View());
        p.TryRetargetForNewWindow(Watch(Sintel)); await Task.Delay(150); await PressView(); Say("     pressed while the page loads: " + View());
        Check("a press while the page loads opens it once loaded", await OverlayShows(15_000) && await Until(() => Says("Focused") && Line is null, 2_000), View());

        await page.CoreWebView2.AddScriptToExecuteOnDocumentCreatedAsync("window.__piplaySurfaceDrag=null;Object.defineProperty(window,'__piplaySurfaceDrag',{get:()=>null,set(){}})");
        p.TryRetargetForNewWindow(Watch(Bunny)); await Until(() => page.CoreWebView2.Source.Contains(Bunny), 10_000);
        Check("without a way to move the window by its video it stays Standard", await Until(() => Says("Standard") && Line is not null, 20_000) && BarShown && await JsUntil(page, $"(()=>{{const o={Overlay};return !o||o.hidden}})()", 3_000), View());
        await BringBack("after a refused view");
    }
}
