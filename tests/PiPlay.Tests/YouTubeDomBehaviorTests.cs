using System.Diagnostics;
using System.IO;
using System.Text.Json;
using System.Text.RegularExpressions;
using PiPlay.Services;

namespace PiPlay.Tests;

[Trait(TestCategories.Key, TestCategories.Logic)]
public class YouTubeDomBehaviorTests
{
    private const string Nonce = "0123456789abcdef0123456789abcdef";
    private const string DocumentToken = "fedcba9876543210fedcba9876543210";
    private const string ReplacementDocumentToken = "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa";
    private static readonly PlayerFirstSurfaceAppearance AsNew = new("#2BAED0", true, 2500, false, false, false);
    private static readonly string Drag = YouTubeDomBridge.BuildPassiveSurfaceDragScript(Nonce, 4, 4);

    // Page title, and what both the Popout's top bar and the Focused overlay show for it.
    public static TheoryData<string, string> TitleCases => new()
    {
        { "Name - YouTube", "Name" },
        { "(3) Name - YouTube", "Name" },
        { "(999+) Name - YouTube", "Name" },
        { "(20+) (I Can't Get No) Satisfaction - YouTube", "(I Can't Get No) Satisfaction" },
        { "(1999) Live set - YouTube", "(1999) Live set" },
        { "(3)Name", "(3)Name" },
        { "Name (3) - YouTube", "Name (3)" },
        { "All about- YouTube", "All about- YouTube" },
        { "YouTube", "" },
        { "(1) YouTube", "" },
        { "  Name - youtube  ", "Name" },
        { "(1) - YouTube", "(1)" },
        { "(2) (1) - YouTube", "(1)" },
    };

    [Theory]
    [MemberData(nameof(TitleCases))]
    public void Popout_titles_drop_the_notification_count_and_the_site_name(string pageTitle, string shown) =>
        Assert.Equal(shown, PlayerWindow.CleanStageTitle(pageTitle));

    private static readonly PlayerState Seen = new(12, false, 120, 1, false, 1)
    {
        DocumentUrl = "https://www.youtube.com/watch?v=AAAAAAAAAAA", InPlayer = "AAAAAAAAAAA", WaitDocument = DocumentToken, Look = 1,
    };

