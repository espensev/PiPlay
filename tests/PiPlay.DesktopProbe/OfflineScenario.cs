using System.IO;
using System.Text.Json;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using Microsoft.Web.WebView2.Wpf;
using PiPlay;
using PiPlay.Models;

/// <summary>
/// What nobody may do to a live player: presses, keys, jumps and speeds while a returned position waits, ads that come and go, and pages
/// that finish loading late. All of it on the probe's own page (OfflinePage.cs), through the app's own way back. A video returns at 200
/// seconds and 1.5 times the speed. What somebody picks meanwhile has to stand; otherwise both have to be there.
/// </summary>
internal static partial class Program
{
    static WebView2 MainPage => Named<WebView2>("Browser");
    static Task Cdp(string method, object args) => MainPage.CoreWebView2.CallDevToolsProtocolMethodAsync(method, JsonSerializer.Serialize(args));
    static async Task<JsonElement> Sim(WebView2 page) { using var x = JsonDocument.Parse(JsonSerializer.Deserialize<string>(await Js(page, "JSON.stringify(window.sim?sim.now():{})"))!); return x.RootElement.Clone(); }
    static double At(JsonElement now) => now.TryGetProperty("at", out var at) ? at.GetDouble() : -1;

    /// <summary>A fresh page in the main window. <paramref name="loads"/> false: it does not finish loading until <see cref="s_lastResource"/> is there.</summary>
    static async Task Opens(string plan = "{}", int start = 60)
    {
        Plan(plan); var round = s_round; s_main.NavigateTo($"https://www.youtube.com/watch?v={One}{(start > 0 ? $"&t={start}s" : "")}"); await JsUntil(MainPage, $"!!window.sim&&sim.round>{round}", 8_000);
    }
    static void Plan(string plan, bool loads = true) { s_plans["Source"] = plan; s_lastResource = loads ? Loaded() : new(); }

    /// <summary>What the main window does with a video that comes back, by the app's own decision (spec 14). Another video than the open one loads a page.</summary>
    static Task Returns(int? seconds = 200, double? speed = 1.5, string video = One, bool paused = false) =>
        s_main.ApplyReturnActionAsync(new PlayerReturnState { VideoId = video, LastKnownSeconds = seconds, PlaybackRate = speed, Paused = paused, Muted = false, Volume = 1 });

    /// <summary>A press as a visitor makes it: the page cannot tell it from a real one. Places on the element go from 0 to 1.</summary>
    static async Task PressOn(string where, double across = 0.5, string button = "left", int hold = 60, double? dragTo = null)
    {
        var r = JsonSerializer.Deserialize<double[]>(await Js(MainPage, $"(()=>{{const r=document.querySelector('{where}').getBoundingClientRect();return [r.left,r.top,r.width,r.height]}})()"))!;
        Task Mouse(string type, double at, int buttons) => Cdp("Input.dispatchMouseEvent", new { type, x = r[0] + r[2] * at, y = r[1] + r[3] / 2, button = type == "mouseMoved" && buttons == 0 ? "none" : button, buttons, clickCount = type == "mouseMoved" ? 0 : 1 });
        await Mouse("mouseMoved", across, 0); await Mouse("mousePressed", across, button == "left" ? 1 : 2); await Task.Delay(hold);
        if (dragTo is { } to) for (var i = 1; i <= 8; i++) { await Mouse("mouseMoved", across + (to - across) * i / 8, 1); await Task.Delay(100); }
        await Mouse("mouseReleased", dragTo ?? across, 0);
    }
    /// <summary>A key as a keyboard sends it. The page's key code names the place on the keyboard, <paramref name="key"/> what is printed there.</summary>
    static async Task KeyOn(string? where, string key, string code, int keyCode, bool shift = false)
    {
        await Js(MainPage, where is null ? "document.activeElement&&document.activeElement.blur()" : $"document.querySelector('{where}').focus({{preventScroll:true}})");
        foreach (var type in new[] { "rawKeyDown", "keyUp" }) await Cdp("Input.dispatchKeyEvent", new { type, key, code, windowsVirtualKeyCode = keyCode, modifiers = shift ? 8 : 0 });
    }

    /// <summary>Where the video stands in the end, and whether PiPlay kept its hands off the ads.</summary>
    static async Task Stands(string what, double place, double speed, int after = 1800, bool paused = false, bool muted = false)
    {
        await Task.Delay(after); var now = await Sim(MainPage); var at = At(now); var since = (Ms - s_since) / 1000.0; var writes = now.TryGetProperty("writes", out var w) ? string.Join(", ", w.EnumerateArray().Select(x => x.GetString())) : "";
        var rate = now.TryGetProperty("speed", out var s) ? s.GetDouble() : 0; var plays = now.TryGetProperty("plays", out var p) && p.GetBoolean(); var silent = now.TryGetProperty("muted", out var m) && m.GetBoolean();
        Check(FormattableString.Invariant($"{what}: it {(paused ? "stands still" : "goes on")} at {place:0} at speed {speed}{(muted ? ", muted" : "")}"), at >= place - 1.5 && at <= place + (paused ? 3 : 2 * since + 2) && Math.Abs(rate - speed) < 0.001 && plays == !paused && silent == muted && !writes.Contains("AD"),
            FormattableString.Invariant($"stands at {at:0.0} at speed {rate}, {(plays ? "plays" : "does not play")}{(silent ? ", muted" : "")}; PiPlay set: {(writes == "" ? "nothing" : writes)}"));
    }

