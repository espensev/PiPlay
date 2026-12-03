# PiPlay product and engineering specification

Actual behavior is the source and tests named beside each contract. Architecture: [`DECISIONS.md`](DECISIONS.md). Theme values: [`Theme_Preset_Differences.md`](Theme_Preset_Differences.md). Page-script policy: [`YouTube_Compliance.md`](YouTube_Compliance.md). Product language: [`AGENTS.md`](AGENTS.md). Not a media host or replacement player.

## 3. Quality requirements

| ID | Contract | Evidence anchor |
|---|---|---|
| Q-1 | Source audio stays muted/paused while the Popout owns playback. | `YouTubeDomBridge.SuppressPlaybackAsync`; `MainWindow.xaml.cs` 1 s guard. |
| Q-2 | Return preserves current video, playlist/mix context, timestamp, play state, volume/mute/rate, and window state where available. | `PlayerReturnState`, `ReturnPolicy`; `ReturnPolicyTests`. |
| Q-3 | YouTube DOM work is centralized, best-effort, schema-safe, and non-essential to app survival. | `YouTubeDomBridge`; `YouTubeDomBehaviorTests`, `RuntimeFailurePolicyTests`. |
| Q-4 | Use WebView2 Evergreen. | `src/PiPlay/PiPlay.csproj`, `WebViewEnvironmentService`. |
| Q-5 | Do not inspect credentials, download media, alter ads/monetization, bypass restrictions, or remove required YouTube controls/branding. | `YouTube_Compliance.md`; `NavigationPolicy`, `PlayerFirstSurfaceProtocol`. |
| Q-6 | URL/settings/navigation/network/runtime/script failures recover without a crash or stuck duplicate work. | `SettingsService`, `ConsecutiveFailureGate`; `RuntimeFailurePolicyTests`, `SettingsServiceTests`. |
| Q-7 | Move, resize, Pin, close/return, monitor restore, and DPI behavior are native and recoverable. | `WindowPlacementService`, `BorderlessResizeHitTestPolicy`, `RoundedWindowRegionPolicy`; WPF tests. |
| Q-8 | A visible player remains directly interactable at every fade or opacity setting. | `WindowOpacityPolicy`, `PlayerSurfaceDragProtocol`; `WindowOpacityPolicyTests`, `PlayerSurfaceProtocolTests`. |

## 5. Visual and interaction identity

Source controls: navigation, URL/search, profiles, Save as profile, Pin, Auto, Settings, Pop out video, Show Popout. Popout controls: Presentation (`Standard ↔ Focused`), Fade, Pin, Expand/Restore, Close, move handle; Save Profile and Settings stay available in the Focused overlay. Every opened popup, menu, dropdown, item container, and tooltip uses the dark theme; every icon-only control has an accessible name. (`MainWindow.xaml`, `PlayerWindow.xaml`, `ControlStyles.xaml`, UI tests.)

## 6. Auto, Fade, and Pin

### 6.1 Auto

Off by default; eligible only for a playing `/watch` video. Shorts, embeds, home, search, settings, history, and login do not auto-pop. Launch/return uses one identity gate so the returned video is not immediately re-popped. (`AutoPopoutPolicy`, `AutoPopoutPolicyTests`.)

### 6.2 Fade

Popout chrome visibility only. Delay presets: Short `700 ms`, Normal `1200 ms`, Long `2200 ms`, with a `280 ms` pointer-leave fast-hide delay. Session Fade toggles do not persist `FadeEnabled = false`. (`FadePolicy`, `PlayerAppearancePolicy`, `FadePolicyTests`.)

### 6.3 Pin

Source and Popout Pin values are independent. Source Pin is suspended while the Popout owns playback and restored on return. (`MainWindow.xaml.cs`, `PlayerWindow.xaml.cs`, `PlayerPinAffordanceTests`.)

## 7. Opacity and transparency

### 7.1 Controls fade