    [Fact]
    public async Task Generated_surface_scripts_enforce_executable_dom_compliance_Q3_Q5_Q8()
    {
        var repoRoot = Path.GetFullPath(Path.Combine(XamlTestFiles.SrcDir, "..", ".."));
        var harnessPath = Path.Combine(
            repoRoot, "tests", "PiPlay.Tests", "Infrastructure", "YouTubeDomBehaviorHarness.cjs");
        Assert.True(File.Exists(harnessPath), $"DOM behavior harness was not found at {harnessPath}.");

        var input = JsonSerializer.Serialize(new
        {
            nonce = Nonce,
            documentToken = DocumentToken,
            replacementDocumentToken = ReplacementDocumentToken,
            passiveScript = YouTubeDomBridge.BuildPassiveSurfaceDragScript(Nonce, 4, 4),
            passiveAuthorizeScript = YouTubeDomBridge.BuildPassiveSurfaceDocumentTokenScript(DocumentToken),
            passiveReauthorizeScript = YouTubeDomBridge.BuildPassiveSurfaceDocumentTokenScript(ReplacementDocumentToken),
            focusedScript = YouTubeDomBridge.BuildPlayerFirstSurfaceScript(
                Nonce, "#2BAED0", fadeEnabled: true, fadeDelayMs: 2500),
            focusedAuthorizeScript = YouTubeDomBridge.BuildPlayerFirstDocumentTokenScript(DocumentToken),
            focusedStateRequestScript = YouTubeDomBridge.BuildPlayerFirstStateRequestScript(),
            focusedWithdrawScript = YouTubeDomBridge.BuildDeactivatePlayerFirstSurfaceScript(),
            focusedShownScript = YouTubeDomBridge.BuildPlayerFirstShownScript(DocumentToken),
            // Whole, as the window sends them.
            focusedOpenScript = PlayerFirstSurfaceBridge.OpeningScript(Nonce, AsNew, DocumentToken),
            focusedOpenSavedPinnedScript = PlayerFirstSurfaceBridge.OpeningScript(
                Nonce, AsNew with { PageSaved = true, Topmost = true }, DocumentToken),
            passiveOpenScript = PlayerSurfaceDragBridge.OpeningScript(Drag, DocumentToken),
            passiveReopenScript = PlayerSurfaceDragBridge.OpeningScript(Drag, ReplacementDocumentToken),
            focusedConfigurePinnedMaxScript = YouTubeDomBridge.BuildPlayerFirstConfigurationScript(
                "#FF5500", fadeEnabled: true, fadeDelayMs: 1800, topmost: true, maximized: true, pageSaved: false),
            focusedConfigureUnpinnedRestoreScript = YouTubeDomBridge.BuildPlayerFirstConfigurationScript(
                "#2BAED0", fadeEnabled: true, fadeDelayMs: 2500, topmost: false, maximized: false, pageSaved: false),
            focusedSavedScript = YouTubeDomBridge.BuildPlayerFirstSurfaceScript(
                Nonce, "#2BAED0", fadeEnabled: true, fadeDelayMs: 2500, pageSaved: true),
            focusedConfigureSavedScript = YouTubeDomBridge.BuildPlayerFirstConfigurationScript(
                "#2BAED0", fadeEnabled: true, fadeDelayMs: 2500, topmost: false, maximized: false, pageSaved: true),
            focusedConfigureUnsavedScript = YouTubeDomBridge.BuildPlayerFirstConfigurationScript(
                "#2BAED0", fadeEnabled: true, fadeDelayMs: 2500, topmost: false, maximized: false, pageSaved: false),
            focusedConfigureSavedPinnedScript = YouTubeDomBridge.BuildPlayerFirstConfigurationScript(
                "#2BAED0", fadeEnabled: true, fadeDelayMs: 2500, topmost: true, maximized: false, pageSaved: true),
            titleCases = TitleCases.Select(row => new[] { (string)((object[])row)[0], (string)((object[])row)[1] }),
            suppressScript = YouTubeDomBridge.SuppressPlaybackScript,
            readStateScript = YouTubeDomBridge.ReadStateScript,
            waitingLookScript = YouTubeDomBridge.BuildWaitingLookScript("wait-1", DocumentToken),
            returnScripts = new
            {
                retime = YouTubeDomBridge.BuildRetimeScript("wait-1", Seen, 95, 1.5),
                retimeSpeedOnly = YouTubeDomBridge.BuildRetimeScript("wait-1", Seen, null, 1.5),
                pause = YouTubeDomBridge.BuildRetimeScript("wait-1", Seen, null, null, pause: true),
                sound = YouTubeDomBridge.BuildApplySoundScript(0.4, true),
            },
        });

        var startInfo = new ProcessStartInfo
        {
            FileName = "node",
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
        };
        startInfo.ArgumentList.Add(harnessPath);

        using var process = new Process { StartInfo = startInfo };
        Assert.True(process.Start(), "Node DOM behavior harness did not start.");

        var standardOutput = process.StandardOutput.ReadToEndAsync();
        var standardError = process.StandardError.ReadToEndAsync();
        await process.StandardInput.WriteAsync(input);
        process.StandardInput.Close();

        var exitTask = process.WaitForExitAsync();
        var completed = await Task.WhenAny(exitTask, Task.Delay(TimeSpan.FromSeconds(15)));
        if (completed != exitTask)
        {
            try { process.Kill(entireProcessTree: true); } catch { /* best-effort timeout cleanup */ }
            Assert.Fail("Node DOM behavior harness exceeded the 15-second deterministic-test budget.");
        }

        await exitTask;
        var output = await standardOutput;
        var error = await standardError;
        var diagnostics = $"{output}{Environment.NewLine}{error}".Trim();

        Assert.True(process.ExitCode == 0,
            $"Node DOM behavior harness exited with code {process.ExitCode}.{Environment.NewLine}{diagnostics}");
        Assert.Contains("DOM HARNESS PASS", output, StringComparison.Ordinal);
    }

    private const string ReadState = """{"documentUrl":"https://www.youtube.com/watch?v=BBBBBBBBBBB","videoId":"AAAAAAAAAAA","currentTime":200,"paused":false,"hasPlayed":true,"started":true,"duration":635,"volume":0.4,"muted":true,"playbackRate":1.5}""";