    /// <summary>The video is known, and has not played: YouTube is still starting it. A returned position waits then.</summary>
    static async Task WhileItStarts(string plan = "{buffer:1500}") { await Opens(plan); await JsUntil(MainPage, "sim.now().started", 5_000); await Returns(); await Task.Delay(450); }

    static async Task OfflineScenario()
    {
        Check("the browser starts", await Until(() => MainPage.CoreWebView2 is not null, 15_000)); await Cdp("Emulation.setFocusEmulationEnabled", new { enabled = true });
        Check("the probe's own page plays", await JsUntil(MainPage, "!!window.sim&&sim.played()", 10_000), MainPage.CoreWebView2.Source);
        await Js(MainPage, "{const s=new WebSocket('wss://example.com');s.onopen=()=>window.reached=true;s.onerror=()=>window.reached=false}"); Check("the browser reaches no other host", await JsUntil(MainPage, "window.reached===false", 5_000));
        foreach (var (name, part) in new (string, Func<Task>)[] { ("inputs", GuardedInputs), ("presses", BeforeItPlays), ("jumps", Jumps), ("speeds", Speeds), ("loads", ReturnsThatLoad), ("pauses", PausesAndSound), ("ads", AdsInTheMainWindow), ("moves", Moves), ("streams", Streams), ("live", StreamPositions), ("edge", AdvancingStreams), ("app", PagesThatResist) })
            if (Wanted is "offline" || Wanted == "offline-" + name) await part();
    }

    // Exercise the same gate that permits a seek or Next on live pages. The action is
    // a counter on the offline page, so a regression cannot touch a real player.
    static async Task GuardedInputs()
    {
        await Opens();
        if (!await JsUntil(MainPage, "!!window.sim && sim.played() && !document.querySelector('video').seeking", 5000))
            throw new InvalidOperationException("The offline input fixture never started.");
        const string count = "return ++window.sent";
        await Js(MainPage, "window.sent=0");
        Check("a known video admits an input", await Send(MainPage, One, "control", count, 3000) == "1");
        Check("a missing expected identity blocks input", await Send(MainPage, null, "missing identity", count) is null);
        Check("another target blocks input", await Send(MainPage, Two, "another target", count) is null);
        await Js(MainPage, "sim.name='OFFLINE0002'");
        Check("a stale player blocks input", await Send(MainPage, One, "stale player", count) is null);
        Check("a stale document blocks input", await Send(MainPage, Two, "stale document", count) is null);
        await Js(MainPage, "sim.name=null");
        foreach (var marker in new[] { "ad-showing", "ad-interrupting" })
        {
            await Js(MainPage, $"sim.inputAd('{marker}', true)");
            Check($"{marker} blocks input", await Send(MainPage, One, marker, count) is null);
            await Js(MainPage, $"sim.inputAd('{marker}', false)");
        }
        Check("no rejected action ran", await Js(MainPage, "window.sent") == "1");
    }

    static async Task BeforeItPlays()
    {
        const string quick = "sim.buffer=60";
        foreach (var (what, act, place) in new (string, Func<Task>, double)[]
        {
            ("nobody does anything", () => Task.CompletedTask, 200),
            ("a press on the bar, at 600", () => PressOn(".ytp-progress-bar-container"), 600),
            ("key 5, half of it", () => KeyOn(null, "5", "Digit5", 53), 600),
            ("a pause, and on again", async () => { await KeyOn(null, "k", "KeyK", 75); await Task.Delay(1500); await KeyOn(null, "k", "KeyK", 75); }, 200),
            ("an ad that comes late", async () => { await Js(MainPage, "sim.adStarts()"); await Task.Delay(2000); await Js(MainPage, "sim.adEnds(60)"); }, 200),
            ("an ad that comes late, and a press on the bar meanwhile, which YouTube does not take", async () => { await Js(MainPage, "sim.adStarts()"); await Task.Delay(700); await PressOn(".ytp-progress-bar-container"); await Task.Delay(700); await Js(MainPage, "sim.adEnds(60)"); }, 200),
            // It counts all the same: to lose a place is the smaller fault, to write over somebody's choice the greater one.
            ("a press on the bar that the page does not take", async () => { await Js(MainPage, "sim.deaf=true"); await PressOn(".ytp-progress-bar-container"); }, 60),
            ("a press on something that lies over the bar", async () => { await Js(MainPage, "document.querySelector('#cover').hidden=false"); await PressOn("#cover"); }, 200),
            ("Home on the page, which scrolls", () => KeyOn(null, "Home", "Home", 36), 200),
            ("End on the page, which scrolls", () => KeyOn(null, "End", "End", 35), 200),
            ("Home in the player, which goes to the start", () => KeyOn("#movie_player", "Home", "Home", 36), 0),
            ("an arrow on the volume", () => KeyOn(".ytp-volume-panel", "ArrowRight", "ArrowRight", 39), 200),
            ("an arrow in the menu", () => KeyOn(".ytp-menuitem", "ArrowLeft", "ArrowLeft", 37), 200),
            ("a right click on the bar", () => PressOn(".ytp-progress-bar-container", button: "right"), 200),
        })
        { Case("before it has played: " + what); await WhileItStarts(); await act(); await Js(MainPage, quick); await Stands(what, place, 1.5, 3000); }
    }

