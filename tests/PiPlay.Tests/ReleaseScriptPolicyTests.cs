using System.Diagnostics;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace PiPlay.Tests;

/// <summary>
/// Behavioral harnesses and static invariants for the PowerShell release scripts.
/// </summary>
[Trait(TestCategories.Key, TestCategories.Markup)]
public class ReleaseScriptPolicyTests
{
    private static string RepoRoot
    {
        get
        {
            var dir = new DirectoryInfo(AppContext.BaseDirectory);
            while (dir is not null
                   && !File.Exists(Path.Combine(dir.FullName, "PiPlay.sln"))
                   && !File.Exists(Path.Combine(dir.FullName, "scripts", "Test-LocalCI.ps1")))
                dir = dir.Parent;
            if (dir is null)
                throw new InvalidOperationException("Could not locate repo root from " + AppContext.BaseDirectory);
            return dir.FullName;
        }
    }

    private static string Script(string relativePath) =>
        File.ReadAllText(Path.Combine(RepoRoot, relativePath.Replace('/', Path.DirectorySeparatorChar)));

    private static Regex DriveQualifiedPath() => new(@"[A-Za-z]:\\", RegexOptions.CultureInvariant);

    private static async Task<(int ExitCode, string Output, string Error)> RunPwshScriptAsync(
        string scriptPath, params string[] arguments)
    {
        Assert.True(File.Exists(scriptPath), $"PowerShell script was not found at {scriptPath}.");

        var startInfo = new ProcessStartInfo
        {
            FileName = "pwsh",
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
        };
        startInfo.ArgumentList.Add("-NoProfile");
        startInfo.ArgumentList.Add("-NonInteractive");
        startInfo.ArgumentList.Add("-File");
        startInfo.ArgumentList.Add(scriptPath);
        foreach (var argument in arguments)
            startInfo.ArgumentList.Add(argument);

        using var process = new Process { StartInfo = startInfo };
        Assert.True(process.Start(), $"PowerShell process did not start for {scriptPath}.");
        var outputTask = process.StandardOutput.ReadToEndAsync();
        var errorTask = process.StandardError.ReadToEndAsync();
        await process.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(30));
        return (process.ExitCode, await outputTask, await errorTask);
    }

    [Theory]
    [InlineData("scripts/Test-StableRelease.ps1", "PASS check-only, preview")]
    [InlineData("scripts/Test-PublishLock.ps1", "8 passed, 0 failed")]
    [InlineData("scripts/Test-DeploySwap.ps1", "35 passed, 0 failed")]
    public async Task Release_script_behavioral_harnesses_pass(
        string relativeScriptPath, string expectedSummary)
    {
        var scriptPath = Path.Combine(
            RepoRoot, relativeScriptPath.Replace('/', Path.DirectorySeparatorChar));
        var (exitCode, output, error) = await RunPwshScriptAsync(
            scriptPath, "-RepoRoot", RepoRoot);

        Assert.True(exitCode == 0,
            $"{relativeScriptPath} exited with code {exitCode}.{Environment.NewLine}{error}{Environment.NewLine}{output}");
        Assert.Contains(expectedSummary, output, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Publish_metadata_behavioral_harness_accepts_valid_and_rejects_tampered_hashes()
    {
        var tempRoot = Path.Combine(
            Path.GetTempPath(), "PiPlayPublishMetadataTest-" + Guid.NewGuid().ToString("N"));
        var labelDir = Path.Combine(tempRoot, "v0.14.0-b40");
        Directory.CreateDirectory(labelDir);
        try
        {
            var exePath = Path.Combine(labelDir, "PiPlay.exe");
            var exeBytes = Encoding.UTF8.GetBytes("synthetic-piplay-binary-payload");
            await File.WriteAllBytesAsync(exePath, exeBytes);
            var exeHash = Convert.ToHexString(SHA256.HashData(exeBytes));

            var buildInfo = new
            {
                project = "PiPlay",
                version = "0.14.0",
                buildNumber = 40,
                builtUtc = "2026-10-19T00:00:00Z",
                sha256 = exeHash,
                size = exeBytes.Length,
                artifactHashes = new[]
                {
                    new
                    {
                        path = "PiPlay.exe",
                        size = exeBytes.Length,
                        sha256 = exeHash,
                    },
                },
            };
            await File.WriteAllTextAsync(
                Path.Combine(labelDir, "build-info.json"),
                JsonSerializer.Serialize(buildInfo));

            var versionTable = new
            {
                project = "PiPlay",
                generatedAtUtc = "2026-10-19T00:00:00Z",
                builds = Array.Empty<object>(),
                buildCount = 1,
            };
            await File.WriteAllTextAsync(
                Path.Combine(tempRoot, "VERSION_TABLE.json"),
                JsonSerializer.Serialize(versionTable));

            var scriptPath = Path.Combine(RepoRoot, "scripts", "Test-PublishMetadata.ps1");
            var (validExitCode, validOutput, validError) = await RunPwshScriptAsync(
                scriptPath, "-PublishRoot", tempRoot);

            Assert.True(validExitCode == 0,
                $"Test-PublishMetadata.ps1 exited with {validExitCode}.{Environment.NewLine}{validError}{Environment.NewLine}{validOutput}");
            Assert.Contains("Publish metadata validation passed.", validOutput, StringComparison.Ordinal);

            await File.WriteAllBytesAsync(exePath, exeBytes.Concat(new byte[] { 0xFF }).ToArray());
            var (tamperedExitCode, tamperedOutput, tamperedError) = await RunPwshScriptAsync(
                scriptPath, "-PublishRoot", tempRoot);

            Assert.NotEqual(0, tamperedExitCode);
            Assert.Contains("Hash mismatch", tamperedError + tamperedOutput, StringComparison.Ordinal);
        }
        finally
        {
            try { Directory.Delete(tempRoot, recursive: true); } catch { /* best-effort fixture cleanup */ }
        }
    }

    [Fact]
    public void Publish_stable_defaults_to_exact_source_and_requires_escape_hatches()
    {
        var script = Script("scripts/Publish-Stable.ps1");

        Assert.Contains("[string]$DeployRoot", script);
        Assert.Contains("PIPLAY_STABLE_ROOT", script);
        // No literal machine path anywhere: guard the rule (no drive-qualified path literal), not one old path.
        Assert.DoesNotMatch(DriveQualifiedPath(), script);
        Assert.Contains("[switch]$AllowDirty", script);
        Assert.Contains("[switch]$AllowVersionBump", script);
        Assert.Contains("Release-verified stable deploys require a clean tree", script);
        Assert.Contains("only allowed with -AllowVersionBump", script);
        Assert.Contains("$buildParams[\"NoVersionBump\"] = $true", script);
        Assert.Contains("$buildParams[\"NoBuildNumberBump\"] = $true", script);
        Assert.Contains("Assert-StableTag", script);
        Assert.Contains("-AllowNonReleaseEvidence", script);
    }

    [Fact]
    public void Verify_stable_fail_closes_release_provenance()
    {
        var script = Script("scripts/Verify-StableDeploy.ps1");

        Assert.Contains("[string]$DeployRoot", script);
        Assert.Contains("PIPLAY_STABLE_ROOT", script);
        Assert.DoesNotMatch(DriveQualifiedPath(), script);
        Assert.Contains("function Write-ProvenanceIssue", script);
        Assert.Contains("ProductVersion", script);
        Assert.Contains("Manifest marks this deploy as NOT release evidence", script);
        Assert.Contains("Expected stable tag", script);
        Assert.Contains("Repo working tree is DIRTY", script);
        Assert.Contains("VERDICT: RELEASE VERIFIED", script);
    }

    [Fact]
    public void Ui_smoke_is_isolated_dpi_aware_and_rejects_blank_captures()
    {
        var script = Script("scripts/Test-UiSmoke.ps1");

        Assert.Contains("PIPLAY_DATA_ROOT", script);
        Assert.Contains("SetThreadDpiAwarenessContext", script);
        Assert.Contains("SetForegroundWindow", script);
        Assert.Contains("GetForegroundWindow", script);
        Assert.Contains("GetWindowThreadProcessId", script);
        Assert.Contains("Rendered capture is blank or uniform", script);
        Assert.Contains("SMOKE PASS", script);
    }

    [Theory]
    [InlineData("could not authorize the current document", "src/PiPlay/Services/PlayerFirstSurfaceBridge.cs")]
    [InlineData("could not authorize the current document", "src/PiPlay/Services/PlayerSurfaceDragBridge.cs")]
    [InlineData("piplay.log", "src/PiPlay/Services/AppPaths.cs")]
    [InlineData("Switch to Standard view", "src/PiPlay/Services/YouTubeDomBridge.cs")]
    [InlineData("Switch to Focused view", "src/PiPlay/PlayerWindow.xaml.cs")]
    [InlineData("PresentationToggle", "src/PiPlay/PlayerWindow.xaml")]
    [InlineData("Pop out video", "src/PiPlay/MainWindow.xaml.cs")]
    [InlineData("OK", "src/PiPlay/Prompt.cs")]
    public void Ui_smoke_looks_for_what_the_app_really_says(string words, string source)
    {
        Assert.Contains(words, Script("scripts/Test-UiSmoke.ps1"));
        Assert.Contains(words, Script(source));
    }

    [Fact]
    public void Ui_smoke_mutes_its_video_and_does_not_blame_PiPlay_for_an_outage()
    {
        var script = Script("scripts/Test-UiSmoke.ps1");

        Assert.Contains("WEBVIEW2_ADDITIONAL_BROWSER_ARGUMENTS = '--mute-audio'", script);
        Assert.Contains("if ($answers -or $proc.HasExited) { throw }", script);
        Assert.Contains("NOT TESTED", script);
    }

    [Fact]
    public async Task Ui_smoke_blames_only_a_refusal_that_this_run_logged()
    {
        var root = Path.Combine(Path.GetTempPath(), "PiPlaySmokeLogTest-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            // The smoke script's own two functions, on logs that fill and move the way PiPlay's do.
            var harness = Path.Combine(root, "harness.ps1");
            await File.WriteAllTextAsync(harness, """
                param([string]$Smoke)
                $ErrorActionPreference = 'Stop'
                $script = [Management.Automation.Language.Parser]::ParseFile($Smoke, [ref]$null, [ref]$null)
                foreach ($name in 'Get-RefusalLine', 'Assert-NoNewRefusal') {
                    $function = $script.Find({ $args[0] -is [Management.Automation.Language.FunctionDefinitionAst] -and $args[0].Name -eq $name }, $true)
                    . ([scriptblock]::Create($function.Extent.Text))
                }
                function Add-Line([string]$Text) { Add-Content -LiteralPath "$DataRoot\logs\piplay.log" "2026-12-22 18:00:00.000 $Text" }
                function Move-FullLog { Move-Item -LiteralPath "$DataRoot\logs\piplay.log" "$DataRoot\logs\piplay.log.1" -Force }
                function Test-Run([string]$Name, [scriptblock]$Earlier, [scriptblock]$Now) {
                    $DataRoot = Join-Path $PSScriptRoot "[$Name]"
                    [void][IO.Directory]::CreateDirectory("$DataRoot\logs")
                    . $Earlier
                    $known = @(Get-RefusalLine)
                    . $Now
                    $says = try { Assert-NoNewRefusal $known; 'passes' } catch { $_.Exception.Message }
                    "${Name}: $says"
                }
                $old = '[ERROR] OLD could not authorize the current document.'
                $older = '[ERROR] OLDER could not authorize the current document.'
                $new = '[ERROR] NEW could not authorize the current document.'

                Test-Run 'clean' { } { Add-Line 'starts' }
                Test-Run 'old' { Add-Line $old } { Add-Line 'starts' }
                Test-Run 'old, log moved' { Add-Line $old } { Move-FullLog; Add-Line 'starts' }
                Test-Run 'old in both, log moved' { Add-Line $older; Move-FullLog; Add-Line $old } { Move-FullLog; Add-Line 'starts' }
                Test-Run 'new' { } { Add-Line $new }
                Test-Run 'new after old' { Add-Line $old } { Add-Line $new }
                Test-Run 'new, then log moved' { Add-Line $old } { Add-Line $new; Move-FullLog; Add-Line 'goes on' }
                Test-Run 'log moved, then new' { Add-Line $old } { Move-FullLog; Add-Line $new }
                Test-Run 'no log' { } { }
                """);
            var (exitCode, output, error) = await RunPwshScriptAsync(
                harness, "-Smoke", Path.Combine(RepoRoot, "scripts", "Test-UiSmoke.ps1"));

            Assert.True(exitCode == 0, error + output);
            const string blames = "YouTube's page refused PiPlay's script: 2026-12-22 18:00:00.000 [ERROR] NEW could not authorize the current document.";
            Assert.Equal(
                [
                    "clean: passes",
                    "old: passes",
                    "old, log moved: passes",
                    "old in both, log moved: passes",
                    $"new: {blames}",
                    $"new after old: {blames}",
                    $"new, then log moved: {blames}",
                    $"log moved, then new: {blames}",
                    "no log: PiPlay wrote no log, so a page that refused its script would go unnoticed.",
                ],
                output.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries));
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void Ui_smoke_notes_earlier_refusals_before_PiPlay_starts_and_looks_again_in_the_Focused_view()
    {
        var script = Script("scripts/Test-UiSmoke.ps1");
        string[] inOrder =
        [
            "$earlierRefusals = @(Get-RefusalLine)",
            "$proc = Start-PiPlay",
            "$back = Find-Element $inPage -name 'Switch to Standard view' -timeoutSec 30",
            "Assert-NoNewRefusal $earlierRefusals",
            "if (-not $back) { throw",
        ];

        var places = inOrder.Select(line => script.IndexOf(line, StringComparison.Ordinal)).ToArray();

        Assert.DoesNotContain(-1, places);
        Assert.Equal(places.Order(), places);
    }

    [Fact]
    public void Ui_smoke_takes_either_first_view_and_leaves_no_second_launch_behind()
    {
        var script = Script("scripts/Test-UiSmoke.ps1");

        // The main window tells whether a Popout is open. The Popout's own bar can be hidden.
        Assert.Contains("while (($button = Get-PopOutButton).Current.Name -eq 'Pop out video')", script);
        Assert.Contains("while ((Get-PopOutButton).Current.Name -ne 'Pop out video')", script);
        Assert.Contains("\"stripAutoHide\": false", script);
        Assert.Contains("if ($view.Current.ToggleState -eq [System.Windows.Automation.ToggleState]::Off) { $view.Toggle() }", script);
        Assert.Contains("if (-not $handOver.HasExited) { $handOver.Kill($true)", script);
    }

    [Fact]
    public void Verify_stable_fails_closed_on_missing_source_commit()
    {
        var script = Script("scripts/Verify-StableDeploy.ps1");

        // A manifest with no sourceCommit cannot be tied to a commit, so default verification must
        // fail closed; -AllowNonReleaseEvidence still downgrades it via Write-ProvenanceIssue.
        Assert.Contains("$commit = [string](Get-ObjectPropertyValue -Object $buildInfo -Name \"sourceCommit\")", script);
        Assert.Contains("Write-ProvenanceIssue \"Manifest has no sourceCommit", script);
        Assert.DoesNotContain("$commit = [string]$buildInfo.sourceCommit", script);
        Assert.DoesNotContain("Write-Warn2 \"Manifest has no sourceCommit", script);
    }

    [Fact]
    public void Build_script_defaults_to_a_plain_build_and_reports_it_up_front()
    {
        var script = Script("scripts/Build-PiPlay.ps1");

        // A no-argument run must perform the tool's real default action: a plain build that bumps no
        // stamp and stops no process. Publish and Release stay reachable only with an explicit -Stage.
        Assert.Contains("[string]$Stage = \"Build\",", script);
        Assert.Contains("$willStopProcesses = $StopProcessName -and ($Stage -eq \"Publish\" -or $Stage -eq \"Release\")", script);
        // The Build stage leaves VERSION alone unless -Version is passed explicitly.
        Assert.Contains("$versionBumpEnabled = (-not $NoVersionBump) -and (($Stage -ne \"Build\") -or (-not [string]::IsNullOrWhiteSpace($Version)))", script);

        // The startup header names the stage, configuration, stamp bumps, process stops, and outputs.
        Assert.Contains("\"--- PiPlay pipeline: $Stage / $Configuration ---\"", script);
        Assert.Contains("Version stamp  : ", script);
        Assert.Contains("Build number   : ", script);
        Assert.Contains("Stop processes : ", script);
        Assert.Contains("Build output   : ", script);
        Assert.Contains("Publish root   : ", script);
    }

    [Fact]
    public void Build_script_help_lists_channel_and_offers_no_selfcontained_switch()
    {
        var script = Script("scripts/Build-PiPlay.ps1");

        // ADR-0002 keeps the deploy framework-dependent, so the switch that contradicts it is gone,
        // and -Channel (the one switch that changes runtime identity) must appear in -Help.
        Assert.DoesNotContain("[switch]$SelfContained", script);
        Assert.Contains("-Channel <value>", script);
        Assert.DoesNotContain("-SelfContained", script);
    }

    [Fact]
    public void Skip_deploy_is_decided_before_the_deploy_root_is_required_or_locked()
    {
        var publish = Script("scripts/Publish-Stable.ps1");

        Assert.Contains(".PARAMETER SkipDeploy", publish);

        // A -Skip* switch must not require or lock the resource it skips: the decision comes before
        // the deploy-root requirement, before any lock, and the deploy lock is taken only when
        // deploying (after the skip exit).
        var decision = publish.IndexOf("$deployPlanned = -not $SkipDeploy", StringComparison.Ordinal);
        var require = publish.IndexOf("before publishing Stable.", StringComparison.Ordinal);
        var repoLock = publish.IndexOf("New-PublishLock -Key \"repo|$repoRoot\"", StringComparison.Ordinal);
        var skipExit = publish.IndexOf("Deploy skipped (-SkipDeploy)", StringComparison.Ordinal);
        var deployLock = publish.IndexOf("New-PublishLock -Key \"deploy|$DeployRoot\"", StringComparison.Ordinal);

        Assert.True(decision >= 0, "Publish should decide -SkipDeploy up front.");
        Assert.True(decision < require, "-SkipDeploy must be decided before the deploy root is required.");
        Assert.True(decision < repoLock, "-SkipDeploy must be decided before any publish lock is taken.");
        Assert.True(skipExit >= 0 && skipExit < deployLock, "The deploy lock must be taken only when actually deploying.");
    }

    [Fact]
    public void Build_pipeline_signs_before_manifest_and_records_source_state()
    {
        var script = Script("scripts/Build-PiPlay.ps1");

        Assert.Contains("[string]$SignScript", script);
        Assert.Contains("sourceDirtyEntries", script);
        Assert.Contains("releaseEvidence", script);
        Assert.Contains("signing = if ($SigningEnabled)", script);

        var signStep = script.IndexOf("[4a] Signing publish output before metadata", StringComparison.Ordinal);
        var manifestStep = script.IndexOf("$buildInfoPath = Write-BuildInfo", StringComparison.Ordinal);
        Assert.True(signStep >= 0, "Build script should run the signing step after publish.");
        Assert.True(manifestStep >= 0, "Build script should write build-info.json.");
        Assert.True(signStep < manifestStep, "Signing must happen before manifest hashes are written.");
    }

    [Fact]
    public void Publish_extras_package_the_consolidated_privacy_guidance()
    {
        var script = Script("scripts/Build-PiPlay.ps1");

        // PR #42 folded the standalone privacy map into the consolidated product spec. The release
        // archive must still ship that guidance plus the ADR-0007 data-root reference it depends on,
        // so a recipient is not left with the spec link pointing at nothing.
        var extras = Regex.Match(script, @"\$PublishExtras\s*=\s*@\((?<body>[^)]*)\)", RegexOptions.Singleline);
        Assert.True(extras.Success, "Build script should define a $PublishExtras array.");
        // Only live entries count: a commented-out line must not satisfy the check.
        var entries = Regex.Matches(extras.Groups["body"].Value, @"^\s*""(?<path>[^""]+)""", RegexOptions.Multiline)
            .Select(m => m.Groups["path"].Value)
            .ToArray();

        string[] required =
        {
            "README.md",
            @"docs\CHANGELOG.md",
            @"docs\YouTube_Compliance.md",
            @"docs\PiPlay_Product_Engineering_Spec.md",
            @"docs\DECISIONS.md",
            // Linked from the spec; without them those links dangle inside the archive.
            @"docs\Theme_Preset_Differences.md",
            @"docs\AGENTS.md",
            @"scripts\Install-PiPlay.ps1",
            @"scripts\PublishLock.ps1",
            @"scripts\StableArchive.ps1",
        };

        foreach (var entry in required)
        {
            Assert.Contains(entry, entries);

            // Copy-PublishExtras refuses a missing source, so a stale path fails the publish; catch
            // it here first.
            Assert.True(
                File.Exists(Path.Combine(RepoRoot, entry)),
                $"Packaged documentation '{entry}' must exist in the repository.");
        }

        Assert.Contains("refusing to package without it", script);
    }

    [Fact]
    public void Diagnostic_publishes_are_recorded_as_non_release_evidence()
    {
        var build = Script("scripts/Build-PiPlay.ps1");
        var publish = Script("scripts/Publish-Stable.ps1");

        // Build can be forced non-release independently of source-tree dirtiness, so a clean no-op
        // diagnostic run cannot mint release evidence.
        Assert.Contains("[string]$NonReleaseReason", build);
        Assert.Contains("$explicitNonRelease = -not [string]::IsNullOrWhiteSpace($NonReleaseReason)", build);
        Assert.Contains("$releaseEvidence = (-not $sourceDirty) -and (-not $explicitNonRelease)", build);

        // Publish hands the reason to the build whenever an escape hatch is used, and refuses to
        // surface a diagnostic deploy as release evidence even if that plumbing regresses.
        Assert.Contains("$buildParams[\"NonReleaseReason\"]", publish);
        Assert.Contains("refusing to present a diagnostic deploy as release evidence", publish);
    }

    [Fact]
    public void Publish_creates_stable_tag_only_after_pretag_verification()
    {
        var publish = Script("scripts/Publish-Stable.ps1");
        var verify = Script("scripts/Verify-StableDeploy.ps1");

        // The verifier has a narrow pre-tag mode that downgrades ONLY the missing expected tag.
        Assert.Contains("[switch]$AllowMissingStableTag", verify);
        Assert.Contains("not yet created (pre-tag verification)", verify);

        // Order: pre-tag verification -> create tag -> final (tag-required) verification.
        var preTagVerify = publish.IndexOf("-AllowMissingStableTag", StringComparison.Ordinal);
        var createTag = publish.IndexOf("Assert-StableTag -TagName", StringComparison.Ordinal);
        var finalVerify = publish.LastIndexOf("& $verifyScript -DeployRoot $DeployRoot", StringComparison.Ordinal);

        Assert.True(preTagVerify >= 0, "Publish should run a pre-tag verification with -AllowMissingStableTag.");
        Assert.True(createTag >= 0, "Publish should create the stable tag via Assert-StableTag.");
        Assert.True(preTagVerify < createTag, "Pre-tag verification must run before the stable tag is created.");
        Assert.True(createTag < finalVerify, "A full verification must run after the tag is created.");
    }

    [Fact]
    public void Publish_preflights_the_stable_tag_before_anything_destructive()
    {
        var publish = Script("scripts/Publish-Stable.ps1");

        // A colliding tag used to surface only at the very end - after the test lane, the build, and
        // a destructive deploy had already replaced the manual-test copy. The check must come first.
        Assert.Contains("already exists at $existingTagCommit, but HEAD is $headCommit", publish);

        var preflight = publish.IndexOf("$expectedTag = \"stable-v$repoVersion-b$repoBuildNumber\"", StringComparison.Ordinal);
        var testGate = publish.IndexOf("& dotnet test", StringComparison.Ordinal);
        var build = publish.IndexOf("& $buildScript @buildParams", StringComparison.Ordinal);
        var deploy = publish.IndexOf("Invoke-StagedDeploy", StringComparison.Ordinal);

        Assert.True(preflight >= 0, "Publish should preflight the stable tag.");
        Assert.True(preflight < testGate, "Tag preflight must run before the test lane.");
        Assert.True(preflight < build, "Tag preflight must run before the build.");
        Assert.True(preflight < deploy, "Tag preflight must run before the deploy.");
    }

    [Fact]
    public void Publish_refuses_an_exact_source_release_that_is_not_on_the_published_main_line()
    {
        var publish = Script("scripts/Publish-Stable.ps1");

        // v0.14.0-b40 was published from a commit that was not on origin's main line, so main and
        // Stable diverged (re-merged in PR #52). The exact-source path must prove ancestry up front.
        Assert.Contains("merge-base --is-ancestor $headCommit $remoteLineCommit", publish);
        Assert.Contains("is not on '$remoteLine'", publish);
        Assert.Contains("behind '$remoteLine'", publish);
        // Fetch fails closed and can never hang on a credential prompt inside the quiet wrapper.
        Assert.Contains("$env:GIT_TERMINAL_PROMPT = \"0\"", publish);
        Assert.Contains("Could not fetch 'origin'", publish);
        // Republishing or rolling back an already-tagged release stays legal after main moves on.
        Assert.Contains("already points at HEAD (republish/rollback of a verified release)", publish);

        var tagPreflight = publish.IndexOf("$expectedTag = \"stable-v$repoVersion-b$repoBuildNumber\"", StringComparison.Ordinal);
        var ancestry = publish.IndexOf("merge-base --is-ancestor", StringComparison.Ordinal);
        var testGate = publish.IndexOf("& dotnet test", StringComparison.Ordinal);
        var build = publish.IndexOf("& $buildScript @buildParams", StringComparison.Ordinal);
        var deploy = publish.IndexOf("Invoke-StagedDeploy", StringComparison.Ordinal);

        Assert.True(ancestry >= 0, "Publish should prove HEAD is on the published main line.");
        Assert.True(tagPreflight < ancestry, "The tag preflight supplies $existingTagCommit to the main-line preflight.");
        Assert.True(ancestry < testGate, "Main-line preflight must run before the test lane.");
        Assert.True(ancestry < build, "Main-line preflight must run before the build.");
        Assert.True(ancestry < deploy, "Main-line preflight must run before the deploy.");
    }

    [Fact]
    public void Publish_wires_lock_and_staged_deploy_helpers_into_the_release_flow()
    {
        var publish = Script("scripts/Publish-Stable.ps1");

        Assert.Contains(". (Join-Path $PSScriptRoot \"PublishLock.ps1\")", publish);
        Assert.Contains(". (Join-Path $PSScriptRoot \"DeploySwap.ps1\")", publish);
        Assert.Contains("New-PublishLock -Key \"repo|$repoRoot\"", publish);
        Assert.Contains("New-PublishLock -Key \"deploy|$DeployRoot\"", publish);
        Assert.Contains("Close-PublishLocks", publish);
        Assert.Contains("Repair-InterruptedDeploy", publish);
        Assert.Contains("Invoke-StagedDeploy", publish);
        Assert.DoesNotContain("Copy-Item -Path (Join-Path $latestDir \"*\") -Destination $DeployRoot", publish);
    }

    [Fact]
    public void Native_command_helper_owns_benign_stderr_policy()
    {
        var helper = Script("scripts/NativeCommand.ps1");

        Assert.Contains("function Invoke-NativeCommandQuiet", helper);
        Assert.Contains("$previousErrorActionPreference = $ErrorActionPreference", helper);
        Assert.Contains("$ErrorActionPreference = \"Continue\"", helper);
        Assert.Contains("$ErrorActionPreference = $previousErrorActionPreference", helper);
    }

    [Fact]
    public void Local_ci_wrapper_fails_closed_and_restores_process_state()
    {
        var script = Script("scripts/Test-LocalCI.ps1");

        Assert.Contains("$global:LASTEXITCODE = 0", script);
        Assert.Contains("$exitCode = $LASTEXITCODE", script);
        Assert.Contains("throw \"Local CI step '", script);
        Assert.Contains("Restore-ProcessEnvironment -Previous $testEnvironment", script);
        Assert.Contains("Restore-ProcessEnvironment -Previous $commonEnvironment", script);
        Assert.Contains("Remove-Item -LiteralPath $testDataRoot -Recurse -Force", script);
        Assert.Contains("Pop-Location", script);
        Assert.Contains("Restore-ProcessEnvironment -Previous $previous", script);

        var testBranch = script.IndexOf("elseif ($step.name -eq \"test\")", StringComparison.Ordinal);
        var protectedTry = script.IndexOf("try {", testBranch, StringComparison.Ordinal);
        var createRoot = script.IndexOf("New-Item -ItemType Directory -Path $testDataRoot", testBranch, StringComparison.Ordinal);
        var setTestEnvironment = script.IndexOf("$testEnvironment = Set-ProcessEnvironment", testBranch, StringComparison.Ordinal);
        var cleanupFinally = script.IndexOf("finally {", testBranch, StringComparison.Ordinal);
        Assert.True(testBranch >= 0 && protectedTry > testBranch, "The test-step branch must open a try.");
        Assert.True(createRoot > protectedTry, "Test-root creation must be protected by the cleanup finally.");
        Assert.True(setTestEnvironment > protectedTry, "Test environment setup must be protected by the cleanup finally.");
        Assert.True(cleanupFinally > setTestEnvironment, "Cleanup must run from the test-step finally.");

        // Cleanup is best-effort: a transient lock on the temp root must degrade to a warning, never
        // throw out of the finally - which would either mask a real test failure or flip a fully green
        // run to FAILED. The -ErrorAction Stop remove is wrapped so its failure only warns.
        var cleanupRemove = script.IndexOf("Remove-Item -LiteralPath $testDataRoot", cleanupFinally, StringComparison.Ordinal);
        var cleanupCatch = script.IndexOf("} catch {", cleanupRemove, StringComparison.Ordinal);
        var cleanupWarn = script.IndexOf("Could not remove local CI test data", cleanupRemove, StringComparison.Ordinal);
        Assert.True(cleanupRemove > cleanupFinally, "The cleanup remove must live in the test-step finally.");
        Assert.True(cleanupCatch > cleanupRemove, "The cleanup remove must be wrapped in a try/catch.");
        Assert.True(cleanupWarn > cleanupCatch, "A cleanup failure must degrade to a warning, not throw.");
    }

    [Fact]
    public void Ci_keeps_pull_requests_hosted_and_trusted_events_variable_routed()
    {
        var workflow = Script(".github/workflows/ci.yml");
        var normalized = workflow.Replace("\r\n", "\n");

        Assert.Contains("name: Build and test (Windows)", workflow);
        Assert.Contains("case(github.event_name == 'pull_request', 'windows-latest'", workflow);
        Assert.Contains("vars.PIPLAY_WINDOWS_RUNNER || 'windows-latest'", workflow);
        Assert.Contains("push:\n    branches:\n      - main\n  workflow_dispatch:", normalized);
        Assert.DoesNotContain("\n    tags:", normalized);
        Assert.Contains("run: .\\scripts\\Test-LocalCI.ps1", workflow);
        Assert.Contains("persist-credentials: false", workflow);
        Assert.DoesNotContain("run: dotnet restore", workflow);
        Assert.DoesNotContain("run: dotnet test", workflow);

        var usesLines = normalized.Split('\n', StringSplitOptions.RemoveEmptyEntries)
            .Select(line => line.Trim())
            .Where(line => line.StartsWith("uses: ", StringComparison.Ordinal))
            .ToArray();
        Assert.Equal(3, usesLines.Length);
        Assert.All(usesLines, line => Assert.Matches(
            new Regex(@"^uses: [^@\s]+@[0-9a-f]{40}(?:\s+#\s+.+)?$", RegexOptions.CultureInvariant),
            line));
    }

    [Theory]
    [InlineData("bad-hash", false, false)]
    [InlineData("wrong-commit", false, false)]
    [InlineData("silent", true, false)]
    [InlineData("not-last", true, false)]
    [InlineData("failed", true, false)]
    [InlineData("no-tests", true, false)]
    [InlineData("hidden-failure", true, false)]
    [InlineData("skipped-test", true, false)]
    [InlineData("skipped-project", true, false)]
    [InlineData("passed", true, true)]
    public async Task Commit_ci_verifies_source_before_running_and_requires_gate_success(
        string scenario, bool shouldRun, bool shouldPass)
    {
        static string Summary(string outcome, int failed, int passed, int skipped) =>
            $"Write-Host '{outcome}!  - Failed: {failed,5}, Passed: {passed,5}, Skipped: {skipped,5}, Total: {failed + passed + skipped,5}, Duration: 1 s - Fixture.dll (net10.0)'";

        var root = Directory.CreateTempSubdirectory("PiPlayCommitCI-");
        try
        {
            var commit = new string('a', 40);
            var main = new string('c', 40);
            var package = Path.Combine(root.FullName, "source.zip");
            using (var zip = System.IO.Compression.ZipFile.Open(package, System.IO.Compression.ZipArchiveMode.Create))
            {
                zip.Comment = scenario == "wrong-commit" ? new string('b', 40) : commit;
                using var writer = new StreamWriter(zip.CreateEntry("scripts/Test-LocalCI.ps1").Open());
                writer.WriteLine("Write-Host 'gate ran'");
                writer.WriteLine(scenario switch
                {
                    "no-tests" => "",
                    "hidden-failure" => Summary("Failed", 1, 2, 0),
                    "skipped-test" => Summary("Passed", 0, 2, 1),
                    "skipped-project" => Summary("Passed", 0, 3, 0) + "\n" + Summary("Skipped", 0, 0, 2),
                    _ => Summary("Passed", 0, 3, 0),
                });
                if (scenario != "silent") writer.WriteLine("Write-Host 'LOCAL CI: PASS'");
                if (scenario == "not-last") writer.WriteLine("Write-Host 'more output'");
                if (scenario == "failed") writer.WriteLine("exit 7");
            }
            var digest = Convert.ToHexString(SHA256.HashData(await File.ReadAllBytesAsync(package)));
            var (code, output, error) = await RunPwshScriptAsync(
                Path.Combine(RepoRoot, "scripts", "Invoke-CommitCI.ps1"),
                "-Run", "-Commit", commit, "-Base", main, "-Archive", package,
                "-Sha256", scenario == "bad-hash" ? new string('0', 64) : digest,
                "-ResultsRoot", root.FullName);

            Assert.True((code == 0) == shouldPass, $"{output}\n{error}");
            Assert.Equal(shouldRun, output.Contains("gate ran", StringComparison.Ordinal));
            var run = Assert.Single(root.GetDirectories());
            Assert.False(Directory.Exists(Path.Combine(run.FullName, "source")));
            using var result = JsonDocument.Parse(await File.ReadAllTextAsync(Path.Combine(run.FullName, "result.json")));
            Assert.Equal(commit, result.RootElement.GetProperty("commit").GetString());
            Assert.Equal(main, result.RootElement.GetProperty("base").GetString());
            Assert.Equal(shouldPass, result.RootElement.GetProperty("passed").GetBoolean());
            if (scenario == "failed") Assert.Equal(7, result.RootElement.GetProperty("exitCode").GetInt32());
            if (shouldPass) Assert.Equal(3, result.RootElement.GetProperty("tests").GetProperty("passed").GetInt32());
        }
        finally
        {
            root.Delete(recursive: true);
        }
    }

    [Fact]
    public async Task Commit_ci_exports_only_a_commit_that_contains_the_given_main()
    {
        var root = Directory.CreateTempSubdirectory("PiPlayCommitCI-");
        try
        {
            var repo = root.CreateSubdirectory("repo").FullName;
            var script = Path.Combine(root.CreateSubdirectory("repo/scripts").FullName, "Invoke-CommitCI.ps1");
            File.Copy(Path.Combine(RepoRoot, "scripts", "Invoke-CommitCI.ps1"), script);
            RunGit(repo, "init", "--quiet", "--template=");
            var tree = RunGit(repo, "write-tree");
            var oldMain = RunGit(repo, "commit-tree", tree, "-m", "old main");
            var main = RunGit(repo, "commit-tree", tree, "-p", oldMain, "-m", "current main");
            var current = RunGit(repo, "commit-tree", tree, "-p", main, "-m", "contains main");
            var stale = RunGit(repo, "commit-tree", tree, "-p", oldMain, "-m", "lacks main");

            async Task<(int Code, string Error, string[] Archives)> ExportAsync(string commit, params string[] with)
            {
                var results = Path.Combine(root.FullName, Guid.NewGuid().ToString("N"));
                var (code, _, error) = await RunPwshScriptAsync(
                    script, ["-Export", "-Commit", commit, "-ResultsRoot", results, .. with]);
                return (code, error, Directory.Exists(results)
                    ? Directory.GetFiles(results, "*.zip", SearchOption.AllDirectories) : []);
            }

            var good = await ExportAsync(current, "-Base", main);
            Assert.True(good.Code == 0, good.Error);
            using (var zip = System.IO.Compression.ZipFile.OpenRead(Assert.Single(good.Archives)))
                Assert.Equal(current, zip.Comment);

            foreach (var refused in new[] { await ExportAsync(stale, "-Base", main), await ExportAsync(current) })
            {
                Assert.NotEqual(0, refused.Code);
                Assert.Contains("main", refused.Error, StringComparison.Ordinal);
                Assert.Empty(refused.Archives);
            }
        }
        finally
        {
            // Git writes its objects read-only, and Windows does not delete those.
            foreach (var file in root.EnumerateFiles("*", SearchOption.AllDirectories)) file.Attributes = FileAttributes.Normal;
            root.Delete(recursive: true);
        }
    }

    private static string RunGit(string repo, params string[] arguments)
    {
        var startInfo = new ProcessStartInfo("git") { RedirectStandardOutput = true, UseShellExecute = false, CreateNoWindow = true };
        string[] identity = ["-C", repo, "-c", "user.name=Fixture", "-c", "user.email=fixture@example.invalid"];
        foreach (var argument in identity.Concat(arguments))
            startInfo.ArgumentList.Add(argument);
        using var process = Process.Start(startInfo)!;
        var output = process.StandardOutput.ReadToEnd().Trim();
        process.WaitForExit();
        Assert.True(process.ExitCode == 0, $"git {string.Join(' ', arguments)} exited with code {process.ExitCode}.");
        return output;
    }

    [Theory]
    [InlineData("scripts/Build-PiPlay.ps1")]
    [InlineData("scripts/Publish-Stable.ps1")]
    [InlineData("scripts/Verify-StableDeploy.ps1")]
    public void Git_helpers_use_shared_native_command_wrapper(string relativePath)
    {
        var script = Script(relativePath);

        Assert.Contains(". (Join-Path $PSScriptRoot \"NativeCommand.ps1\")", script);
        Assert.Contains("Invoke-NativeCommandQuiet", script);
        Assert.DoesNotContain("$previousErrorActionPreference = $ErrorActionPreference", script);
    }

    [Fact]
    public void Build_pipeline_keeps_non_mutating_runs_side_effect_free_and_syncs_archive_before_latest()
    {
        var script = Script("scripts/Build-PiPlay.ps1");
        var csproj = Script("src/PiPlay/PiPlay.csproj");
        var changelog = Script("docs/CHANGELOG.md");
        // The committed stamps are the release identity; the script/csproj defaults and the
        // changelog heading must follow them, so a release bump cannot leave them behind.
        var version = Script("VERSION").Trim();
        var buildNumber = Script("BUILD_NUMBER").Trim();

        Assert.Contains($"$DefaultProjectVersion = \"{version}\"", script);
        Assert.Contains($"$DefaultBuildNumber = {buildNumber}", script);
        Assert.Contains($"<Version>{version}</Version>", csproj);
        Assert.Contains($"<AssemblyVersion>{version}.{buildNumber}</AssemblyVersion>", csproj);
        Assert.Contains($"<FileVersion>{version}.{buildNumber}</FileVersion>", csproj);
        Assert.Contains($"<InformationalVersion>{version}</InformationalVersion>", csproj);
        Assert.Contains($"## {version} —", changelog);

        Assert.Contains("[switch]$AllowCreate", script);
        Assert.Contains("-AllowCreate:$allowVersionStampCreate", script);
        Assert.Contains("-AllowCreate:$allowBuildNumberStampCreate", script);
        Assert.Contains("-SourceCommit $sourceCommit", script);

        var writeTable = script.IndexOf("$versionTablePath = Write-VersionTable", StringComparison.Ordinal);
        var syncArchive = script.IndexOf("Sync-ReleaseMetadataIntoArchive -ArchivePath $archivePath", StringComparison.Ordinal);
        var setLatest = script.IndexOf("$latestRoot = Set-LatestSnapshot", StringComparison.Ordinal);
        Assert.True(writeTable >= 0 && syncArchive > writeTable, "Release archive metadata sync must happen after VERSION_TABLE.json is written.");
        Assert.True(setLatest > syncArchive, "Release archive metadata sync must finish before latest snapshot copy can fail on a locked file.");
    }

    [Fact]
    public void Release_and_smoke_scripts_normalize_deploy_root_and_clean_up_process_trees()
    {
        var publish = Script("scripts/Publish-Stable.ps1");
        var verify = Script("scripts/Verify-StableDeploy.ps1");
        var smoke = Script("scripts/Test-UiSmoke.ps1");

        var normalizeIndex = publish.IndexOf("$DeployRoot = [System.IO.Path]::GetFullPath($DeployRoot).TrimEnd('\\', '/')", StringComparison.Ordinal);
        var lockIndex = publish.IndexOf("New-PublishLock -Key \"deploy|$DeployRoot\"", StringComparison.Ordinal);
        Assert.True(normalizeIndex >= 0 && normalizeIndex < lockIndex, "DeployRoot must be normalized before taking the deploy mutex.");

        Assert.Contains("--untracked-files=all", verify);
        Assert.Contains("(Test-Path -LiteralPath $versionPath) -and (Test-Path -LiteralPath $buildNumberPath)", verify);
        Assert.Contains("$proc.Kill($true)", smoke);
    }

    [Fact]
    public async Task Guest_ci_wrapper_resolves_runner_forwards_arguments_and_propagates_exit_codes()
    {
        var wrapperText = Script("scripts/Invoke-GuestCI.ps1");
        var claudeText = Script("CLAUDE.md");

        Assert.DoesNotMatch(DriveQualifiedPath(), wrapperText);
        Assert.DoesNotMatch(DriveQualifiedPath(), claudeText);
        foreach (var forbiddenToken in new[] { "SND-PDT", "SQ-CI-WIN", "SevNet" })
        {
            Assert.DoesNotContain(forbiddenToken, wrapperText, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain(forbiddenToken, claudeText, StringComparison.OrdinalIgnoreCase);
        }

        var root = Directory.CreateTempSubdirectory("PiPlayGuestCI-");
        try
        {
            var toolsRoot = root.CreateSubdirectory("tools").FullName;
            var codeRoot = root.CreateSubdirectory("code").FullName;
            var commit = new string('a', 40);
            var releaseRoot = Path.Combine(toolsRoot, "SevLocal", "Apps", "DevHome", "runtime", commit);
            var runtimeRunner = Path.Combine(releaseRoot, "shell", "tests", "Invoke-GuestContracts.ps1");
            Directory.CreateDirectory(Path.GetDirectoryName(runtimeRunner)!);

            const string stubTemplate = """
                param(
                    [string]$Repo,
                    [string]$Revision,
                    [int]$TimeoutMinutes,
                    [int]$SlotTimeoutMinutes,
                    [switch]$WaitSlot,
                    [switch]$Wait,
                    [switch]$Check,
                    [switch]$Status,
                    [string]$Job,
                    [switch]$Log
                )
                $exitCode = if ($env:STUB_EXIT_CODE) { [int]$env:STUB_EXIT_CODE } else { 0 }
                [ordered]@{
                    tag = '__TAG__'
                    repo = $Repo
                    revision = $Revision
                    timeoutMinutes = $TimeoutMinutes
                    slotTimeoutMinutes = $SlotTimeoutMinutes
                    waitSlot = [bool]$WaitSlot
                    wait = [bool]$Wait
                    check = [bool]$Check
                    status = [bool]$Status
                    job = $Job
                    log = [bool]$Log
                } | ConvertTo-Json -Compress
                exit $exitCode
                """;
            await File.WriteAllTextAsync(runtimeRunner, stubTemplate.Replace("__TAG__", "runtime", StringComparison.Ordinal));

            var pointerPath = Path.Combine(toolsRoot, "SevLocal", "Data", "DevHome", "active-runtime.json");
            Directory.CreateDirectory(Path.GetDirectoryName(pointerPath)!);
            var validPointerJson = JsonSerializer.Serialize(new
            {
                artifact = "devhome-shell-active-runtime",
                schemaVersion = 1,
                commit,
                releaseRoot,
            });
            await File.WriteAllTextAsync(pointerPath, validPointerJson);

            var checkoutRunner = Path.Combine(codeRoot, "DevHome", "shell", "tests", "Invoke-GuestContracts.ps1");
            Directory.CreateDirectory(Path.GetDirectoryName(checkoutRunner)!);
            await File.WriteAllTextAsync(checkoutRunner, stubTemplate.Replace("__TAG__", "checkout", StringComparison.Ordinal));

            var wrapperPath = Path.Combine(RepoRoot, "scripts", "Invoke-GuestCI.ps1");

            async Task<(int ExitCode, string Output, string Error)> RunWithEnvAsync(
                Dictionary<string, string?> envOverrides, params string[] arguments)
            {
                var startInfo = new ProcessStartInfo
                {
                    FileName = "pwsh",
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                    UseShellExecute = false,
                    CreateNoWindow = true,
                };
                startInfo.ArgumentList.Add("-NoProfile");
                startInfo.ArgumentList.Add("-NonInteractive");
                startInfo.ArgumentList.Add("-File");
                startInfo.ArgumentList.Add(wrapperPath);
                foreach (var argument in arguments)
                    startInfo.ArgumentList.Add(argument);

                foreach (var key in new[] { "DEVHOME_GUEST_RUNNER", "MACHINE_TOOLS_ROOT", "MACHINE_CODE_ROOT", "STUB_EXIT_CODE" })
                    startInfo.Environment.Remove(key);
                foreach (var kv in envOverrides)
                {
                    if (kv.Value is null)
                        startInfo.Environment.Remove(kv.Key);
                    else
                        startInfo.Environment[kv.Key] = kv.Value;
                }

                using var process = new Process { StartInfo = startInfo };
                Assert.True(process.Start());
                var stdoutTask = process.StandardOutput.ReadToEndAsync();
                var stderrTask = process.StandardError.ReadToEndAsync();
                await process.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(30));
                return (process.ExitCode, await stdoutTask, await stderrTask);
            }

            // Active runtime takes precedence over MACHINE_CODE_ROOT and forwards Run arguments.
            var runResult = await RunWithEnvAsync(
                new Dictionary<string, string?>
                {
                    ["MACHINE_TOOLS_ROOT"] = toolsRoot + Path.DirectorySeparatorChar,
                    ["MACHINE_CODE_ROOT"] = codeRoot + Path.DirectorySeparatorChar,
                },
                "-Revision", "deadbeef", "-WaitSlot", "-Wait");
            Assert.True(runResult.ExitCode == 0, $"{runResult.Output}\n{runResult.Error}");
            using (var doc = JsonDocument.Parse(runResult.Output.Trim().Split('\n')[^1]))
            {
                Assert.Equal("runtime", doc.RootElement.GetProperty("tag").GetString());
                Assert.Equal(Path.GetFullPath(RepoRoot), Path.GetFullPath(doc.RootElement.GetProperty("repo").GetString()!));
                Assert.Equal("deadbeef", doc.RootElement.GetProperty("revision").GetString());
                Assert.Equal(40, doc.RootElement.GetProperty("timeoutMinutes").GetInt32());
                Assert.Equal(15, doc.RootElement.GetProperty("slotTimeoutMinutes").GetInt32());
                Assert.True(doc.RootElement.GetProperty("waitSlot").GetBoolean());
                Assert.True(doc.RootElement.GetProperty("wait").GetBoolean());
            }

            // Falls back to MACHINE_CODE_ROOT under StrictMode when active-runtime.json lacks required fields or is not an object.
            foreach (var incompletePointer in new[] { "{}", "{\"artifact\":\"devhome-shell-active-runtime\"}", "[]" })
            {
                await File.WriteAllTextAsync(pointerPath, incompletePointer);
                var incompleteResult = await RunWithEnvAsync(
                    new Dictionary<string, string?>
                    {
                        ["MACHINE_TOOLS_ROOT"] = toolsRoot + Path.DirectorySeparatorChar,
                        ["MACHINE_CODE_ROOT"] = codeRoot + Path.DirectorySeparatorChar,
                    },
                    "-Check");
                Assert.True(incompleteResult.ExitCode == 0, $"{incompletePointer}: {incompleteResult.Output}\n{incompleteResult.Error}");
                using var doc = JsonDocument.Parse(incompleteResult.Output.Trim().Split('\n')[^1]);
                Assert.Equal("checkout", doc.RootElement.GetProperty("tag").GetString());
                Assert.True(doc.RootElement.GetProperty("check").GetBoolean());
            }

            await File.WriteAllTextAsync(pointerPath, validPointerJson);

            // Falls back to MACHINE_CODE_ROOT when active release lacks packaged Invoke-GuestContracts.ps1.
            File.Delete(runtimeRunner);
            var fallbackResult = await RunWithEnvAsync(
                new Dictionary<string, string?>
                {
                    ["MACHINE_TOOLS_ROOT"] = toolsRoot + Path.DirectorySeparatorChar,
                    ["MACHINE_CODE_ROOT"] = codeRoot + Path.DirectorySeparatorChar,
                },
                "-Check");
            Assert.True(fallbackResult.ExitCode == 0, $"{fallbackResult.Output}\n{fallbackResult.Error}");
            using (var doc = JsonDocument.Parse(fallbackResult.Output.Trim().Split('\n')[^1]))
            {
                Assert.Equal("checkout", doc.RootElement.GetProperty("tag").GetString());
                Assert.True(doc.RootElement.GetProperty("check").GetBoolean());
            }

            // Status forwarding and nonzero exit-code propagation (3 = running, 1 = failed).
            var jobId = new string('c', 32);
            foreach (var expectedCode in new[] { 3, 1 })
            {
                var statusResult = await RunWithEnvAsync(
                    new Dictionary<string, string?>
                    {
                        ["MACHINE_TOOLS_ROOT"] = toolsRoot + Path.DirectorySeparatorChar,
                        ["MACHINE_CODE_ROOT"] = codeRoot + Path.DirectorySeparatorChar,
                        ["STUB_EXIT_CODE"] = expectedCode.ToString(),
                    },
                    "-Status", "-Job", jobId, "-Log");
                Assert.Equal(expectedCode, statusResult.ExitCode);
                using var doc = JsonDocument.Parse(statusResult.Output.Trim().Split('\n')[^1]);
                Assert.True(doc.RootElement.GetProperty("status").GetBoolean());
                Assert.Equal(jobId, doc.RootElement.GetProperty("job").GetString());
                Assert.True(doc.RootElement.GetProperty("log").GetBoolean());
            }

            // Unconfigured workstation fails closed.
            var unconfigured = await RunWithEnvAsync(new Dictionary<string, string?>(), "-Check");
            Assert.NotEqual(0, unconfigured.ExitCode);
            var combined = Regex.Replace(unconfigured.Output + " " + unconfigured.Error, @"\s*\|\s*|\s+", " ");
            Assert.Contains("Invoke-GuestContracts.ps1 is not configured", combined, StringComparison.Ordinal);
        }
        finally
        {
            root.Delete(recursive: true);
        }
    }
}
