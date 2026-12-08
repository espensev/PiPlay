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

## Development and promotion

- **SND-HOST** — Branch from current `main` as `snd-<machine>/...`, run the local gate and open a pull request. Require the GitHub-hosted `Build and test (Windows)` check.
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