    static async Task Jumps()
    {
        // The line of a transcript, which PiPlay does not know: a real click where a moment can be hit, else the page's own jump in that moment.
        foreach (var (what, arms, place, speed) in new[]
        {
            ("a jump to 900 between PiPlay's look and its write", "sim.onLook=()=>sim.seekTo(900)", 900.0, 1.5),
            ("a jump to 900 right after PiPlay's write", "sim.onWrite=()=>sim.seekTo(900)", 900, 1.5),
            ("a jump to 900 100 ms after PiPlay's write", "sim.onWrite=()=>setTimeout(()=>sim.seekTo(900),100)", 900, 1.5),
            ("the page itself takes the place back to 60 at once", "sim.onWrite=()=>sim.seekTo(60)", 200, 1.5),
            ("the page itself takes the place back to 60 after 100 ms", "sim.onWrite=()=>setTimeout(()=>sim.seekTo(60),100)", 200, 1.5),
            ("speed 2 between PiPlay's look and its write", "sim.onLook=()=>sim.speed(2)", 200, 2),
            ("speed 2 100 ms after PiPlay's write", "sim.onWrite=()=>setTimeout(()=>sim.speed(2),100)", 200, 2),
            ("the page itself puts the speed back to 1 after 100 ms", "sim.onWrite=()=>setTimeout(()=>sim.speed(1),100)", 200, 1.5),
        })
        { Case(what); await Opens(); await JsUntil(MainPage, "sim.played()&&sim.now().at>60.4", 5_000); await Js(MainPage, arms); await Returns(); await Stands(what, place, speed, 2500); }

        Case("a line of the transcript, at 900, while the video still starts"); await WhileItStarts(); await PressOn("#transcript"); await Js(MainPage, "sim.buffer=60"); await Stands("a line of the transcript while the video still starts", 900, 1.5, 3000);
        Case("a line of the transcript, at 900, while the returned place buffers"); await Opens(); await JsUntil(MainPage, "sim.played()", 5_000); await Js(MainPage, "sim.buffer=1500"); await Returns(); await Task.Delay(600); await PressOn("#transcript"); await Stands("a line of the transcript while the returned place buffers", 900, 1.5, 3500);
        Case("a chapter, at 754, while the video still starts"); await WhileItStarts(); await PressOn("#chapter"); await Js(MainPage, "sim.buffer=60"); await Stands("a chapter while the video still starts", 754, 1.5, 3000);
    }

    static async Task Speeds()
    {
        foreach (var (what, act, speed) in new (string, Func<Task>, double)[]
        {
            ("speed 2 in the menu, by mouse", () => PressOn("[data-speed=\"2\"]"), 2),
            ("speed 2 in the menu, by Enter", () => KeyOn("[data-speed=\"2\"]", "Enter", "Enter", 13), 2),
            ("the speed slider, by arrow key", () => KeyOn(".ytp-speedslider", "ArrowRight", "ArrowRight", 39), 1.05),
            ("the speed slider, dragged to 2 in two seconds", () => PressOn(".ytp-speedslider", 0.43, hold: 1200, dragTo: 1), 2),
            ("Shift+period on a US keyboard", () => KeyOn(null, ">", "Period", 190, shift: true), 1.25),
            ("Shift+period on a Norwegian keyboard", () => KeyOn(null, ":", "Period", 190, shift: true), 1.25),
        })
        { Case("while the speed waits: " + what); await WhileItStarts("{buffer:3500}"); await act(); await Js(MainPage, "sim.buffer=60"); await Stands(what, 200, speed, 4500); }
    }

