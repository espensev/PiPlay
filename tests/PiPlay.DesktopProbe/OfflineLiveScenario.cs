using System.Windows.Controls;
using Microsoft.Web.WebView2.Wpf;

internal static partial class Program
{
    // Freeze a real, played media element on a boundary. A seek can report the destination before the video is there.
    static async Task<Stream> StandAt(WebView2 page, double seconds)
    {
        var target = seconds.ToString(System.Globalization.CultureInfo.InvariantCulture);
        await Js(page, $"sim.pause(); sim.seekTo({target})");
        if (!await JsUntil(page, $"sim.played() && sim.now().paused && !document.querySelector('video').seeking && Math.abs(sim.now().clock-{target})<.001", 5000)
            || await LiveNow(page) is not { Live: true, HasPlayed: true, Paused: true, Told: { } told } s || Math.Abs(told - seconds) >= .001)
            throw new InvalidOperationException($"SETUP FAILED: the offline stream did not stand at {target}: {await LiveNow(page)}");
        return s;
    }

    static async Task<WebView2> StreamPopout(string plan)
    {
        s_plans["Popout"] = plan;
        await Click(Named<Button>("PopOutButton"));
        if (!await Until(() => Player is { IsLoaded: true }, 12_000)) throw new InvalidOperationException("the Popout did not open: " + WhyNoPopout());
        var page = PageOf(Player!);
        if (!await JsUntil(page, "!!window.sim && !document.querySelector('video').paused", 8000))
            throw new InvalidOperationException("the Popout did not start");
        return page;
    }

    // Use Bring video back, which asks the Popout for its final state even before the next timer tick.
    static async Task BringStreamBack()
    {
        await Click(Named<Button>("PopOutButton"));
        if (!await Until(() => Player is null, 8000)) throw new InvalidOperationException("Bring video back did not close the Popout");
    }

    static async Task StreamPositions()
    {
        // In a measured case both pages began at the start of a stream when the address had no time.
        // Use a different position on return so leaving the Source where it was cannot pass.
        const string stream = "{live:{age:7435,first:true}}";
        const string empty = "{live:{age:7435,first:true},empty:5000}";
        Case("an unplayed Source opens at the live picture");
        await Opens(empty, start: 0);
        if (!await JsUntil(MainPage, "!document.querySelector('video').paused", 5000) || await LiveNow(MainPage) is not { HasPlayed: false } unplayed)
            throw new InvalidOperationException("SETUP FAILED: expected the Source before playback");
        var page = await StreamPopout("{live:{age:7435}}");
        var opened = await LivePlays(page, 5000);
        Check("an unplayed Source opens live", OpensLive(unplayed) && opened is { AtHead: true, Plays: true }, opened);
        await BringStreamBack();

        Case("a Popout closed before its first data leaves the Source where it stood");
        await Opens(stream, start: 0);
        await JsUntil(MainPage, "sim.played()", 5000);
        await StandAt(MainPage, 165);
        page = await StreamPopout(empty);
        if (await LiveNow(page) is not { HasPlayed: false, Paused: false })
            throw new InvalidOperationException("SETUP FAILED: expected the Popout playing before its first data");
        var closed = Ms;
        await BringStreamBack();
        await Task.Delay(500);
        var stayed = await LiveNow(MainPage);
        // The Popout has a play state even before its first frame. The Source resumes
        // where it paused, without inheriting an unplayed clock (ReturnPolicyTests).
        var writes = await Js(MainPage, "sim.writes.filter(x=>x.startsWith('time '))");
        Check("an unplayed Popout resumes the Source without seeking",
            s_main.LastRestoreForTests is { Seconds: null, Play: true } && writes == "[]"
            && stayed is { Plays: true, Told: > 165 } && stayed.Told - 165 <= (Ms - closed) / 1000.0 + .25,
            $"restore {s_main.LastRestoreForTests}, time writes {writes}, Source {stayed}");

        foreach (var (there, back) in new (double, double)[] { (.2, 165), (1, 999), (165, 1000), (999, 1001), (1000, .2), (1001, 1) })
        {
            Case(FormattableString.Invariant($"a live stream out at {there} s, back at {back} s"));
            await Opens(stream, start: 0);
            await JsUntil(MainPage, "sim.played()", 5000);
            var source = await StandAt(MainPage, there);
            page = await StreamPopout(stream);
            var address = Player!.CurrentLiveUrl;
            opened = await LivePlays(page, 5000);
            Check(FormattableString.Invariant($"played at {there} s: {(there < 1 ? "opens live" : "keeps its second")}"),
                OpensLive(source) == (there < 1) && opened is { Plays: true } && (there < 1
                    ? opened.AtHead == true
                    : SecondsIn(address) == (int)there && opened.Told - there is >= 0 and < 1),
                $"Source {source}; {address}; Popout {opened}");
            await StandAt(page, back);
            await BringStreamBack();
            await Task.Delay(1000);
            var returned = await LiveNow(MainPage);
            Check(FormattableString.Invariant($"played at {back} s: returns second {(int)back}, still paused"),
                s_main.LastRestoreForTests?.Seconds == (int)back && returned is { HasPlayed: true, Paused: true }
                && returned.Told - (int)back is >= 0 and < 1, $"restored {s_main.LastRestoreForTests}; Source {returned}");
        }
        s_plans["Popout"] = "{}";
    }

    static async Task AdvancingStreams()
    {
        // Advance the stream clock of both pages by 165 s. Only the playing page learns its new edge.
        const string stream = "{live:{age:30000}}";
        foreach (var behind in new[] { 0, 120 })
        {
            Case($"the live edge advances 165 s, watching {behind} s behind");
            // Start there directly: visiting the head first would leave the return target in its minute of buffered data.
            var addressTime = behind == 0 ? 0 : 30000 + (int)((Ms - s_epoch) / 1000) - behind;
            await Opens(stream, start: addressTime);
            if (await LivePlays(MainPage, 5000) is not { } source || source.Head - source.Told - behind is not (> -5 and < 5))
                throw new InvalidOperationException($"SETUP FAILED: expected the Source {behind} s behind");
            var page = await StreamPopout(stream);
            var start = await LivePlays(page, 5000);
            Check($"opens {behind} s behind", start is { Plays: true } && start.Head - start.Told - behind is > -5 and < 5, start);
            await Js(MainPage, "sim.passes(165)");
            await Js(page, "sim.passes(165); sim.seekTo(sim.now().at+165)");
            await Task.Delay(1000);
            var target = await LiveSoon(page);
            var stopped = await LiveSoon(MainPage);
            if (!target.Plays || !stopped.Paused || target.Head - start?.Head is not (>= 165 and < 170)
                || target.Told - stopped.Head is not > 15 || target.Head - target.Told - behind is not (> -5 and < 5))
                throw new InvalidOperationException($"SETUP FAILED: expected a target past the old edge. Source {stopped}; Popout {target}");
            Say($"     old edge {stopped.Head}, new edge {target.Head}, returning {target.Told}");
            var at = Ms;
            await BringStreamBack();
            await Task.Delay(3000);
            var returned = await LiveSoon(MainPage);
            var off = returned.Told - target.Told - (Ms - at) / 1000.0;
            Check($"returns {behind} s behind the advancing edge", returned.Plays && off is > -5 and < 5 && returned.AtHead == (behind == 0),
                FormattableString.Invariant($"{off:0.0} s off; {returned}; writes {await Js(MainPage, "sim.writes")}"));
        }
        s_plans["Popout"] = "{}";
    }
}