Pointer, keyboard, focus, pause, and movement recovery apply to the Popout chrome; the strip never becomes a second input mode.

### 7.2 Chrome auto-hide

When enabled, the idle-hidden strip collapses so the video fills the window; top-edge reveal restores it. Fade off keeps it visible. (`PlayerWindow`, `XamlInvariantTests`.)

### 7.3 Whole-window opacity

Active and idle opacity apply to the whole Popout; the Source title backdrop may also use the active wash. UI floor `0.45`; hand-edited persisted values from `0.10` through below `0.45` remain honored. Idle never exceeds active. (`WindowOpacityPolicy`, `WindowOpacityPolicyTests`.)

### 7.4 Click-through

Never set `WS_EX_TRANSPARENT`, transparent hit testing, or a transparent WebView. (`WindowOpacityApplier`, ADR-0006.)

## 8. Non-goals

No media download/re-hosting, ad blocking, restriction bypass, multiple Popouts, browser-native PiP, click-through, transparent WebView, default crop, required global hotkeys, cross-platform build, public telemetry, installer/auto-update, or credential inspection.

## 9. Technical direction

`net10.0-windows` WPF, nullable, implicit usings; `PublishTrimmed=false`, `PublishSingleFile=false`, `SelfContained=false`. WebView2 package in `src/PiPlay/PiPlay.csproj`; SDK in `global.json`; `PerMonitorV2` in `src/PiPlay/app.manifest`. (ADR-0001–0003, ADR-0007.)

- **REQ-APP-01:** one instance per channel/session. A second launch activates the existing instance and hands off a supported YouTube target where applicable; it never contends for the same WebView2 root. The running instance applies each hand-off at most once and acknowledges it. A hand-off its UI thread has not started within the dispatch bound is withdrawn and never applied later; a sender still unacknowledged after one same-request retry reports that PiPlay did not respond. (ADR-0009, `SingleInstanceHandoffPolicy`, `SingleInstanceHandoffTests`.)
- **REQ-APP-02:** exact `--help`, `-h`, and `/?` startup arguments show native executable usage and exit successfully before logging, single-instance election or handoff, settings, WebView2, or window creation. Help wins over every other argument and creates no persistent application state. Outside help, the first argument accepted by `YouTubeUrlHelper.TryParse` is handed to normal startup verbatim; unsupported arguments are ignored.

## 10. Playback and presentation

### 10.1 Normal page mode

Default: real YouTube watch page. Valid `PL...` and `RD...` list IDs remain in Normal watch URLs and return context. (`YouTubeUrlHelper`, `YouTubeUrlHelperTests`.)

### 10.2 Compact mode

Compact playback was removed on 2026-11-30; every Popout is a Normal watch page (ADR-0010).

### 10.3 Local Compact shell

Compact playback was removed on 2026-11-30; every Popout is a Normal watch page (ADR-0010).

### 10.4 Standard and Focused

Standard is default. Focused overlay: [`YouTube_Compliance.md`](YouTube_Compliance.md). (`YouTubeDomBridge`, `PlayerFirstSurfaceProtocol`, `PlayerSurfaceProtocolTests`.)

## 11. Runtime coordination

One WPF dispatcher owns native/window state. Launch, return, navigation, and page calls are generation- or single-flight-guarded. Normal Popout DOM sync `250 ms`; Source suppression `1 s`; normal-page DOM execution `5 s`; connected single-instance client pipe payload `2 s`; single-instance hand-off UI dispatch `2.5 s`, sender acknowledgement wait `3.5 s` (dispatch plus a `0.5 s` minimum margin stays below it), pipe connect `2 s`, request hand-over `1 s`, reply hand-back until the sender closes `1 s`, one same-request retry. Timers stop on close/navigation. (`MainWindow.xaml.cs`, `PlayerWindow.xaml.cs`, `YouTubeDomBridge`, `SingleInstancePipePolicy`, `SingleInstanceHandoffPolicy`, `RuntimeFailurePolicyTests`, `SingleInstanceHandoffTests`.)