    /// <summary>The Popout ended on another video, so the main window loads that one's page at 200. PiPlay hears of it when the page has finished loading.</summary>
    static async Task ReturnsThatLoad()
    {
        foreach (var (what, act, picked, speed) in new (string, Func<Task>?, double, double)[]
        {
            ("nobody picks, and the page loads quickly", null, 200, 1.5),
            ("nobody picks, and it plays on to 205 before the page has finished loading", () => JsUntil(MainPage, "sim.now().at>=205", 10_000), 205, 1.5),
            ("754 picked on the bar before the page has finished loading", () => PressOn(".ytp-progress-bar-container", 754 / 1200.0), 754, 1.5),
            ("a line of the transcript, at 900, before the page has finished loading", () => PressOn("#transcript"), 900, 1.5),
            ("speed 2 picked before the page has finished loading", async () => { await Task.Delay(800); await PressOn("[data-speed=\"2\"]"); }, 200, 2),
        })
        {
            var place = picked; await Opens(); await JsUntil(MainPage, "sim.played()", 5_000); Case("a return that loads a page: " + what); Plan("{}", loads: act is null); var round = s_round;
            await Returns(video: Two); await JsUntil(MainPage, $"!!window.sim&&sim.round>{round}&&sim.played()", 8_000);
            if (act is not null) { await act(); await Task.Delay(600); place = Math.Max(place, At(await Sim(MainPage)) + 1.5); s_lastResource.TrySetResult(); }   // it never goes back
            await Stands(what, place, speed, 2500);
            var looks = s_seen.Where(x => x.At >= s_since && x.What.StartsWith("PiPlay ") && (x.What.Contains("look ") || x.What.Contains("looks "))).ToList(); Check($"{what}: PiPlay's looks count up in one go", looks.Count(x => x.What.Contains("begins")) == 1 && !looks.Any(x => x.What.Contains("again")), string.Join("; ", looks.Select(x => $"{x.At - s_since} ms {x.Page}: {x.What}")));
        }
    }

    /// <summary>A video that was paused in the Popout, the sound, and a page that hangs. YouTube starts the video of a page that a return loads by itself.</summary>
    static async Task PausesAndSound()
    {
        async Task Loads(string what, string plan, bool paused = true) { await Opens(); await JsUntil(MainPage, "sim.played()", 5_000); Case(what); Plan(plan); var round = s_round; await Returns(video: Two, paused: paused); await JsUntil(MainPage, $"!!window.sim&&sim.round>{round}&&sim.now().started", 8_000); }

        await Loads("a paused video comes back", "{}"); await Stands("a paused video comes back", 200, 1.5, 2000, paused: true);
        foreach (var (what, act) in new (string, Func<Task>)[] { ("the full-screen button", () => PressOn(".ytp-fullscreen-button")), ("the key for full screen", () => KeyOn(null, "f", "KeyF", 70)) })
        { await Loads($"{what}, while a paused video still starts", "{buffer:1500}"); await act(); await Task.Delay(300); await Js(MainPage, "sim.buffer=60"); await Stands($"{what}, while a paused video still starts", 200, 1.5, 3000, paused: true); }

        await Loads("an ad begins just as PiPlay pauses the video", "{adAtLook:true}"); await JsUntil(MainPage, "sim.now().ad", 5_000); await Task.Delay(1500); var during = await Sim(MainPage);
        Check("the ad plays on", during.GetProperty("ad").GetBoolean() && !during.GetProperty("paused").GetBoolean() && during.GetProperty("clock").GetDouble() > 1 && during.GetProperty("adPauses").GetInt32() == 0, during);
        await Js(MainPage, "sim.adEnds(60)"); await Stands("and the video is paused after it", 200, 1.5, 2500, paused: true);

        // M in the moment in which PiPlay hears that the page has loaded, and gives it the sound.
        foreach (var when in new[] { "just as the page has loaded", "while the page still loads" })
        {
            await Opens(); await JsUntil(MainPage, "sim.played()", 5_000); var name = $"M, {when}"; Case(name); Plan("{}", loads: false); var round = s_round; var core = MainPage.CoreWebView2; Task pressed = Task.CompletedTask;
            void Loaded(object? _, Microsoft.Web.WebView2.Core.CoreWebView2NavigationCompletedEventArgs e) { core.NavigationCompleted -= Loaded; pressed = KeyOn(null, "m", "KeyM", 77); }
            await Returns(video: Two); await JsUntil(MainPage, $"!!window.sim&&sim.round>{round}&&sim.played()", 8_000); await Task.Delay(600);
            if (when.StartsWith("just")) core.NavigationCompleted += Loaded; else await KeyOn(null, "m", "KeyM", 77);
            await Task.Delay(300); s_lastResource.TrySetResult(); await Task.Delay(500); await pressed; await Stands(name, 200, 1.5, 2000, muted: true);
        }

        Case("the page hangs for seven seconds at the return"); if (await PopsOut()) { _ = Js(MainPage, "sim.busy(7000)"); await Task.Delay(200); await Closed(); await Stands("a page that hangs for seven seconds at the return", 200, 1.5, 11_000); }
    }

