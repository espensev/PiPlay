# PiPlay

Play YouTube in a floating, borderless window on Windows.

## Features

- **Pop out video** moves playback to the Popout Player and silences the Source Window. **Show Popout** focuses the existing player. **Bring video back** restores the video, playlist or Mix, time, play state, volume and speed where YouTube permits.
- Enable **Auto** to pop out playing watch-page videos. It defaults off and skips Shorts, browsing and sign-in pages.
- Choose **Standard** for the watch page or **Focused** to fit the video without cropping. YouTube keeps its controls, captions, quality settings and ads. See the [YouTube policy](docs/YouTube_Compliance.md).
- Drag the Popout by the top bar or video, resize from an edge or corner, or **Expand** to fill the display. Both windows remember their placement. **Pin** either window to keep it on top.
- **Fade** hides idle controls. Move to the top edge to reveal them. Idle opacity dims the whole Popout while it stays interactive.
- Save a video, playlist or channel as a **profile** with its own accent and Popout view, Pin and placement. Customize Sharp Dark, Minimal or Soft Glass in Settings. See [theme values](docs/Theme_Preset_Differences.md).
- Focus the address box with `Ctrl+L` or `F6`. Press `Escape` to discard an unsubmitted edit. Icon-only controls have screen-reader names.
- **Reset app state** keeps your sign-in. **Clear browser data** clears the session. Settings, logs and the browser profile stay local. If WebView2 fails, choose **Retry** in the Source Window. See the [product specification](docs/PiPlay_Product_Engineering_Spec.md).

## Install

Download the Windows x64 Stable ZIP from the [latest release](https://github.com/espensev/PiPlay/releases/latest). Install the .NET 10 Desktop Runtime and Microsoft Edge WebView2 Runtime if needed.

- Extract the ZIP into its own folder and run `PiPlay.exe`.
- To update, close PiPlay and replace the application files. Keep `PiPlayData` for settings, profiles and YouTube sign-in. See the [changelog](docs/CHANGELOG.md).

### Git-free maintenance

On PowerShell 7.4 or later, run the bundled `scripts/Install-PiPlay.ps1` from outside the installation folder. Public release downloads need no credentials. For private access set `GH_TOKEN` with read access to repository contents. Older ZIPs without these scripts need a trusted copy of the three files `Install-PiPlay.ps1`, `StableArchive.ps1` and `PublishLock.ps1` together.

- With no arguments or `-CheckOnly`, download and verify the latest published Stable ZIP without changing files. Use `-Apply -WhatIf` to preview the target.
- For first install, run `./scripts/Install-PiPlay.ps1 -InstallRoot $env:PIPLAY_STABLE_ROOT -Apply` from an extracted bundle after setting the target to a dedicated absolute directory. The default is the containing installed copy, then `PIPLAY_STABLE_ROOT`, then the local application data folder under `PiPlay-Stable`.
- Use `-Apply` to update. Close PiPlay first to save your session. Only the target executable is stopped. The updater keeps the previous copy beside the target under `.piplay-before` and carries `PiPlayData` forward. Older backups gain a unique suffix.
- Use `-Rollback` to swap back. After an interrupted swap, use `-Recover` with the same explicit target from a separate copy of the scripts. Both operations work offline. A failed download leaves the installation untouched.

## Command line

`PiPlay.exe <YouTube link>` opens the link in the running instance if present. For executable help in PowerShell, run

```powershell
& .\PiPlay.exe --help
```

## Local gate

```powershell
pwsh -NoProfile -File .\scripts\Test-LocalCI.ps1
```

Pass `-Plan` to preview prerequisite checks, restore, Debug tests and the Release build.

## Commit CI on Windows

Use PowerShell 7.4+, Git, Node 24+ and a .NET 10 SDK compatible with `global.json`. Review the commit first. The build executes its scripts and tests with your account's permissions, GitHub login included. Never feed public pull requests straight to a persistent machine.

```powershell
.\scripts\Invoke-CommitCI.ps1
# After reviewing the displayed commit, use its full SHA and the current main.
$main = (git ls-remote origin refs/heads/main).Split("`t")[0]
.\scripts\Invoke-CommitCI.ps1 -Commit $reviewedCommit -Base $main -Run
```

The command exports the commit without working tree changes and runs the [local gate](#local-gate) in a fresh folder. The commit must contain `$main`. The script saves `result.json` and the gate output (`gate.log` when the gate runs) under `$env:MACHINE_WORKLOAD_ROOT\PiPlay\ci`. Use `-ResultsRoot` to choose another location. A pass requires exit code zero, the gate's final success message and at least one test, with none failed or skipped.

For a separate Windows builder, run `-Export` in place of `-Run`. Transfer the ZIP to an authorized, isolated workspace. Use a trusted copy of the script there with `-Run -Commit $reviewedCommit -Base $main -Archive $zipPath -Sha256 $expectedHash`. Take all three values from the trusted export. Keep GitHub credentials off the builder. Arrange shared VM access separately. Results stay local.

**A commit CI result does not satisfy the branch rules.** `main` requires `Build and test (Windows)` from GitHub Actions. Keep `.github/workflows/ci.yml` until another provider's check is required in its place. A pull request whose merge commit lacks that workflow gets no check.

## Development and promotion

- **SND-HOST** — Branch from current `main` as `snd-<machine>/...`, run commit CI and open a pull request. A merge still needs the `Build and test (Windows)` check. PiPlay permits GitHub-hosted Windows checks and restricts workflow actions to those owned by GitHub.
- **SND-DESK** — Fast-forward a clean test worktree, use disposable test/UI data and promote merged releases through the Stable scripts.

## Stable acceptance

Set `PIPLAY_STABLE_ROOT` to the machine-local Stable directory.

```powershell
$stableRoot = $env:PIPLAY_STABLE_ROOT
if ([string]::IsNullOrWhiteSpace($stableRoot)) { throw 'Set PIPLAY_STABLE_ROOT first.' }
.\scripts\Publish-Stable.ps1 -DeployRoot $stableRoot
.\scripts\Verify-StableDeploy.ps1 -DeployRoot $stableRoot
pwsh -NoProfile -File .\scripts\Test-UiSmoke.ps1 -ExePath (Join-Path $stableRoot 'PiPlay.exe')
```

Complete the [live playback checks](docs/PiPlay_Product_Engineering_Spec.md#223-end-user-acceptance) on that copy.

### Publish the verified ZIP

Use PowerShell 7.4 or later. Run `./scripts/Publish-Release.ps1` to recheck the deployed copy, committed Stable tag and original archive. Supply `-Archive` if the original ZIP moved. The command reads `PIPLAY_STABLE_ROOT` or accepts `-DeployRoot`.

Only after release approval and publication of the matching tag, provide `GH_TOKEN` with repository contents write access and run `./scripts/Publish-Release.ps1 -Publish`. The command uploads the verified bytes, checks the asset digest and reports the release URL. Retry the same command after an upload error. It resumes a missing asset and leaves a matching one in place. Investigate any digest conflict before proceeding. No rebuild or reinstall is required.

Run `./scripts/Test-StableRelease.ps1` for offline archive and API fixtures.
