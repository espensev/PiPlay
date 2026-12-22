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
            returnScripts = new
            {
                retime = YouTubeDomBridge.BuildRetimeScript(95, 1.5),
                retimeSpeedOnly = YouTubeDomBridge.BuildRetimeScript(null, 1.5),
                seekAndPause = YouTubeDomBridge.BuildSeekAndPauseScript(95),
                seekAndPlay = YouTubeDomBridge.BuildSeekAndPlayScript(95),
                settings = YouTubeDomBridge.BuildApplyPlaybackSettingsScript(0.4, true, 1.5),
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

    private const string ReadState = """{"documentUrl":"https://www.youtube.com/watch?v=BBBBBBBBBBB","videoId":"AAAAAAAAAAA","currentTime":200,"paused":false,"hasPlayed":true,"duration":635,"volume":0.4,"muted":true,"playbackRate":1.5}""";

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
    [InlineData("BBBBBBBBBBB", 9, "AAAAAAAAAAA")]    // the video before, still playing
    [InlineData("BBBBBBBBBBB", 10, "BBBBBBBBBBB")]   // too long for that: another version of the same video
    [InlineData("CCCCCCCCCCC", 60, "AAAAAAAAAAA")]   // the page has moved on, and PiPlay has not heard of it yet
    [InlineData(null, 60, "AAAAAAAAAAA")]
    public void A_player_that_never_takes_the_name_in_the_address_still_plays_its_video(string? shown, int seconds, string plays)
    {
        var state = YouTubeDomBridge.ParsePlayerState(ReadState)!
            .Settle(shown is null ? null : $"https://www.youtube.com/watch?v={shown}", TimeSpan.FromSeconds(seconds));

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
    public void Returning_video_reaches_the_page_only_through_the_guarded_seek_scripts()
    {
        var bridge = File.ReadAllText(Path.Combine(XamlTestFiles.SrcDir, "Services", "YouTubeDomBridge.cs"));
        foreach (var (name, takes, passes) in new[]
        {
            ("SeekAndPause", "int seconds", "seconds"),
            ("SeekAndPlay", "int seconds", "seconds"),
            ("Retime", @"int\? seconds, double\? playbackRate", "seconds, playbackRate"),
        })
        {
            Assert.Matches(
                $@"public static Task<bool> {name}Async\(CoreWebView2 webView, {takes}\) =>\s+" +
                $@"ExecuteBoolAsync\(webView, Build{name}Script\({passes}\), ""[a-z-]+""\);",
                bridge);
        }

        // One write of the time in the whole app, and the ad guard surrounds it.
        var writes = Directory.EnumerateFiles(XamlTestFiles.SrcDir, "*.cs", SearchOption.AllDirectories)
            .Where(path => !path.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}"))
            .SelectMany(path => File.ReadLines(path))
            .Where(line => Regex.IsMatch(line, @"\.currentTime\s*=(?!=)"))
            .Select(line => line.Trim())
            .ToArray();
        Assert.Contains("if (mayRetime)", Assert.Single(writes));
    }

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