    [Fact]
    public void The_live_edge_and_the_actual_place_are_separate()
    {
        var raw = ReadState.Replace("200", """0,"isLive":true,"liveEdge":7435""");
        var state = YouTubeDomBridge.ParsePlayerState(raw)!;
        Assert.True(state.IsLive);
        Assert.Equal(0, state.CurrentTime);
        Assert.Equal(7435, state.LiveEdge);
        Assert.Null(YouTubeDomBridge.ParsePlayerState(raw.Replace("7435", "1e15"))!.LiveEdge);
    }

    [Fact]
    public void Playback_state_is_read_with_the_video_it_belongs_to()
    {
        var state = YouTubeDomBridge.ParsePlayerState(ReadState)!;

        Assert.Equal((200, false, 635, 0.4, true, 1.5),
            (state.CurrentTime, state.Paused, state.Duration, state.Volume, state.Muted, state.PlaybackRate));
        Assert.Equal(("https://www.youtube.com/watch?v=BBBBBBBBBBB", "AAAAAAAAAAA"), (state.DocumentUrl, state.VideoId));
        Assert.True(state.IsOf("AAAAAAAAAAA"));
        Assert.False(state.IsOf("BBBBBBBBBBB"));
        Assert.True(state.HasPlayed);
        Assert.False(YouTubeDomBridge.ParsePlayerState(ReadState.Replace("\"hasPlayed\":true", "\"hasPlayed\":false"))!.HasPlayed);
    }

    [Theory]
    [InlineData("music", "BBBBBBBBBBB", 9, "AAAAAAAAAAA")]
    [InlineData("music", "BBBBBBBBBBB", 10, "BBBBBBBBBBB")]
    [InlineData("music", "CCCCCCCCCCC", 60, "AAAAAAAAAAA")]
    [InlineData("music", null, 60, "AAAAAAAAAAA")]
    [InlineData("www", "BBBBBBBBBBB", 60, "AAAAAAAAAAA")]
    public void Only_Music_can_have_two_lasting_names_for_a_video(string host, string? shown, int seconds, string plays)
    {
        var state = YouTubeDomBridge.ParsePlayerState(ReadState.Replace("www.", $"{host}."))!
            .Settle(shown is null ? null : $"https://{host}.youtube.com/watch?v={shown}", TimeSpan.FromSeconds(seconds));

        Assert.True(state.IsOf(plays));
        Assert.Equal(200, state.CurrentTime);
    }

    [Fact]
    public void Under_an_address_without_a_video_the_players_name_stays()
    {
        const string home = "https://music.youtube.com/";
        var state = YouTubeDomBridge.ParsePlayerState(ReadState.Replace("https://www.youtube.com/watch?v=BBBBBBBBBBB", home))!;

        Assert.Equal("AAAAAAAAAAA", state.Settle(home, TimeSpan.FromMinutes(5)).VideoId);
    }

    [Theory]
    [InlineData("\"currentTime\":200", "\"currentTime\":null")]   // an ad, and the player does not say
    [InlineData("\"playbackRate\":1.5", "\"playbackRate\":null")]
    public void What_an_ad_hides_is_unknown_not_zero(string known, string hidden)
    {
        var state = YouTubeDomBridge.ParsePlayerState(ReadState.Replace(known, hidden))!;

        Assert.True(state.CurrentTime is null ^ state.PlaybackRate is null);
        Assert.Equal("AAAAAAAAAAA", state.VideoId);
    }

    [Theory]
    [InlineData("\"videoId\":null,")]
    [InlineData("\"videoId\":\"\",")]
    [InlineData("\"videoId\":\"not an id\",")]
    [InlineData("\"videoId\":7,")]
    [InlineData("")]
    public void A_player_that_does_not_name_its_video_leaves_the_address_to_count(string videoId)
    {
        var state = YouTubeDomBridge.ParsePlayerState(ReadState.Replace("\"videoId\":\"AAAAAAAAAAA\",", videoId))!;

        Assert.Null(state.VideoId);
        Assert.Equal(200, state.CurrentTime);
        Assert.True(state.IsOf("BBBBBBBBBBB"));
        Assert.False(state.IsOf("AAAAAAAAAAA"));
    }

