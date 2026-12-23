using System.Windows;
using System.Windows.Controls;
using Microsoft.Web.WebView2.Wpf;
using PiPlay;

/// <summary>The Focused buttons in the smallest Popout with large text.</summary>
internal static partial class Program
{
    // The page's zoom stands in for Windows' text size: both shrink the page in the same way.
    const string Room = """
        (()=>{
          const box=s=>document.querySelector(s).getBoundingClientRect(), bar=box('.ytp-progress-bar-container'), plate=box('.piplay-focused-plate');
          const buttons=[...document.querySelectorAll('.piplay-focused-button')].filter(b=>getComputedStyle(b).display!=='none');
          const covered=plate.bottom>bar.top?Math.max(0,Math.min(plate.right,bar.right)-Math.max(plate.left,bar.left)):0;
          return JSON.stringify({height:innerHeight,buttons:buttons.map(b=>b.dataset.action).join(','),free:Math.round(100*(1-covered/bar.width)),
            inside:buttons.every(b=>{const r=b.getBoundingClientRect();return r.left>=0&&r.top>=0&&r.right<=innerWidth&&r.bottom<=innerHeight&&r.width>=16&&r.height>=16})});
        })()
        """;

    static async Task SmallScenario()
    {
        var browser = Named<WebView2>("Browser");
        Check("the browser starts", await Until(() => browser.CoreWebView2 is not null, 15_000));
        await JsUntil(browser, "(()=>{const v=document.querySelector('#movie_player video');return !!v&&!v.paused&&v.currentTime>1})()", 15_000);
        await Click(Named<Button>("PopOutButton"));
        Check("Pop out video opens the Popout", await Until(() => Player is { IsLoaded: true }, 15_000)); if (Player is null) return;
        var p = Player; var page = PageOf(p); await JsUntil(page, "!!document.querySelector('#movie_player video')", 15_000); await Clean(page);
        await Hover(page, 0.5, 0.05); await Task.Delay(400); var view = (FrameworkElement)p.FindName("PresentationToggle"); await Hover(view); await Click(view);
        Check("Focused view", await JsUntil(page, $"(()=>{{const o={Overlay};return !!o&&!o.hidden}})()", 8_000));
        p.Width = 320; p.Height = 180; await Task.Delay(500);
        foreach (var text in new[] { 1.0, 1.7, 1.95, 2.1 })
        {
            page.ZoomFactor = text; await Task.Delay(700); await Hover(page, 0.3, 0.5); await Task.Delay(300); await Hover(page, 0.35, 0.5); await Task.Delay(400);
            var room = System.Text.Json.JsonDocument.Parse(System.Text.Json.JsonSerializer.Deserialize<string>(await Js(page, Room))!).RootElement;
            var height = room.GetProperty("height").GetInt32(); var buttons = room.GetProperty("buttons").GetString()!; var free = room.GetProperty("free").GetInt32();
            Check($"a page {height} px high", room.GetProperty("inside").GetBoolean() && (buttons == "togglePresentation,pinToggle,close" ? height <= 90 && free >= 35 : buttons.Split(',').Length == 6 && free == 100),
                $"{buttons}; {free} % of the progress bar is free"); await PageShot(page, $"small-{height}");
        }
        p.HandleFocusedActionForTests("togglePresentation");
        Check("Standard view is restored in the smallest window", await JsUntil(page, $"(()=>{{const o={Overlay};return !o||o.hidden}})()", 5_000));
        page.ZoomFactor = 1; p.Close(); await Until(() => Player is null, 8_000);
    }
}