    /// <summary>A real Popout, which plays at 200 and at 1.5 times the speed. The main window's video stopped at about 100.</summary>
    /// <param name="first">What happens in the main window just before.</param>
    static async Task<bool> PopsOut(string? first = null)
    {
        await Opens(start: 100); await JsUntil(MainPage, "sim.played()", 5_000); if (first is not null) { await Js(MainPage, first); await Task.Delay(600); }
        await Click(Named<Button>("PopOutButton")); if (!await Until(() => Player is { IsLoaded: true }, 15_000)) { Check("the Popout opens", false, WhyNoPopout()); return false; }
        var page = PageOf(Player!); await JsUntil(page, "!!window.sim&&sim.played()", 8_000); await Js(page, "sim.seekTo(200);sim.speed(1.5)");
        var read = await Until(() => Player?.ReturnSecondsForTests >= 200, 8_000); Check("PiPlay reads the Popout's position", read, Player?.ReturnSecondsForTests); await Task.Delay(500); return read;
    }

    static async Task AdsInTheMainWindow()
    {
        var popOut = Named<Button>("PopOutButton");
        Case("an ad shows in the main window when the video comes back");
        if (await PopsOut())
        {
            await Js(MainPage, "sim.adStarts()"); await Closed(); await Task.Delay(2500); var during = await Sim(MainPage);
            Check("the ad is left alone, and plays on", during.GetProperty("ad").GetBoolean() && !during.GetProperty("paused").GetBoolean() && during.GetProperty("clock").GetDouble() is > 1.5 and < 5 && during.GetProperty("speed").GetDouble() == 1 && during.GetProperty("writes").GetArrayLength() == 0, during);
            Check("the button is ready again meanwhile", popOut.IsEnabled && Equals(popOut.ToolTip, "Pop out the current video"), popOut.ToolTip);
            await Js(MainPage, "sim.adEnds(60)"); await Stands("after the ad", 200, 1.5); await Js(MainPage, "sim.seekTo(300)"); s_since = Ms; await Stands("only once: a jump of one's own afterwards", 300, 1.5);
        }
        foreach (var (what, act) in new (string, Func<Task>)[] { ("the play button", () => PressOn(".ytp-play-button")), ("the key K", () => KeyOn(null, "k", "KeyK", 75)), ("Skip", () => PressOn(".ytp-skip-ad-button")) })
        {
            Case($"popped out during an ad and paused in the Popout; back in the main window somebody uses {what}"); if (!await PopsOut("sim.adStarts()")) continue;
            await Js(PageOf(Player!), "sim.pause()"); await Task.Delay(900); await Closed(); await Task.Delay(1500); var stands = await Sim(MainPage); Check("the ad stands still, as PiPlay left it", stands.GetProperty("ad").GetBoolean() && stands.GetProperty("paused").GetBoolean(), stands);
            await act(); await Task.Delay(800); if (what != "Skip") await Js(MainPage, "sim.adEnds(60)"); await Stands($"{what}: the video plays after the ad", 200, 1.5, 2500);
        }
        Case("the volume is changed while the position waits behind an ad, and then a pop-out fails");
        if (await PopsOut())
        {
            var core = MainPage.CoreWebView2; var muted = core.IsMuted; core.IsMuted = false;   // the browser itself runs without sound
            await Js(MainPage, "sim.adStarts()"); await Closed(); await Task.Delay(800); await KeyOn(".ytp-volume-panel", "ArrowRight", "ArrowRight", 39); await Task.Delay(600); await Js(MainPage, "sim.stubborn=1e9");
            await Click(popOut); var fails = await Until(() => Dialog() is not null, 6_000) && Player is null; Dialog()?.Close(); await Task.Delay(700); var now = await Sim(MainPage);
            Check("the main window is heard again", fails && !now.GetProperty("muted").GetBoolean() && !core.IsMuted, $"the pop-out failed {fails}, window muted {core.IsMuted}, {now}"); core.IsMuted = muted;
            await Js(MainPage, "sim.adEnds(60)"); await Stands("and the position still comes after the ad", 200, 1.5, 2500);
        }
        Case("another video is opened before the ad is over");
        if (await PopsOut())
        {
            await Js(MainPage, "sim.adStarts()"); await Closed(); await Task.Delay(600); await PressOn(".ytp-next-button"); await JsUntil(MainPage, "sim.now().video==='OFFLINE0009'&&sim.played()", 6_000); await Stands("the next video is left as it is", 0, 1, 2000);
        }
        Case("popped out again before the ad is over");
        if (await PopsOut())
        {
            await Js(MainPage, "sim.adStarts()"); await Closed(); await Task.Delay(800); await Click(popOut); await Until(() => Player is { IsLoaded: true }, 12_000);
            Check("the new Popout starts at the position that was waiting", SecondsIn(Player?.CurrentLiveUrl) is >= 200 and < 210, Player?.CurrentLiveUrl); await Js(MainPage, "sim.adEnds(60)"); await Task.Delay(2000); var now = await Sim(MainPage);
            Check("and the main window stays silent", now.GetProperty("paused").GetBoolean() && now.GetProperty("muted").GetBoolean(), now); await Closed();
        }
    }

