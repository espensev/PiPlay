using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using Microsoft.Web.WebView2.Wpf;
using PiPlay;

/// <summary>Pop-outs in a page's first moments, which is when Auto acts. The recorder is in the page from the start, so nothing falls between two samples.</summary>
internal static partial class Program
{
    /// <summary>What the video elements of the page that is open in the main window did.</summary>
    static List<Seen> Events() => [.. s_seen.Where(x => x.Of is not null && x.Page == $"Source {s_documents.GetValueOrDefault("Source")}").OrderBy(x => x.At)];

    /// <summary>When the main window as a whole was muted, by PiPlay.</summary>
    static readonly List<(long At, bool On)> s_mutes = [];
    static bool MutedAt(long at) => s_mutes.LastOrDefault(m => m.At <= at).On;

    /// <summary>Turns Auto on or off by mouse. While a video comes back the main window takes no command.</summary>
    static async Task SetAuto(bool on)
    {
        var auto = Named<ToggleButton>("AutoToggle"); if (auto.IsChecked == on) return; await Until(() => auto.IsEnabled, 5_000); await Click(auto);
        if (auto.IsChecked != on) Check($"a click turns Auto {(on ? "on" : "off")}", false, $"the button is {(auto.IsEnabled ? "on" : "off")}, and the click went to {s_target}");
    }
    static string WhyNoPopout() => $"dialog {Dialog()?.Title ?? "none"}; the button is {(Named<Button>("PopOutButton").IsEnabled ? "on" : "off")}: {Named<Button>("PopOutButton").ToolTip}; Auto {(Named<ToggleButton>("AutoToggle").IsChecked == true ? "on" : "off")}";

    const string AnyVideo = "[...document.querySelectorAll('video')].find(v=>v.readyState>0)";

    /// <summary>What could be heard: a frame has played ("playing"), the video is not muted, and neither is the window.</summary>
    static List<(long From, long To)> Heard(List<Seen> events)
    {
        long? since = null; var running = false; var loud = new List<(long From, long To)>();
        foreach (var x in events)
        {
            running = x.What switch { "playing" => true, "emptied" or "loadstart" => false, _ => running && !x.Of!.Paused };
            if (running && !x.Of!.Muted) since ??= x.At; else if (since is { } from) { loud.Add((from, x.At)); since = null; }
        }
        if (since is { } still) loud.Add((still, Ms));
        var heard = new List<(long From, long To)>();
        foreach (var (from, to) in loud) for (var t = from; t < to; t += 5) { if (MutedAt(t)) continue; if (heard.Count > 0 && heard[^1].To == t) heard[^1] = (heard[^1].From, t + 5); else heard.Add((t, t + 5)); }
        return heard;
    }

    /// <summary>Is the Source silent for as long as the Popout has the video, and audible again after every way back? `offline-app` starts its video again on purpose.</summary>
    static async Task RaceScenario()
    {
        var browser = Named<WebView2>("Browser"); var button = Named<Button>("PopOutButton"); var auto = Named<ToggleButton>("AutoToggle");
        Check("the browser starts", await Until(() => browser.CoreWebView2 is not null, 15_000));
        // From here on only PiPlay mutes the main window. Nothing can be heard: the browser runs without sound.
        var core = browser.CoreWebView2; core.IsMuted = false; core.IsMutedChanged += (_, _) => { s_mutes.Add((Ms, core.IsMuted)); Note($"the main window is {(core.IsMuted ? "muted" : "no longer muted")}"); };
        await JsUntil(browser, "(()=>{const v=document.querySelector('#movie_player video');return !!v&&!v.paused&&v.currentTime>1})()", 15_000);

        var restarts = 0; var back = 0;
        foreach (var (page, byAuto) in new[] { ("shorts/3jOPks7goKk", false), ("watch?v=eRsGyueVLvQ", false), ("shorts/3jOPks7goKk", false), ("watch?v=aqz-KE-bpKQ", true), ("watch?v=R6MlUcmOul8", true), ("watch?v=jNQXAC9IVRw", true) })
        {
            // Turning Auto on pops out whatever plays now, so do it on a page without a video.
            if (byAuto && auto.IsChecked != true) { core.Navigate("https://www.youtube.com/feed/history"); await Task.Delay(1500); await SetAuto(true); }
            var url = "https://www.youtube.com/" + page; var how = $"{(byAuto ? "Auto" : "a quick press")}, {page}"; Case(how); core.Navigate(url);
            if (!byAuto)
            {
                await Until(() => core.Source.StartsWith(url), 10_000);
                for (var i = 0; i < 1500 && !Events().Any(x => x.What == "play"); i++) await Task.Delay(8);
                await Click(button);
            }
            if (!await Until(() => Player is { IsLoaded: true }, 12_000)) { Check($"the Popout opens: {how}", false, WhyNoPopout()); Dialog()?.Close(); continue; }
            var opened = Ms; await Mute(); await Task.Delay(4000);
            Say("     0 ms: the Popout is shown"); SayRecord(opened - 1500, 60, opened);
            if (Events().Any(x => x.At > opened && x.What == "playing")) { restarts++; Say($"     YouTube started the video again by itself; paused again: {await JsUntil(browser, $"{AnyVideo}.paused", 2_500)}"); }
            var after = Heard(Events()).Where(h => h.To > opened).Select(h => (From: Math.Max(h.From, opened) - opened, To: h.To - opened)).ToList();
            Check("the main window stays silent once the Popout is shown", after.Count == 0, string.Join(", ", after.Select(h => $"{h.To - h.From} ms of sound from {h.From} ms")));

            var way = back++ % 2 == 0 ? "closing the Popout" : "Bring video back";
            if (way == "closing the Popout") Player!.Close(); else await Click(button);
            await Until(() => Player is null, 8_000);
            var plays = await JsUntil(browser, $"(()=>{{const v={AnyVideo};return !!v&&!v.paused&&!v.muted}})()", 8_000);
            Check($"after {way}, the main window plays with sound", plays && !core.IsMuted, $"window muted {core.IsMuted}, video {await Js(browser, $"(()=>{{const v={AnyVideo};return v?'paused '+v.paused+', muted '+v.muted:'none'}})()")}"); await Task.Delay(700);
        }
        Say($"     YouTube started a video again by itself in {restarts} of 6 launches"); await SetAuto(false);
    }

    /// <summary>The way PiPlay starts for someone who uses Auto: the last video loads and pops out by itself.</summary>
    static async Task StartScenario()
    {
        var browser = Named<WebView2>("Browser"); var began = Ms;
        await Until(() => browser.CoreWebView2 is not null, 15_000);
        await Until(() => Player is { IsLoaded: true } || Dialog() is not null, 12_000);
        Check("Auto pops the last video out at start", Player is not null, $"after {Ms - began} ms; dialog: {Dialog()?.Title ?? "none"}");
        if (Player is not null) Check("at the time that its address names", SecondsIn(Player.CurrentLiveUrl) is >= 60 and < 65, Player.CurrentLiveUrl);
        await Task.Delay(1500); SayRecord(began);
        Dialog()?.Close(); if (Player is { } p) { p.Close(); await Until(() => Player is null, 5_000); }
    }
}