    [Theory]
    [InlineData("null")]
    [InlineData("not json")]
    [InlineData("[]")]
    public void A_page_without_a_video_has_no_playback_state(string raw) =>
        Assert.Null(YouTubeDomBridge.ParsePlayerState(raw));

    [Fact]
    public void Time_speed_and_pause_are_written_in_one_script_after_all_its_questions()
    {
        // What the script does is tested in the harness. This holds that no other one appears beside it.
        var lines = Directory.EnumerateFiles(XamlTestFiles.SrcDir, "*.cs", SearchOption.AllDirectories)
            .Where(path => !path.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}"))
            .SelectMany(path => File.ReadLines(path))
            .Select(line => line.Trim())
            .ToArray();
        const string pause = "if (pause) v.pause();";
        Assert.Equal([pause, "v.pause();"], lines.Where(line => line.Contains(".pause()")));   // the other silences the Source
        string[] writes = [.. lines.Where(line => Regex.IsMatch(line, @"\.(currentTime|playbackRate)\s*=(?!=)|\.(seekTo|setPlaybackRate)\(")), pause];
        Assert.Equal(3, writes.Length);

        var script = YouTubeDomBridge.BuildRetimeScript("wait-1", Seen, 95, 1.5, pause: true);
        Assert.All(writes, line => Assert.True(script.IndexOf(line, StringComparison.Ordinal) > script.LastIndexOf("refuse(", StringComparison.Ordinal)));
    }

    [Fact]
    public void The_answer_to_a_write_tells_whether_it_was_allowed_and_where_the_video_stood()
    {
        Assert.Equal(new RetimeResult("an ad is showing"), YouTubeDomBridge.ParseRetimeResult("""{"refused":"an ad is showing"}"""));
        Assert.Equal(new RetimeResult(null, "TypeError", 12.4, 95, 1),
            YouTubeDomBridge.ParseRetimeResult("""{"error":"TypeError","from":12.4,"aim":95,"fromRate":1}"""));
        Assert.Equal(new RetimeResult(), YouTubeDomBridge.ParseRetimeResult("{}"));   // LateSeekTests: no success either
    }

    [Theory]
    [InlineData("true")]
    [InlineData("null")]
    [InlineData("7")]
    [InlineData("not json")]
    [InlineData(null)]
    public void What_is_no_answer_leaves_the_write_owed(string? raw) =>
        Assert.Same(RetimeResult.NoAnswer, YouTubeDomBridge.ParseRetimeResult(raw));

    [Fact]
    public void Generated_surface_scripts_escape_tokens_format_thresholds_invariantly_and_clamp_fade_delay()
    {
        const string nonce = "nonce-with-\"quote";
        const string documentToken = "document-token-with-\"quote";

        var passiveScript = YouTubeDomBridge.BuildPassiveSurfaceDragScript(nonce, 4.25, 7.5);
        var passiveAuthorize = YouTubeDomBridge.BuildPassiveSurfaceDocumentTokenScript(documentToken);
        var focusedLowFade = YouTubeDomBridge.BuildPlayerFirstSurfaceScript(
            nonce, "#2BAED0", fadeEnabled: true, fadeDelayMs: 100);
        var focusedHighFade = YouTubeDomBridge.BuildPlayerFirstConfigurationScript(
            "#2BAED0", fadeEnabled: false, fadeDelayMs: 25_000, topmost: true, maximized: true, pageSaved: false);
        var focusedAuthorize = YouTubeDomBridge.BuildPlayerFirstDocumentTokenScript(documentToken);

        Assert.Contains($"const nonce = {JsonSerializer.Serialize(nonce)};", passiveScript);
        Assert.Contains("const thresholdX = 4.25;", passiveScript);
        Assert.Contains("const thresholdY = 7.5;", passiveScript);
        Assert.Contains($"const documentToken = {JsonSerializer.Serialize(documentToken)};", passiveAuthorize);

        Assert.Contains($"const nonce = {JsonSerializer.Serialize(nonce)};", focusedLowFade);
        Assert.Contains("fadeDelayMs: 500", focusedLowFade);
        Assert.Contains("fadeDelayMs: 10000", focusedHighFade);
        Assert.Contains($"const documentToken = {JsonSerializer.Serialize(documentToken)};", focusedAuthorize);
    }
}

