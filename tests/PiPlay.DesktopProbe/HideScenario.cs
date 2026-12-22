using System.Diagnostics;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using Microsoft.Web.WebView2.Wpf;
using PiPlay;
using PiPlay.Services;

/// <summary>How long after the pointer stops the controls are gone, against the chosen delay: the Standard top bar and the Focused buttons (review L-8).</summary>
internal static partial class Program
{
    /// <summary>Wanders over the video for a while and stops.</summary>
    static async Task Wander(WebView2 page, int ms)
    {
        var clock = Stopwatch.StartNew();
        for (var i = 0; i == 0 || clock.ElapsedMilliseconds < ms; i++)
        {
            var at = page.PointToScreen(new Point(page.ActualWidth * 0.3 + i % 40 * 4, page.ActualHeight * 0.5));
            await Mouse(new Native.POINT { X = (int)at.X, Y = (int)at.Y }, 0x200, 0, false);
        }
    }

    static async Task HideScenario()
    {
        var browser = Named<WebView2>("Browser");
        Check("the browser starts", await Until(() => browser.CoreWebView2 is not null, 15_000));
        await JsUntil(browser, "(()=>{const v=document.querySelector('#movie_player video');return !!v&&!v.paused&&v.currentTime>1})()", 15_000);
        await Click(Named<Button>("PopOutButton"));
        Check("Pop out video opens the Popout", await Until(() => Player is { IsLoaded: true }, 15_000)); if (Player is null) return;
        var p = Player; var page = PageOf(p); await JsUntil(page, "!!document.querySelector('#movie_player video')", 15_000); await Clean(page);
        var bar = (FrameworkElement)p.FindName("ChromeStrip"); int[] wanders = [60, 300, 600, 900, 1100, 1300, 1700, 2300];
        const int Slack = 450;   // the 100 ms look at the pointer, the 140 ms fade, and what a busy machine adds

        foreach (var delay in new[] { 700, 1200, 2200 })
        {
            p.ApplyAppearance(null, delay, stripAutoHide: true); var took = new List<long>();
            foreach (var wander in wanders)
            {
                await Until(() => !bar.IsVisible, 8_000);
                await Hover(page, 0.5, 0.0); await Hover(page, 0.5, 12 / page.ActualHeight);   // just below the edge: the bar comes
                if (!await Until(() => bar.IsVisible, 1_500)) { Check("the bar comes at the top edge", false); continue; }
                await Wander(page, wander); var stopped = Stopwatch.StartNew();
                await Until(() => !bar.IsVisible, 9_000); took.Add(stopped.ElapsedMilliseconds);
            }
            Check($"Standard, {delay} ms chosen: the bar goes in time after the pointer stops", took.All(t => t >= delay - 60 && t <= delay + Slack), string.Join(", ", took));
        }

        // A click on the bar must not keep it up for good.
        p.ApplyAppearance(null, 1200, stripAutoHide: true);
        await Hover(page, 0.5, 0.0); await Hover(page, 0.5, 12 / page.ActualHeight); await Until(() => bar.IsVisible, 1_500);
        var pin = (ToggleButton)p.FindName("PinToggle"); await Hover(pin); await Click(pin); await Click(pin);
        await Wander(page, 300); var after = Stopwatch.StartNew(); var gone = await Until(() => !bar.IsVisible, 5_000);
        Check("after a click on Pin the bar goes as well", gone && after.ElapsedMilliseconds <= 1200 + Slack, $"{(gone ? "gone" : "still there")} after {after.ElapsedMilliseconds} ms; keyboard on {Focused()}");

        await Hover(page, 0.5, 0.0); await Hover(page, 0.5, 12 / page.ActualHeight); await Until(() => bar.IsVisible, 1_500); var view = (FrameworkElement)p.FindName("PresentationToggle"); await Hover(view); await Click(view);
        if (!await JsUntil(page, $"(()=>{{const o={Overlay};return !!o&&!o.hidden}})()", 8_000)) { Check("Focused view", false); return; }
        await Js(page, $"window.__went=0;window.__moved=0;addEventListener('pointermove',()=>{{window.__moved=performance.now()}},true);new MutationObserver(()=>{{if(!{Overlay}.classList.contains('is-visible'))window.__went=performance.now()}}).observe({Overlay},{{attributes:true,attributeFilter:['class']}})");
        foreach (var delay in new[] { 700, 1200, 2200 })
        {
            p.ApplyAppearance(null, delay, stripAutoHide: true); var took = new List<int>();
            foreach (var wander in wanders)
            {
                await JsUntil(page, $"!{Overlay}.classList.contains('is-visible')", 8_000); await Js(page, "window.__went=0");
                await Wander(page, wander); await JsUntil(page, "window.__went>0", 9_000);
                took.Add((int)JsonSerializer.Deserialize<double>(await Js(page, "window.__went-window.__moved")));
            }
            Check($"Focused, {delay} ms chosen: the buttons go in time after the pointer stops", took.All(t => t >= delay - 200 && t <= delay + 150), string.Join(", ", took));
        }
    }
}