## 12. Component contracts

### 12.1 MainWindow / Source Window

Owns Source browsing, navigation/profile commands, launch/return, placeholder, and shared Settings. Does not parse URLs, embed raw JavaScript, or write settings directly.

### 12.2 PlayerWindow / Popout Player

Owns Popout chrome/playback, Pin/Fade/appearance, placement, state polling, and the close report. Does not own Source navigation, profiles, or the global Settings transaction.

### 12.3 WebViewEnvironmentService

Owns one environment, data folder, and missing-runtime recovery.

### 12.4 YouTubeUrlHelper

Parses supported YouTube video/share/Shorts/embed/watch-playlist URLs and builds normalized watch targets. Valid list IDs are retained; malformed IDs produce a non-blocking fallback reason. (`YouTubeUrlHelperTests`.) `StartupArgumentPolicy` uses the same parser for command-line launch arguments; it accepts the first supported target verbatim and otherwise starts without one. (`StartupArgumentPolicyTests`.)

### 12.5 YouTubeDomBridge and host protocols

All normal-page JavaScript belongs in `YouTubeDomBridge`. Host requests are exact-schema, versioned, nonce/document-token checked, source checked, and trusted-input gated. Focused actions and drag-message rules: [`YouTube_Compliance.md`](YouTube_Compliance.md).

### 12.6 SettingsService

Schema `5`, sanitization/migration/recovery, atomic persistence. Migration is one presence-based seed — a file saved before the theme model (no `theme` block) gets one derived from the legacy player values, which are then dropped from the file — plus the schema `3`/`4` unlock (fade is always on from schema 5, and a manually disabled strip auto-hide is cleared). Corrupt `settings.json` is quarantined with a timestamp; quarantines older than 30 days are deleted. (`SettingsService`, `SettingsServiceTests`.)

## 13. Video Popout lifecycle

### 13.1 Preconditions

Browser ready; no launch, return, clear, or shutdown in progress; no player exists; target is a supported video or playlist page. A playlist-only page may use its first rendered playable item. (`PopoutTargetResolverTests`.)

### 13.2 Launch

Capture Source state and target, acknowledge mute+pause, hide Source WebView, show the placeholder, and create/navigate the single Popout with the shared environment. A first item adopted from a playlist-only page starts at zero; an unrelated miniplayer/preview timestamp is never carried into it. Failure restores Source visibility and captured playback state. (`MainWindow.xaml.cs`, `PopoutTargetResolverTests`.)

### 13.3 Source Placeholder

While active, disable Source navigation and URL commands; profile switching/saving, **Save as profile** in the Live Stage Monitor card, Auto-off, and both recovery actions remain available. **Show Popout** and **Bring video back** remain separate. The card displays the current Popout title as tracks advance. Selecting a browse-only profile during playback shows a reminder to bring video back first. Must not leave WebView content bleeding through. (`MainWindow.xaml.cs`, XAML tests.)

### 13.4 Race gate

Returns when the browser is not ready, launch/return/clear/shutdown is active, or a Popout already exists. A launch re-checks clear, shutdown, and Source-core identity after every await and before creating the Popout; if any changed, it rolls back through 13.5 without a failure prompt and without driving the Source page. (`MainWindow.xaml.cs`, `MainWindowLifecycleTests`, `MainWindowClearDataTests`.)

### 13.5 Failure

Hide the placeholder, restore Source, restore captured state where possible, report a concise error, suppress repeated failure noise. (`ConsecutiveFailureGate`, `RuntimeFailurePolicyTests`.)

## 14. Return and close

Return state is nullable; zero is a valid timestamp. Known live Popout state wins over launch fallback. Same-video return seeks; a different video/list navigates with context before replaying timestamp, play state, volume/mute, and rate where YouTube permits. Return restores Source placement/Pin and arms Auto de-dup before asynchronous replay. (`PlayerReturnState`, `ReturnPolicy`, `ReturnPolicyTests`, `MainWindow.xaml.cs`.)