    /// <summary>Another video is opened. The address names it 1.5 seconds before the player has it, so PiPlay looks in between, and the time of the one before must not go along.</summary>
    static async Task Moves()
    {
        const string slow = "{follows:1500}"; var popOut = Named<Button>("PopOutButton"); s_plans["Popout"] = slow;
        void NoOldTime(string what, string? address, string? video = null) => Check($"{what}, without the old time", VideoIn(address) is { Length: > 0 } id && id != One && (video is null || id == video) && SecondsIn(address) is null or < 60, address);
        foreach (var (how, where, atOnce) in new[] { ("a recommendation", "#related a", false), ("the player's Next button", ".ytp-next-button", false), ("a recommendation, and back at once", "#related a", true) })
        {
            Case($"in the Popout: {how}"); if (!await PopsOut()) continue; var p = Player!; var held = new List<string>(); var wrong = false;
            await Js(PageOf(p), $"document.querySelector('{where}').click()"); await Until(() => p.ReturnVideoId != One, 3_000); var to = p.ReturnVideoId;
            for (var end = Ms + (atOnce ? 0 : 3500); Ms < end; await Task.Delay(8)) { var now = $"{p.ReturnVideoId} at {p.ReturnSecondsForTests?.ToString() ?? "an unknown time"}"; if (held.LastOrDefault() != now) held.Add(now); wrong |= p.ReturnVideoId != One && p.ReturnSecondsForTests >= 150; }
            if (!atOnce) { Check($"after {how}, PiPlay never holds the old time for the new video", !wrong, string.Join("; ", held)); Check($"after {how}, PiPlay follows the new video's own time", p.ReturnSecondsForTests is > 0 and < 60, p.ReturnSecondsForTests); }
            await Closed(); await Task.Delay(300); NoOldTime($"after {how}, the main window goes to the new video", MainPage.CoreWebView2.Source, to);
        }
        foreach (var byAuto in new[] { false, true })
        {
            Case($"in the main window: another video, and out {(byAuto ? "by Auto" : "at once")}"); if (byAuto) { await Opens(slow, 200); await JsUntil(MainPage, "sim.played()", 5_000); await SetAuto(true); await Until(() => Player is { IsLoaded: true }, 12_000); await Closed(); await Task.Delay(1000); }   // Auto takes the open video first
            else { await Opens(slow, 200); await JsUntil(MainPage, "sim.played()", 5_000); await Task.Delay(500); }
            await PressOn("#related a"); await Until(() => VideoIn(MainPage.CoreWebView2.Source) == Two, 2_000); if (!byAuto) Press(popOut);
            await Until(() => Player is { IsLoaded: true }, 12_000); NoOldTime("the Popout starts the new video", Player?.CurrentLiveUrl, Two); await Closed(); await SetAuto(false);
        }
        s_plans["Popout"] = "{}";
    }

