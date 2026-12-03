# PiPlay

Windows WPF app (`net10.0-windows`, WebView2 Evergreen: `src/PiPlay/PiPlay.csproj`, `global.json`) that plays YouTube in one Video Popout. Product contract: [`docs/PiPlay_Product_Engineering_Spec.md`](docs/PiPlay_Product_Engineering_Spec.md).

## Features

Numbers in brackets are sections of the product contract; ADRs are in [`docs/DECISIONS.md`](docs/DECISIONS.md).

- **Pop out video** moves the playing YouTube video to one floating, borderless Popout Player. Meanwhile the Source Window shows a placeholder with the current title, and its own playback stays muted and paused (13, Q-1).
- **Bring video back** returns playback to the Source Window with the video, its playlist or Mix, the timestamp, play state, volume and speed, where YouTube allows (14, Q-2).
- **One Popout.** **Show Popout** brings the existing Popout to the front, and a video opened from inside the Popout plays in it (ADR-0005).
- **Auto** pops out a playing watch-page video on its own. It is off by default and leaves Shorts, home, search and sign-in pages alone (6.1).
- **Standard and Focused views.** Standard is the normal YouTube watch page. Focused fits the video to the window with overlay controls and letterboxes instead of cropping. YouTube's own controls, captions, quality settings and ads stay in place (10.4, [`docs/YouTube_Compliance.md`](docs/YouTube_Compliance.md)).
- **Playlists and Mixes** stay with the video in the Popout and on the way back (10.1).
- **Pin** keeps a window on top. The Source Window and the Popout each have their own (6.3).
- **Fade and opacity.** The Popout's top bar hides after a short, normal or long delay and returns at the top edge. The Popout can rest at a lower opacity while idle, and it is never click-through (6.2, 7).
- **Profiles** save a video, playlist or channel with its own name, accent color, view, Pin, and Popout position and size (17).
- **Window behavior.** Drag the Popout by its top bar or by the video, resize it from any edge or corner, and expand it over the whole display. Both windows come back on the display and at the size they were left, also across displays with different scaling (16).
- **Themes.** Sharp Dark, Minimal and Soft Glass, with your own accent color, accent intensity and corner style ([`docs/Theme_Preset_Differences.md`](docs/Theme_Preset_Differences.md)).
- **Keyboard and screen readers.** `Ctrl+L` or `F6` focuses the address box, `Escape` reverts an unsubmitted edit, and every icon-only control has an accessible name (20).
- **Start with a link.** `PiPlay.exe <YouTube link>` opens that link, and a second launch hands its link to the window that is already running (9).
- **Recovery.** If the WebView2 runtime is missing or stops working, the Source Window shows a recovery panel with Retry (15.4).
- **Privacy.** No telemetry, analytics or crash upload. Settings, logs and the browser profile stay in the app's data folder, and Settings has separate **Reset app state** and **Clear browser data** actions (19).

PiPlay shows real YouTube pages. It does not download media, block or skip ads, or bypass restrictions (8, Q-5).

## Install

Download the Stable ZIP from the [latest release](https://github.com/espensev/PiPlay/releases/latest). It is built for Windows x64 and needs the .NET 10 Desktop Runtime and the Microsoft Edge WebView2 Runtime (ADR-0002, ADR-0003).

- **Fresh installation:** extract the ZIP into its own folder and run `PiPlay.exe`.
- **Update:** close PiPlay and replace the files in its folder with the ZIP's contents. Keep the `PiPlayData` folder: it holds the settings, the profiles and the YouTube sign-in (ADR-0007).

Changes per version: [`docs/CHANGELOG.md`](docs/CHANGELOG.md).

## Command line

Command-line help is owned by the executable:

```powershell
& .\PiPlay.exe --help
```

`-h` and `/?` are equivalent exact aliases. PowerShell `Get-Help` does not inspect native executables, so invoke PiPlay with one of those arguments instead.

## Local gate

```powershell
pwsh -NoProfile -File .\scripts\Test-LocalCI.ps1
```

`-Plan` prints the gate commands. The script owns Node/version checks, restore, Debug tests, temporary test data, and the non-mutating Release build.

## Development and promotion

SND-HOST owns routine feature work: start from current `main`, use a machine-namespaced `snd-<machine>/...` branch (both `snd-host/...` and `snd-desk/...` are in use), run the local gate, and open a pull request. GitHub-hosted `Build and test (Windows)` is the required merge check.

SND-DESK owns clean validation and Stable acceptance. Fast-forward a clean test worktree, keep automated test/UI data disposable through the repository scripts, and never replace the Stable runtime with source or feature-branch output. Promote only a merged, committed release through the Stable scripts below; `Publish-Stable.ps1` refuses an exact-source publish whose `HEAD` is not on origin's main line.

## Stable acceptance

Set `PIPLAY_STABLE_ROOT` to the machine-local Stable directory:

```powershell
$stableRoot = $env:PIPLAY_STABLE_ROOT
if ([string]::IsNullOrWhiteSpace($stableRoot)) { throw 'Set PIPLAY_STABLE_ROOT first.' }
.\scripts\Publish-Stable.ps1 -DeployRoot $stableRoot
.\scripts\Verify-StableDeploy.ps1 -DeployRoot $stableRoot
pwsh -NoProfile -File .\scripts\Test-UiSmoke.ps1 -ExePath (Join-Path $stableRoot 'PiPlay.exe')
```

Do not use source or `bin` output as release evidence. On that verified copy: pop out a playing video and listen through launch and return/close (Q-1); repeat once with a playlist or mix when available; record unavailable ads/account/profile states as not run.