## 15. WebView and navigation

### 15.2 Navigation and new windows

Source and Popout allow YouTube plus the supported Google sign-in/account hosts. Unrelated HTTP(S) targets open externally or are blocked by surface policy. The allowlist is a navigation guardrail, not a malicious-page security boundary. (`NavigationPolicy`, `NavigationPolicyTests`.)

### 15.3 Navigation failure

Failure keeps a safe URL and exposes retry behavior. (`MainWindow.xaml.cs`.)

### 15.4 Runtime failure

Missing or failed WebView2 exposes install/retry recovery. (`WebViewEnvironmentService`, `RuntimeFailurePolicyTests`.) A WebView2 process failure after startup is routed to the same recovery panel with Retry, and Source commands are disabled until it recovers; only browser- and render-process exits count (the rest recover inside WebView2), and Retry rebuilds the browser after a browser-process exit or reloads after a render-process exit. Retry returns to the page the Source was on when it failed (the live core's address after a render exit, else the address bar — never a fresh core's `Source`, which is `about:blank`); a Popout reloads its page automatically once per window after a render-process exit, then leaves the crash page to the user. (`MainWindow.xaml.cs`, `BrowserFailurePolicy`, `BrowserFailurePolicyTests`, `BrowserRecoveryTests`.)

An unhandled dispatcher exception is logged and recovered from behind at most one message box at a time; a repeat of the same fault signature (exception type plus throw site) within `10 s` of the last dialog is logged only. Out-of-memory, stack-overflow, access-violation, and SEH faults are logged, get one dialog, and are then left to terminate the process rather than marked handled. A fault raised once shutdown has started is logged without a dialog and does not block the exit. (`DispatcherFaultPolicy`, `App`, `RuntimeFailurePolicyTests`.)

## 16. Window behavior

### 16.1 Size and DPI

Keep `UseLayoutRounding=False` and `AllowsTransparency=False` on top-level windows. (`MainWindow.xaml`, `PlayerWindow.xaml`, XAML tests.)

### 16.2 Dragging

Popout chrome strip is `38 DIP` (`PlayerWindow.xaml`). Trusted primary mouse/pen drag on passive surface pixels begins only after `SystemParameters.MinimumHorizontalDragDistance` / `MinimumVerticalDragDistance`; below it the event remains a click. Interactive controls, ads, menus, captions, timelines, links, and overlays are excluded. Drag messages contain no coordinates. (`PlayerSurfaceDragProtocol`, `YouTubeDomBehaviorTests`, `PlayerWindow.xaml.cs`.)

### 16.3 Resizing and borderless framing

Native `12 DIP` resize band and `96 DIP` diagonal reach; not a `96 x 96` content-stealing square. When the Popout chrome strip collapses (`Focused` presentation or `Standard` auto-hide), `PlayerWindow` reserves a `6 DIP` resize inset on all four sides and switches its background to pure `#000000`; `PopoutEdgeBorder` is shown only when `RoundedWindowRegionPolicy.ShouldShowPopoutEdgeBorder` is true. `PlayerWindow` maximizes across the full monitor (16.5) while `MainWindow` maximizes to the monitor work area (`BorderlessWindowHelper.EnableProperMaximize`). (`BorderlessResizeHitTestPolicy`, `RoundedWindowRegionPolicy`, `BorderlessWindowHelper`, tests.)

### 16.4 Multi-monitor behavior

`PerMonitorV2` is required; restore the prior monitor when available, otherwise clamp to visible work area. A restore that lands on a monitor with another DPI re-applies the placement once, so WPF's DPI rescale does not change the saved pixel size. A saved placement makes the start location Manual. A Source Window or Popout Player that opens with a saved placement opts out of PowerToys FancyZones' move on opening: before it first shows, it sets the window property FancyZones puts on a window it has moved, and FancyZones skips a window that carries it. A window that opens without a saved placement sets nothing. Zone snapping and "last known zone" are unaffected. (`WindowPlacementService`, `PlacementMathTests`, `WindowPlacementServiceTests`, WPF tests.)

