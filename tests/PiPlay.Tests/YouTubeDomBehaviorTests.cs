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
                seek = YouTubeDomBridge.BuildSeekScript(95),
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

    [Fact]
    public void Returning_video_reaches_the_page_only_through_the_guarded_seek_scripts()
    {
        var bridge = File.ReadAllText(Path.Combine(XamlTestFiles.SrcDir, "Services", "YouTubeDomBridge.cs"));
        foreach (var name in new[] { "Seek", "SeekAndPause", "SeekAndPlay" })
        {
            Assert.Matches(
                $@"public static Task {name}Async\(CoreWebView2 webView, int seconds\) =>\s+" +
                $@"ExecuteVoidAsync\(webView, Build{name}Script\(seconds\), ""[a-z-]+""\);",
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