    /// <summary>Live streams, whose clocks were measured by `live` and `live-back`. A main window that has been open for two minutes, and a Popout at 1.5 times the speed.</summary>
    static async Task Streams()
    {
        const int away = 600; double Behind(JsonElement now) => now.GetProperty("behind").GetDouble(); var popOut = Named<Button>("PopOutButton");
        // Who is ten minutes behind the live picture, and what happens: an ad shows, or somebody presses LIVE. The player tells of the ad then, as if nobody could
        // go back, and here for a moment after it too. Or YouTube begins the main window's page at the first second that it still has. Its element ends an hour after that,
        // so the live picture lies beyond its end. Or the Popout lasts, and the page that stands still meanwhile does not hear how far the live picture has gone.
        (string At, int Main, int Popout, string Then)[] cases = [("at the live picture", 0, 0, ""), ("the main window ten minutes behind", away, 0, ""), ("the Popout ten minutes behind", 0, away, ""),
            ("the main window ten minutes behind, popped out during an ad", away, 0, "out"), ("the main window's ad ends ten seconds further ahead", away, 0, "back"), ("the Popout closes during an ad", 0, 0, "Popout"),
            ("LIVE is pressed as soon as PiPlay has written the place", 0, away, "LIVE"), ("LIVE is pressed just as the main window's ad ends", 0, away, "LIVE after an ad"),
            ("the main window's page begins at the start, and Auto takes it before anything has loaded", 0, 0, "Auto"), ("the main window's page begins at the start, and Pop out video is pressed before anything has loaded", 0, 0, "early"),
            ("the main window's page begins at the start, and LIVE is pressed in the Popout", 0, 0, "Popout LIVE"), ("the Popout has it for three minutes", 0, 0, "long"), ("the Popout has it for three minutes, and ends one minute behind", 0, 60, "long")];
        foreach (var (what, age, dvr) in new[] { ("old, viewers may go back", 8840000, true), ("old, they may not", 8840000, false), ("younger than 13 hours", 30000, true) })
            foreach (var (at, there, here, then) in cases.Where(c => dvr || c.Main + c.Popout == 0 && !c.At.Contains("begins at the start")))
            {
                var name = $"a stream, {what}; {at}"; Case(name); var live = $"age:{age}{(dvr ? "" : ",dvr:false")}";
                if (then == "Auto") { Plan("{}"); s_main.NavigateTo($"https://www.youtube.com/watch?v={Two}"); await JsUntil(MainPage, $"!!window.sim&&sim.now().video==='{Two}'&&sim.played()", 8_000); await SetAuto(true); await Until(() => Player is { IsLoaded: true }, 12_000); await Closed(); await Task.Delay(500); }   // it takes the open video first
                var fromStart = at.Contains("begins at the start"); s_plans["Popout"] = $"{{live:{{{live}}}}}"; await Opens($"{{live:{{{live},open:120,first:{(fromStart ? "true" : "false")}}}{(then is "Auto" or "early" ? ",empty:700" : "")}}}", start: 0);
                if (then == "early") { await JsUntil(MainPage, "!document.querySelector('video').paused", 5_000); Press(popOut); }
                else if (then != "Auto")
                {
                    await JsUntil(MainPage, "sim.played()", 5_000); if (there > 0) { await Js(MainPage, $"sim.seekTo(sim.now().at-{there})"); await JsUntil(MainPage, "sim.now().plays", 5_000); }
                    await Task.Delay(1000); if (then == "out") { await Js(MainPage, "sim.adStarts()"); await Task.Delay(1000); } await Click(popOut);
                }
                if (!await Until(() => Player is { IsLoaded: true }, 12_000)) { Check($"{name}: the Popout opens", false, WhyNoPopout()); Dialog()?.Close(); await SetAuto(false); continue; }
                var page = PageOf(Player!); var address = Player!.CurrentLiveUrl; await JsUntil(page, "!!window.sim&&sim.now().plays", 8_000); await Task.Delay(1000); var popout = await Sim(page);
                // PiPlay reads whole seconds. One that has played less than that, or nothing, has no place, and no time in the address means the live picture.
                var main = await Sim(MainPage); var goal = !fromStart ? there : main.GetProperty("played").GetBoolean() && main.GetProperty("told").GetDouble() >= 1 ? Behind(main) : 0;
                Check($"{name}: the Popout {(goal > 0 || !fromStart ? "goes on where the main window was" : "shows the live picture")}", Math.Abs(Behind(popout) - goal) < 8, FormattableString.Invariant($"{Behind(popout):0.0} s behind the live picture instead of {goal:0}; {address}"));
                if (then == "long") { await Js(MainPage, "sim.passes(180)"); await Js(page, "sim.passes(180)"); s_epoch -= 180_000; await Js(page, "document.querySelector('.ytp-live-badge').click()"); await JsUntil(page, "sim.now().plays&&sim.now().behind<5", 5_000); }
                if (here > 0) { await Js(page, $"sim.seekTo(sim.now().at-{here})"); await JsUntil(page, "sim.now().plays", 5_000); }
                if (then == "Popout LIVE") { await Js(page, "document.querySelector('.ytp-live-badge').click()"); await JsUntil(page, "sim.now().plays&&sim.now().behind<5", 5_000); }
                await Js(page, "sim.speed(1.5)"); await Task.Delay(1500); if (then == "Popout") { await Js(page, "sim.adStarts()"); await Task.Delay(1500); }
                popout = await Sim(page); if (then is "back" or "LIVE after an ad") await Js(MainPage, "sim.adStarts()"); await Closed();
                if (then is "out" or "back") { await Task.Delay(1000); await Js(MainPage, $"sim.adEnds(60,{(then == "back" ? "10,450" : "0")})"); }
                if (then == "LIVE") { for (var end = Ms + 5_000; Ms < end && await Js(MainPage, "sim.writes.some(w=>w.startsWith('time'))") != "true";) await Task.Delay(5); await PressOn(".ytp-live-badge", hold: 10); }
                if (then == "LIVE after an ad") { await Task.Delay(1000); var press = PressOn(".ytp-live-badge", hold: 250); await Task.Delay(150); await Js(MainPage, "sim.adEnds(60)"); await press; }
                await Task.Delay(3000); var back = await Sim(MainPage); var writes = back.GetProperty("writes").EnumerateArray().Select(x => x.GetString()!).ToList(); var wanted = then.StartsWith("LIVE") ? 0 : Behind(popout); var off = Behind(back) - wanted;
                Check($"{name}: the main window {(then.StartsWith("LIVE") ? "stays at the live picture" : "goes on where the Popout was")}, at speed 1.5", Math.Abs(off) < (dvr ? 5 : 12) && back.GetProperty("plays").GetBoolean() && back.GetProperty("speed").GetDouble() == 1.5 && (then == "LIVE after an ad" || writes.Any(w => w.StartsWith("time")) == dvr) && writes.Count(w => w.StartsWith("time")) <= 3 && !writes.Any(w => w.Contains("AD")),
                    FormattableString.Invariant($"{Behind(back):0.0} s behind the live picture instead of {wanted:0.0}{(back.GetProperty("plays").GetBoolean() ? "" : ", and stands still")}, at speed {back.GetProperty("speed").GetDouble()}; PiPlay set: {string.Join(", ", writes)}"));
                if (then == "Auto") await SetAuto(false);
            }
        s_plans["Popout"] = "{}";
    }