### 16.5 Expand

Popout Expand (maximize) covers exactly its monitor, taskbar included, with no window region: no frame overhang and no WindowChrome work-area clip, in every corner mode. `WM_GETMINMAXINFO` values are pre-compensated for the window manager's primary-monitor translation. ADR-0008's rounded region remains floating-only. (`BorderlessWindowHelper.EnableFullMonitorMaximize`, `PlacementMath.FullMonitorMaximize`; `PlacementMathTests`, WPF tests.)

## 17. Profiles and appearance ownership

Profiles contain a name, URL, optional presentation/accent/Pin values, and placement. Non-null profile fields override global values; unset fields inherit. Quick-saving a new profile auto-seeds a distinct curated accent (`ProfileAccentService.PickDistinctProfileAccent`), active profiles can be cleared to return to global settings, and Popout launches apply matching profile `Topmost` and `Bounds` overrides (`ProfileService.ResolveLaunchOverrides`). Duplicate names ask whether to replace the profile, URLs validate, and broken values fail gracefully. The Save as profile actions (toolbar star, menu item, Source card) are disabled with a tooltip reason while the current page — or, with a Popout open, the Popout's address — is not a savable video, playlist or channel page.  A profile's pin applies to Popout launches only; the main window keeps its own Pin regardless of the active profile. Quick-save captures Pin and placement from the live Popout when one is open; without one a new profile leaves both unset and an overwrite keeps its own saved values. (`ProfileService`, `ProfileAccentService`, `ProfileServiceTests`, `ProfileAccentServiceTests`.)

## 18. Logging

Queue `4096` entries, batches `64 KiB`, failed-batch retention `512 KiB`, rotation near `1,000,000` bytes, files `logs\piplay.log` and one `.1` backup under the data root. Never log cookies, authorization headers, credential-bearing URLs, secrets, or unsanitized search text. (`Log`, `LoggingServiceTests`, `AppPaths`.)

## 19. Security and privacy

No telemetry, analytics, crash upload, or credential collection (`PrivacyService`, `Log`). Under the ADR-0007 data root:

