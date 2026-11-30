# PiPlay decisions in force

Supersede an ADR here; do not silently contradict it. New decisions use the next unused `ADR-NNNN` ID.

## ADR-0001 — WPF shell (accepted)

PiPlay is Windows-only WPF hosting YouTube with WebView2. Native chrome owns move/resize, topmost, placement, DPI, focus, and UI Automation names. (`src/PiPlay/PiPlay.csproj`, `MainWindow`, `PlayerWindow`.)

## ADR-0002 — .NET 10 without aggressive packaging (accepted)

Target `net10.0-windows`; keep `Nullable` and `ImplicitUsings` enabled, `SelfContained=false`, `PublishTrimmed=false`, `PublishSingleFile=false`, and no NativeAOT. (`src/PiPlay/PiPlay.csproj`.)

## ADR-0003 — WebView2 Evergreen (accepted)

Use Microsoft WebView2 Evergreen through the package version in `src/PiPlay/PiPlay.csproj`, with no fixed browser executable. Source and Popout share one environment and channel-resolved data root. Missing runtime must surface install/retry recovery. (`WebViewEnvironmentService`.)

## ADR-0004 — Native Popout (accepted)

The borderless Popout owns a second WebView2. Source playback is muted/paused, Source WebView is hidden behind the Source Placeholder, and the shared environment/session is retained. Browser-native PiP is not used. (`MainWindow.xaml.cs`, `PlayerWindow.xaml.cs`.)

## ADR-0005 — One Popout Player (accepted)

Exactly one Popout exists. `_popoutInProgress`, `_returnInProgress`, and `_player` are the lifecycle ownership guards. **Show Popout** activates the existing player; **Bring video back** captures state, closes it, and returns playback. A playable Popout navigation retargets that player. (`MainWindow.xaml.cs`, `ReturnPolicy`.)

## ADR-0006 — No click-through (accepted)

Fade and opacity are visual only. Do not set `WS_EX_TRANSPARENT`, pass through mouse input, or use a transparent WebView. Settings stops at `0.45`; hand-edited persisted values from `0.10` through below `0.45` remain honored. (`WindowOpacityPolicy`, `WindowOpacityPolicyTests`.)

## ADR-0007 — Stable channel and portable data (accepted)

`PiPlayChannel` is baked into assembly metadata; `PIPLAY_CHANNEL` is a test/diagnostic override. `PIPLAY_DATA_ROOT` overrides data location. Otherwise Stable uses `<exeDir>\PiPlayData`, Default uses `%LOCALAPPDATA%\PiPlay`. Each channel has its own per-session mutex; Default and Stable may run side by side. Stable deployment uses `PIPLAY_STABLE_ROOT`, `Publish-Stable.ps1`, and `Verify-StableDeploy.ps1`; `PiPlayData` stays in place during staged replacement. (`AppChannel`, `AppPaths`, `DeploySwap.ps1`.)

## ADR-0008 — Rounded Popout region (accepted)

Only a floating Popout with effective `Round` corners receives the DPI-scaled native region: `22 DIP` for Soft Glass/explicit Round. Resize/DPI refreshes it; maximize/snap clears it and floating restore reapplies it. Keep standard WebView2, `AllowsTransparency=False`, native opacity, and the resize subclass. The region does not promise a curve-following DWM border/shadow; composition hosting remains deferred. (`RoundedWindowRegionPolicy`, `RoundedWindowRegionApplier`, WPF tests.)

## ADR-0009 — Acknowledged single-instance hand-off (accepted)

A second launch sends one `v1` request line (random request ID, escaped URL) over the per-session pipe and waits for `applied` or `not-applied`, retrying once with the same ID. The running instance posts the request to the UI dispatcher and decides within the dispatch bound: a dispatch the UI thread has not started is aborted and answered `not-applied`; a started one is answered `applied`. The dispatch bound plus a margin stays below the sender's acknowledgement wait, and each request ID applies at most once, so a retry never applies a link twice. A sender still unacknowledged after its retry reports that PiPlay did not respond, and a withdrawn hand-off never applies afterwards. A hand-off that throws on the UI thread counts as applied and is logged there, because a posted dispatcher operation keeps its exception. Every pipe step is bounded, and the running instance closes its end only after the sender closes, so the next one-instance pipe never finds the old one still open. The sender closes its mutex handle before handing off, so a relaunch after the running instance exits can start. (`SingleInstanceHandoffPolicy`, `SingleInstancePipeTransport`, `DispatcherHandoffDispatch`, `App.xaml.cs`, `SingleInstanceHandoffTests`.)

## ADR-0010 — Compact playback removed (accepted)

The dormant Compact embedded-player mode is deleted: every Popout is a Normal watch page. The mode had been unreachable since the 2026-06-25 gate (a compile-time switch that was `false`), and nothing else used the local `piplay.local` shell — the Focused overlay has its own bridge and protocol. Profile `mode` and the global `compactMode` settings key are ignored by the loader and drop out on the next save. Restore point: `92d1167` (the last main revision containing the Compact code); a revival is a revert plus re-validation against YouTube. (`PlayerWindow`, `MainWindow`, `YouTubeUrlHelper`, `SettingsServiceTests`.)