    /// <summary>Pages that do not do what PiPlay asks: they do not stop their video, start it again, never name it, or have none.</summary>
    static async Task PagesThatResist()
    {
        var popOut = Named<Button>("PopOutButton"); var core = MainPage.CoreWebView2; core.IsMuted = false;   // the browser itself runs without sound
        foreach (var (what, ms) in new[] { ("never", "1e9"), ("after 350 ms", "350") })
        {
            Case($"a page that stops its video {what}"); await Opens($"{{stubborn:{ms}}}"); await JsUntil(MainPage, "sim.played()", 5_000); var pressed = Ms; await Click(popOut); await Until(() => Player is { IsLoaded: true } || Dialog() is not null, 12_000); var took = Ms - pressed;
            var said = ReadShared(AppPathsLog).LastOrDefault(l => l.Contains("attempt")) ?? "nothing";
            if (what == "never")
            {
                Check("a page that never stops its video ends the launch, after about a second", Dialog() is not null && Player is null && took is > 900 and < 4000, $"{took} ms, dialog {Dialog()?.Title}, log: {said}");
                Check("and the window is no longer muted while the message is up", !core.IsMuted); Dialog()?.Close(); await Task.Delay(500); var now = await Sim(MainPage); Check("and it plays with sound", now.GetProperty("plays").GetBoolean() && !now.GetProperty("muted").GetBoolean() && !core.IsMuted, now);
            }
            else { Check("a page that needs a moment still pops out", Player is not null && Dialog() is null, $"{took} ms, log: {said}"); Dialog()?.Close(); await Closed(); }
        }

        Case("the video starts again by itself, with sound, while the Popout has it");
        if (await PopsOut())
        {
            await Js(MainPage, "sim.restarts()"); var ran = await JsUntil(MainPage, "!sim.now().paused&&!sim.now().muted", 500); var muted = core.IsMuted; var from = Ms; var stopped = await JsUntil(MainPage, "sim.now().paused", 2_500);
            Check("it is not heard, and is paused again", ran && muted && stopped, $"it ran {ran}, window muted {muted}, paused again after {Ms - from} ms"); await Closed(); await Task.Delay(500);
            var back = await Sim(MainPage); Check("and after the return it plays with sound", !back.GetProperty("paused").GetBoolean() && !back.GetProperty("muted").GetBoolean() && !core.IsMuted, back);
        }

        Case("a player that goes on giving another name than the address"); await Opens(); await JsUntil(MainPage, "sim.played()", 5_000); await SetAuto(true); await Until(() => Player is { IsLoaded: true }, 12_000); await Closed(); await Task.Delay(1000);   // Auto takes the open video first
        await Js(MainPage, "sim.name='AAAAAAAAAAA'"); await PressOn("#related a"); var clock = Ms; var opened = await Until(() => Player is { IsLoaded: true }, 20_000);
        Check("Auto still opens such a video, after ten seconds", opened && Ms - clock > 9_000 && VideoIn(Player?.CurrentLiveUrl) == Two, $"after {Ms - clock} ms: {Player?.CurrentLiveUrl ?? WhyNoPopout()}"); await Closed(); await SetAuto(false);

        Case("a page without a player"); Plan("{player:false}"); var notice = Named<Border>("SourceNotice"); var asked = Ms; s_main.OpenProfile(Settings.Profiles[1]);
        Check("a profile on whose page there is no video says why nothing pops out", await Until(() => notice.IsVisible, 20_000) && Player is null && Dialog() is null, $"after {Ms - asked} ms: {Named<TextBlock>("SourceNoticeText").Text}"); Shot("offline-notice", s_main);
        var top = MainPage.TranslatePoint(new(0, 0), s_main).Y; await Click(Named<Button>("SourceNoticeCloseButton")); Check("Dismiss takes it away, and the page moves up", !notice.IsVisible && MainPage.TranslatePoint(new(0, 0), s_main).Y < top);
        Plan("{}"); s_main.OpenProfile(Settings.Profiles[0]); Check("a profile whose video does come still pops out", await Until(() => Player is { IsLoaded: true }, 20_000) && !notice.IsVisible); await Closed();
    }
    static string AppPathsLog => PiPlay.Services.AppPaths.LogFile;
}