| Data | Location | Contents |
|---|---|---|
| App state | `settings.json` | Schema `5` |
| Diagnostics | `logs\piplay.log` | plus one `.1` backup |
| Browser profile | `WebView2UserData\` | cookies, cache, permissions, YouTube/Google session; shared by Source and Popout |

**Reset app state** replaces app settings with defaults, removes stale settings quarantines, and does not touch browser data or logs. **Clear browser data** is separate and confirmed: closes the Popout, `ClearBrowsingDataAsync(AllProfile)`, single-flight through a `30 s` UI timeout. It is refused, and disabled in an open Settings dialog, while a Popout launch or return is in flight. The underlying browser clear determines when the session is actually gone; until it ends only Clear itself stays unavailable, and Pop out, Auto, Source commands, and Settings reopen after the UI timeout. (`PrivacyService`, `MainWindow.xaml.cs`, `PrivacyServiceTests`, `MainWindowClearDataTests`.)

## 20. Accessibility and usability

Every icon-only control has an accessible name and keyboard focus. Pin and Pop out video names state the next action. `Ctrl+L` (`ModifierKeys.Control` only, never `AltGr+L`) and `F6` (`ModifierKeys.None`) focus the Source URL while Source commands are available; `Escape` inside `UrlBox` reverts unsubmitted edits and returns focus to the browser. Accent contrast is gated: toolbar glyphs keep 3:1 on the title tint at every accent intensity, accent and destructive button labels are picked per state fill at 4.5:1, and accent used as small text uses a derived text-safe token at 4.5:1. (`MainWindow.xaml`, `PlayerWindow.xaml`, `MainWindow.xaml.cs`, UI tests.)

## 21. Packaging and release

Exact-source Stable publishing requires committed `VERSION`, `BUILD_NUMBER`, a clean tree, a `HEAD` that is already on origin's published main line (fetched and proven by ancestry before the test lane; a commit that main has since moved past is accepted only when its stable tag already points at it), and a Stable deployment root supplied by `PIPLAY_STABLE_ROOT` or `-DeployRoot`. The verifier checks manifest hashes and source identity. Signing is optional through `-SignScript` and runs before hashes. (`Build-PiPlay.ps1`, `Publish-Stable.ps1`, `Verify-StableDeploy.ps1`.)

## 22. Quality gates

### 22.1 Automated contract coverage

Automated gate: `scripts/Test-LocalCI.ps1` (including `ReleaseScriptPolicyTests` behavioral execution of `scripts/Test-PublishLock.ps1`, `scripts/Test-DeploySwap.ps1`, and `scripts/Test-PublishMetadata.ps1`).

### 22.2 Deployed UI smoke

`scripts/Test-UiSmoke.ps1` checks `PopOutButton`, `UrlBox`, `CloseButton`, `ProfilesCombo`, and `SettingsButton` against the deployed executable, uses an isolated data root, foregrounds the real HWND in a per-monitor-DPI-aware capture context, and rejects blank/uniform frames. Needs an interactive desktop and WebView2.

### 22.3 End-user acceptance

Listen for duplicate audio through Popout launch/return (Q-1). Exercise one real playlist/mix return when available. Record unavailable account/ad/profile states as not run.

## 23. Deferred scope

Alternate main-window layouts, chrome-only/video-opaque transparency, curve-following outer border/shadow styling, tray mode, optional global hotkeys, and import/export. (Compact playback was removed on 2026-11-30; see ADR-0010 for the restore point.)

## 24. Unresolved work

- **Q-1 live audio proof:** Source suppression reasserts every `1 s` (`MainWindow.xaml.cs`). Tests and visual smoke cannot certify no brief acoustic overlap during ads, autoplay-next, SPA rerenders, or `start_radio=1`. A plain-video pop-out and return has been checked by ear on a deployed Stable copy and produced no overlap; those other paths remain unobserved.
- **Start placement against a program that moves new windows:** such a program can move a window just after it first shows. Measured on a five-display desktop with PowerToys FancyZones' "Move newly created windows to the current active monitor" on: up to 0.16.2 the Source Window was moved to the display under the cursor about 50 ms after it first showed (0.16.2: 3 of 4 starts made from another display; 0.16.1: 4 of 7), and the moved position was saved on close (`docs/reviews/review-2026-12-02-v0-16-releases.md`). The opt-out (16.4) answers FancyZones only, and through a property name FancyZones does not document. Not shown: the opt-out on a deployed Stable copy; a start with a saved maximized placement, which FancyZones did not move in the starts that were made; the same starts with the FancyZones option off. The Popout Player restores its placement the same way: its window, started in a test host with a saved placement on a display the pointer was not on, was moved to the pointer's display in 24 of 195 starts without the opt-out and in 0 of 50 with it (those 50 alternated with 50 of the starts without it, 9 of which were moved). Not shown for the Popout: a live one opened from the Source Window.
- **Runtime-scheme policy:** `NavigationPolicy.IsAllowed` permits top-level `about:`, `data:`, and `blob:` on both surfaces (`NavigationPolicyTests`). No recorded product need for top-level `data:`.
- Exact playlist queue position is not part of `PlayerReturnState`; return preserves video/list IDs, not an index contract.

## 26. Implementation constraints

### 26.3 Video selector

`YouTubeDomBridge`:

```js
document.querySelector('#movie_player video.html5-main-video') ||
document.querySelector('video.html5-main-video') ||
document.querySelector('video')
```

### 26.4 Atomic settings save

Write and flush a temporary file, then `File.Replace` when the destination exists, else `File.Move`; never `File.Copy` onto live settings. (`SettingsService.AtomicWrite`.)
