# PiPlay product and engineering specification

See [architecture decisions](DECISIONS.md), [theme values](Theme_Preset_Differences.md) and [product terminology](AGENTS.md).

## 3. Quality requirements

| ID | Contract | Evidence |
|---|---|---|
| Q-1 | Keep Source playback muted and paused while the Popout owns it. | `MainWindow.MuteSource`, `YouTubeDomBridge.SuppressPlaybackAsync`, Source suppression guard |
| Q-2 | Preserve playback, playlist/Mix context and window state on return (§14). | `PlayerReturnState`, `ReturnPolicyTests` |
| Q-3 | Centralize DOM access. Treat missing elements and unexpected result schemas as recoverable. | `YouTubeDomBridge`, `YouTubeDomBehaviorTests` |
| Q-4 | Use WebView2 Evergreen. | ADR-0003 |
| Q-5 | Follow the [YouTube usage and page-script policy](YouTube_Compliance.md). | `NavigationPolicy`, `PlayerFirstSurfaceProtocol` |
| Q-6 | Recover from URL, settings, navigation, network, runtime and script failures without crashes or stuck work. | `RuntimeFailurePolicyTests`, `PopoutTroubleTests`, `SettingsServiceTests` |
| Q-7 | Keep move, resize, Pin, close/return, monitor restore and DPI behavior native and recoverable. | §16, `WindowPlacementServiceTests` |
| Q-8 | Keep the visible player interactive at every fade and opacity level. | `WindowOpacityPolicyTests`, `PlayerSurfaceProtocolTests` |

## 5. Visual and interaction identity

- Source controls cover navigation, URL/search, the profile button and its panel, the Save as profile star, Pin, Auto, Settings, Pop out video and Show Popout.
- The address box shows the address of the open page, in-page navigation included. On Home it is empty and says what it takes. An address that arrives while someone types there leaves the text alone, also while they visit another app. An address PiPlay opens in the browser instead leaves the box showing the open page. While the video plays in the Popout the box is empty and off, and says so. (`SourceAddressTests`.)
- Pop out video is on when the address names a video or playlist, on a channel's `/live` page, on a clip, and on YouTube Music, where a song plays on under any page. Where the address names neither, the page's player names the video, or else the canonical link. Elsewhere it is off and its tooltip says why. Auto and profile launches do not go through this rule. (`PopoutTargetResolver`, `PopoutTargetResolverTests`.)
- The Popout strip offers move, the video title, Save as profile, Settings, view, Fade, Pin, Expand/Restore and Close. The title trims with an ellipsis and hovering the drag area shows all of it. To keep the title at least `200 DIP` wide, Save and Settings go first, then Fade; view, Pin, Expand and Close always stay.
- Focused view shows the video title and Save as profile, Settings, Standard view, Pin, Expand/Restore and Close. Play, seek, volume, captions and next are YouTube's own controls.
- Apply the dark theme to popups, menus, dropdowns, item containers and tooltips.

## 6. Auto, Fade, and Pin

### 6.1 Auto

Auto defaults off. Only a playing `/watch` video qualifies, once YouTube's player has the video that the address names (§14). Reuse the launch identity on return to prevent immediate re-popout. (`AutoPopoutPolicyTests`.)

### 6.2 Fade

Fade affects Popout chrome only. Use the [preset delays](Theme_Preset_Differences.md#presets) inside the window and `280 ms` on pointer leave. Turning Fade off lasts for the session.

### 6.3 Pin

Suspend the independent Source Pin during Popout playback and restore it on return.

## 7. Opacity and transparency

### 7.1 Controls fade

Pointer activity, keyboard input, focus, pause and movement recover Popout controls.

The hide delay counts from the pointer's last movement, also over the video. A click on a button of the bar does not keep the bar up, and the keyboard then goes on to the video. The bar stays while someone uses it with the keyboard, while the pointer rests on it, and while it carries a line (§15.4). (`PopoutHideTests`.)

### 7.2 Chrome auto-hide

With auto-hide enabled, collapse the idle strip so video fills the window. Reveal it at the top edge. Fade off keeps it visible.

### 7.3 Whole-window opacity

Apply active and idle opacity to the whole Popout. Only the active wash reaches the Source title backdrop. Cap idle at active, and say in Settings which value applies then. A slider on the preset's own value stores no override. ADR-0006 defines the UI and persisted opacity floors. (`OpacityChoiceTests`.)

### 7.4 Click-through

Never set `WS_EX_TRANSPARENT`, transparent hit testing or a transparent WebView (ADR-0006).

## 8. Non-goals

Exclude multiple Popouts, browser-native PiP, default crop, required global hotkeys, cross-platform builds and installer/auto-update. Q-5 covers prohibited media behavior, §7.4 input transparency and §19 telemetry.

## 9. Technical direction

Build for Windows WPF under ADR-0001–0003. Package and SDK versions live in `src/PiPlay/PiPlay.csproj` and `global.json`.

- **REQ-APP-01** — Run one instance per channel/session. A second launch activates it and hands off a supported URL at most once. ADR-0009 defines acknowledgement, timeout and retry.
- **REQ-APP-02** — Exact `--help`, `-h` or `/?` anywhere in the arguments shows native usage and exits successfully before logging, instance election, hand-off, settings, WebView2 or window creation. Otherwise pass the first argument accepted by `YouTubeUrlHelper.TryParse` verbatim. Ignore unsupported arguments.

## 10. Playback and presentation

### 10.1 Normal page mode

Play the real YouTube watch page. Preserve valid `PL...` and `RD...` list IDs in watch URLs and on return. (`YouTubeUrlHelperTests`.)

### 10.4 Standard and Focused

Default to Standard. Focused view replaces the strip with one row over the video: the video title and PiPlay's six window buttons. It adds no playback control and never changes playback. The title follows YouTube's document title, and drops out at page widths of `360 px` or less. At page heights of `90 px` or less (large Windows text in a small Popout) the row lies over YouTube's progress bar until it fades, so only Standard view, Pin and Close stay, and part of that bar is free. Selecting it as the default disables only the Settings switch **Hide the top bar**. The hide delay stays available because it also times the Focused view's buttons. (`SettingsWindowAppearanceTests`.) See the [Focused overlay policy](YouTube_Compliance.md#allowed-surface).

The view that was asked for and the view that is shown are two facts, because YouTube's page decides whether the Focused view opens. (`PopoutViewState`, `PopoutViewTests`.)

- **Shown** rules everything that names the view: the button with its tooltip and its name for screen readers, the card in the Source, and whether the bar is there. The button only asks. It turns when the page has opened the view.
- **Asked** is kept for the next page in this Popout, and only there. The next video tries again by itself. Pressing the button or opening a profile replaces it. It is never saved (§17).
- A loaded page has five seconds to open the Focused view, or to bring it back after it was lost. The bar is there meanwhile. After that a line says that the view does not work, with **Try again** (§15.4). On a page without a video it says at once that the page has no Focused view. A page whose load does not end counts as loaded after 15 seconds.
- While a page loads, the names stay as they are, and the bar stands in for the buttons that went with the page before.
- The page must first take the script that moves the window by its video, because the Focused view has no bar to drag. If drag fails or the overlay loses a button, restore Standard, withdraw any late overlay and offer a retry. The Source card, accessible names and visible controls must agree whichever answer arrives first.
- Opening is one script and withdrawing is one script, and the browser runs them in the order they were sent. So a late answer never leaves buttons in the page beside the bar.
- What has just come up in place of the button takes no mouse click for `600 ms`. The second click of a double click would otherwise press it. (`PopoutViewTests`, `YouTubeDomBehaviorTests`.)

## 11. Runtime coordination

One WPF dispatcher owns window state. Guard launch, return, navigation and page calls by generation or single-flight. Stop timers on close/navigation.

| Operation | Timing |
|---|---|
| Popout DOM sync / Source suppression / page script deadline | `250 ms` / `1 s` / `5 s` |
| Focused view opens or comes back / PiPlay asks the page whether it is there | `5 s` / every `1 s` |
| Popout's browser or page is overdue / a line that passes by itself | `15 s` / `10 s` |
| Bring video back asks the Popout's page a last time, for at most | `2 s` |
| Pipe connect / connected client payload | `2 s` each |
| UI dispatch / sender acknowledgement | `2.5 s` / `3.5 s`, with at least `0.5 s` margin |
| Request hand-over / reply hand-back until sender closes | `1 s` each |

## 12. Component contracts

### 12.1 MainWindow / Source Window

Owns browsing, navigation, profiles, launch/return, placeholder and shared Settings. Delegate URL parsing, page scripts and settings writes.

### 12.2 PlayerWindow / Popout Player

Owns Popout playback, view, chrome, Pin, Fade, appearance, placement, state polling, the line about what does not work and the close report. It alone tells the two page bridges when a page has loaded and when one is left.

### 12.3 WebViewEnvironmentService

Owns the shared browser environment, data folder and missing-runtime recovery.

### 12.4 YouTubeUrlHelper

Normalize supported video, share, Shorts, embed, watch and playlist URLs. Return a non-blocking reason for malformed list IDs.

### 12.5 YouTubeDomBridge and host protocols

Keep normal-page JavaScript in `YouTubeDomBridge`. Create injected elements with DOM calls. YouTube enforces Trusted Types, so assigning an HTML string throws. (`YouTubeDomBehaviorTests`.) Enforce the [host-action boundary](YouTube_Compliance.md#host-action-boundary) for Focused and drag requests.

### 12.6 SettingsService

Sanitize and persist schema `5` atomically (§26.4).

- If `theme` is absent, seed it from `pinAccent`, `fadeIdleDelayMs`, `constantWindowOpacity`, `idleWindowOpacity` and `stripAutoHide`. Missing `stripAutoHide` defaults to true. Drop legacy and unknown keys on save.
- Upgrading schema `3`/`4` clears `StripAutoHide = false`. Disabling auto-hide again on schema `5` persists.
- Quarantine corrupt `settings.json` with a timestamp. Delete it 30 days after that. (`SettingsServiceTests`.)
- Replace the file only while it holds what PiPlay last read or wrote. A version that somebody put there or edited while PiPlay runs stays, and PiPlay writes nothing until that version is gone. A session with only defaults to offer never writes: one that could not read the file at the start, and one that found no file, as soon as one turns up. Only a confirmed **Reset app state** replaces them all. Once a file appears, even a locked one, a session that started without one and has yet to save cannot write defaults.
- PiPlay sessions sharing a folder take an exclusive `settings.json.lock` during recovery or a save. Windows removes it on close. An ordinary save writes, flushes and closes `settings.json.pending` before renaming it over `settings.json.tmp` in one step. Until then the last complete recovery copy stays intact. Startup never loads the pending file. (`SettingsServiceTests`.)
- A profile change or Reset advances `profileRevision` only on commit. Ordinary saves carry it unchanged. Older files start at zero. If another recovery copy appears during a session, replace it only with a newer accepted profile revision, with a matching live file or on confirmed Reset. This also protects a reset that left no profiles.
- Before a profile change, refresh the recovery copy from the last accepted file. Stage the proposed edit or reset separately in `settings.json.pending`. Immediately before that swap move any unfinished save from `settings.json.tmp` to `settings.json.previous`. On restart restore that save only if the pending file still exists. The swap consumes it, so an old profile cannot return after a successful reset. (`SettingsServiceTests`, `SettingsFileTests`.)
- A file that PiPlay could not start with, an empty one too, is nobody's version. If that happens while PiPlay runs, move it aside as at the start and write what PiPlay still has. If it cannot be moved, that is a failed write. A file that is spoiled or gone can also be one that another program is just putting there, so wait until it has stayed that way for `400 ms`. (`SettingsServiceTests`, `SettingsFileTests`.)
- Two gaps remain. What another program puts in place between PiPlay's last comparison and the end of its swap, about a millisecond, can be lost, and neither program notices. And a program that empties the file or takes it away and needs longer than those `400 ms` for the new one can find PiPlay's there.
- A kill or a power cut in the middle of a swap leaves no `settings.json`. A save that another program kept from its swap leaves an old or a damaged one. The new one lies whole beside it as `settings.json.tmp`. Put that one in place at the next start if `settings.json` is missing or damaged. (`SettingsServiceTests`, `SettingsFileTests`.)
- At start, allow two seconds for retries and move at most one damaged file aside. If another damaged file takes its place or the file remains unreadable, ask: cancel the start, try again, or continue on defaults. If another version appears, explain at the next change why saving stopped and how to resume. Warn once per distinct file until a save succeeds. A file that arrives locked after a missing start gets a warning even before its contents are readable. (`SettingsServiceTests`, `SettingsFileTests`.)
- Try a write for half a second. When it fails, say so. A profile that was saved, updated, edited or deleted, and a reset, then stay as they were. What **Done** accepted stays in use and is written with the next save, at the latest on close, if the file can be written then. Pin, Auto, the active profile and window places do the same without a message, and wait only once while writes keep failing. (`ProfileGuardTests`, `SettingsFileTests`, `SettingsDialogTransactionTests`.)
- Only **Done** keeps what was tried in Settings. A privacy action also closes it, and undoes the preview. (`SettingsDialogTransactionTests`.)

## 13. Video Popout lifecycle

### 13.1 Preconditions

Require a ready browser, a supported video or playlist, and no existing Popout, launch, return, clear or shutdown.

A profile's page has five seconds after loading to show its video. If it does not, the page stays open, and one line above it says why nothing popped out. The line goes with **Dismiss**, another page or a Popout. (`ProfilePlaybackTests`.)

### 13.2 Launch

Capture the Source state and target. Use the captured time only if it belongs to the target (§14); otherwise start at the time in the address, or at the beginning. Mute the Source's browser as a whole until the Popout closes or the launch fails, because YouTube can start a paused video again and undo a mute of the video itself. For a video, also require acknowledged mute and pause, and ask the page again for about a second before failing. Show the placeholder and open the Popout with the shared environment. If the video comes up paused although it played in the Source, start it once, unless any of it has played already: then the pause is the user's. On a playlist-only page, start the first rendered playable item at zero, ignoring any miniplayer timestamp. (`PopoutTargetResolverTests`, `ReturnPositionTests`, `RuntimeFailurePolicyTests`, `MainWindowClearDataTests`.)

### 13.3 Source Placeholder

Hide the WebView and disable Source navigation and URL commands. The card in its place shows the video title, once known, and the Popout's view and Pin. It follows tracks, view and Pin as they change. Keep **Bring video back**, **Show Popout**, **Save as profile** (**Edit profile** for a saved page), the profile panel and Auto-off available. Prompt for return before opening a browse-only profile. (`SourceCardTests`.)

### 13.4 Race gate

Recheck clear, shutdown and Source-core identity after each launch await and before creating the Popout. If overtaken, roll back through §13.5 without a prompt or further Source page calls. (`MainWindowLifecycleTests`, `MainWindowClearDataTests`.)

### 13.5 Failure

Hide the placeholder, restore Source and recover captured playback where possible. Report a concise error and suppress repeated failures. (`ConsecutiveFailureGate`.) While the launch runs, the button says **Popping out...**. (`SourcePlaybackTests`.)

## 14. Return and close

A position belongs to the video that YouTube's player has loaded. YouTube changes its address first and plays the video before for up to about half a second, so ask the player for its video ID and ignore a time that belongs to another. A URL can identify a page by itself. To take the Source time and rate, require the player's ID to agree. Only on YouTube Music can two different IDs name one song. Observe the same address and player ID in the same document at least ten seconds apart. A return can reuse only a pair established at launch. A missing player ID never qualifies. While YouTube is still starting a video, its player tells where it will begin, and no other place may be set: YouTube would undo it, or the video would hang. When the Popout moves to another video, a Short included, forget the time and the pause; keep volume, mute and rate. A video that was opened there, or picked in the Source just before the pop-out, counts as playing until its player says otherwise. A Source page that has no player yet counts as paused. (`ReturnPositionTests`, `PopoutTargetResolverTests`, `SourcePlaybackTests`, `YouTubeDomBehaviorTests`.)

On a live stream the place is the one that YouTube's player tells, and so is the `t` in an address. The video element counts from the start of its own page, so for a stream older than about 13 hours the two differ by hours, and by another amount in every page. To go to a place, move the element by the distance on the player's clock. It reaches an hour past the furthest place its page has been. Beyond that, after a long Popout or when YouTube has begun the page at the start of the stream, ask the player, as YouTube's own bar does. A stream also runs on while its page stands still, and the page does not notice: YouTube cuts every jump at the end that the page knows of. There the page learns the new end, so go there first and then to the place. A write that was cut has not arrived. A jump can land up to five seconds early, at the start of a piece of the stream. A stream that cannot be rewound has no place: name none in the address and write none. One that stands in its very first second opens at the live picture, because an address leaves out second zero. During an ad the player tells the stream's place, but its word on rewinding is about the ad, so carry the place. YouTube ignores a `t` on a stream that cannot be rewound, and a wait drops the time once the stream itself has played for a second without a place. After an ad a stream can go on further ahead than it stood; that jump is nobody's pick. (Measured on four streams, 2026-12-22; `SourcePlaybackTests`, `YouTubeDomBehaviorTests`.)

Prefer live Popout state to launch fallback. A null timestamp is unknown and zero is valid. Navigate for a different video, a new playlist/Mix or a known change of position within the same queue. Keep the last known index only while both video and playlist IDs match. When either position is unknown, compare IDs alone. Otherwise set the time and the rate, each if it is known.

Returned time, rate and pause go through one path. Look at the page, then write in a second script. That script asks again before it writes: this was the last look, the document, address and video are the same, no ad shows, YouTube has started the video, nobody has picked anything, and the video has done nothing but play since. While the page cannot take the values, they wait, and PiPlay looks again four times a second. Stop waiting after ten minutes. Never retime a player that does not name its video. For sound and Play, recheck the document, address, player and user choices. A timer reading the same document during the same wait must not cancel Play.

Verify each requested change on the intended player. An incomplete reply cannot confirm a write, even when only speed was requested. Read the time and rate back independently. Accept normal progress past the target. If YouTube restores the old value, try again, up to three attempts in all. Preserve a different jump, even between the two steps of a live seek. When both players are paused, preserve even a one-second change. A stream waiting at its old edge can take the speed first. A paused stream may need another seek at that edge to learn the new one.

A return that opens another page starts to wait when the page begins, because YouTube can play the video seconds before all of the page has loaded. Its address names the second, and YouTube starts the video there, so PiPlay writes no time. Only second zero, which the address leaves out, can still need a write. If the video already played from the start, let it continue. The rate follows once the video has started. A video that was paused in the Popout is paused then, once. If it stands still with a picture, or the same page has stood still since the pop-out, also in an ad, the page does not start it by itself. Then there is nothing left to pause, and whoever plays it wants it to play. Volume and mute follow when the page has loaded, and PiPlay plays a video that has not started by itself until then. A page that does not take the sound gets it with a later look.

What someone does last counts. Drop everything when the page leaves the video, or when someone opens an address that names a time. Otherwise drop only what they have picked. A time: with YouTube's seek bar, its LIVE button or its keys, with a link that names a time, or by any jump that neither an ad nor playing on explains, such as a line of the transcript. A rate: in YouTube's menu or with its keys, whatever the keyboard writes on them, or by any change after the start that PiPlay did not make. Volume and mute: with YouTube's buttons or keys. Play and pause: with a press on the picture or the play button, with K or Space. Keys count by their place on the keyboard, not by what they write. Keys and buttons that do nothing of the kind where they are pressed leave everything waiting, such as Home outside the player, an arrow in a menu, a right click on the seek bar, or the full screen button. A double click on the picture counts as a press on it. During an ad only a link that names a time and the sound count. A reload is no choice, and neither is opening the same address again without a time. An address with a time that is opened before the returned page has begun replaces only the time. The page listens for these presses from the pop-out on, and a new page from its first moment, until nothing waits any more. A key that reaches the hidden page meanwhile does not count. A new Popout opens at the time that waits, unless the page has no player just then; if the Popout does not open, everything goes on waiting. (`LateSeekTests`, `ReturnedPickTests`, `SourcePlaybackTests`, `YouTubeDomBehaviorTests`.)

Restore play state, volume/mute and rate where YouTube permits. When the time or the rate could not be set, the page did not load, or the return failed in another way, one line above the page says so and names the time (§13.1). (`SourcePlaybackTests`.) Restore Source placement and Pin and arm Auto de-duplication before asynchronous replay. (`ReturnPolicyTests`.)

## 15. WebView and navigation

### 15.2 Navigation and new windows

Source and Popout allow YouTube plus the supported Google sign-in/account hosts. Unrelated HTTP(S) targets open externally or are blocked by surface policy. The allowlist is a navigation guardrail, not a malicious-page security boundary. (`NavigationPolicy`, `NavigationPolicyTests`.)

### 15.3 Navigation failure

Failure keeps a safe URL and exposes retry behavior. (`MainWindow.xaml.cs`.) For the Popout see §15.4.

### 15.4 Runtime failure

Missing or failed WebView2 exposes install/retry recovery. (`WebViewEnvironmentService`, `RuntimeFailurePolicyTests`.) A failed start says what to do about a folder PiPlay may not write to, browser data in use and a full drive; the exception's own text goes to the log. (`BrowserFailurePolicyTests`.) A WebView2 process failure after startup is routed to the same recovery panel with Retry, and Source commands are disabled until it recovers; only browser- and render-process exits count (the rest recover inside WebView2), and Retry rebuilds the browser after a browser-process exit or reloads after a render-process exit. Retry returns to the page the Source was on when it failed (the live core's address after a render exit, else the last address the Source reported — never the address box, nor a fresh core's `Source`, which is `about:blank`). (`MainWindow.xaml.cs`, `BrowserFailurePolicy`, `BrowserFailurePolicyTests`, `BrowserRecoveryTests`.)

When the Popout cannot do what it was asked, one line under its bar says so in plain words. The bar stays with the line, and screen readers read it out. **Bring video back** works in every case, and waits at most two seconds for a page that does not answer. (`PopoutTroubleTests`, `PopoutViewTests`.)

| What happened | The line | Its button |
|---|---|---|
| The browser does not start, or not within 15 seconds | The Popout could not start its browser. Bring the video back and pop it out again. | **Bring video back** |
| YouTube has not answered for 15 seconds | YouTube is taking long to answer. | **Reload** |
| The page did not load | This page did not load. Check your connection. | **Reload** |
| YouTube sent the first page to an address outside YouTube | YouTube sent this page to your browser. | **Bring video back** |
| The page crashed. The first time PiPlay loads it again | The page stopped working. PiPlay loaded it again. | none, passes |
| The page crashed again | The page stopped working. | **Reload** |
| The page hangs | The page does not respond. | **Bring video back** |
| The Focused view did not open, or went away for good | The Focused view does not work right now. | **Try again**, passes |
| The Focused view was asked for on a page without a video | This page has no Focused view. | none, passes |
| Windows cannot open a link that someone pressed | PiPlay cannot open this link. | none, passes |

There is one line at a time: a hang first, then what else is wrong with the page, then the view. A line about a page goes when another page loads, and the one about a hang also when the page answers again. One that passes goes after ten seconds. After a reload the video starts where the address says. A navigation that made way for a newer one has not failed. YouTube's own error pages speak for themselves. A browser-process exit closes the Popout, and the Source's recovery panel tells it.

An unhandled dispatcher exception is logged and recovered from behind at most one message box at a time; a repeat of the same fault signature (exception type plus throw site) within `10 s` of the last dialog is logged only. Out-of-memory, stack-overflow, access-violation, and SEH faults are logged, get one dialog, and are then left to terminate the process rather than marked handled. A fault raised once shutdown has started is logged without a dialog and does not block the exit. (`DispatcherFaultPolicy`, `App`, `RuntimeFailurePolicyTests`.)

## 16. Window behavior

### 16.1 Size and DPI

Keep `UseLayoutRounding=False` and `AllowsTransparency=False` on top-level windows. Draw the lines between their parts with `SharpBorder`. It covers whole pixels at every display scale, also when a window comes to a screen with another one. (`ThemeDensityTests`.)

### 16.2 Dragging

Use the `38 DIP` Popout strip or a trusted primary mouse/pen drag on passive video pixels. Preserve clicks below `SystemParameters.MinimumHorizontalDragDistance` / `MinimumVerticalDragDistance`. Exclude controls, ads, menus, captions, timelines, links and overlays. Send no coordinates. (`PlayerSurfaceDragProtocol`.)

### 16.3 Resizing and borderless framing

Use a `12 DIP` native resize band with `96 DIP` diagonal reach along the edges. With the strip collapsed in Focused or Standard auto-hide, reserve a `6 DIP` inset on all sides and use `#000000`. Use the [theme edge rule](Theme_Preset_Differences.md#accent-and-persistence). Maximize Source to the monitor work area.

### 16.4 Multi-monitor behavior

Require `PerMonitorV2`. Restore the saved monitor if available, otherwise clamp to the visible work area. Reapply placement once across a DPI change to preserve pixel size.

For a saved Source or Popout placement, use Manual startup and set `FancyZones_MovedOnOpening` before the first show to prevent a move to the active display. Without a saved placement, leave the property unset. Zone snapping and “last known zone” still apply. (`WindowPlacementRestoreTests`.)

### 16.5 Expand

Expand the Popout to exactly its monitor, including the taskbar, without a window region, frame overhang or work-area clip. Pre-compensate `WM_GETMINMAXINFO` for the window manager's primary-monitor translation. Apply ADR-0008's rounded region only while floating. (`PlacementMath.FullMonitorMaximize`.)

## 17. Profiles and appearance ownership

- Store name, URL and optional presentation, accent, Popout Pin and placement. Matching profile overrides win. Unset values inherit.
- A Popout belongs to the profile it was opened for: the matching active profile at launch, the profile opened into it, or one saved from it with its window and pin. A rename keeps that; **No profile** changes nothing. When the Popout closes or changes hands, each value goes back to where it came from: what the default window or Pin supplied returns to them, and a place a profile supplied returns to that profile while it has its own window. Editing, deleting or saving over the profile meanwhile never turns its values into the defaults. The Popout's Pin button never changes a profile's Pin. (`ProfileServiceTests`, `PopoutWindowOwnerTests`.)
- Opening a profile in an open Popout resolves Pin and place as a launch does. The Popout moves only to a profile's own window, or from one back to the default window.
- The profile button names the active profile and opens a panel: one row per profile, then **No profile**. One highlight follows the arrow keys, Home, End, typed letters and the pointer, and moving it opens nothing. Enter or a click opens the row, also the active one. F2 or the pencil edits without opening. Escape closes. A UI Automation selection opens nothing. (`ProfilePanelTests`, `ProfileHeaderTests`.)
- The star follows the open page (the Popout's when open) through in-page navigation. A saved page fills it and it edits that profile; another savable page saves; anything else disables it with a reason. The button on the Source card does the same, and so does the Popout's star in its top bar and in Focused view, which stays enabled. A page becoming saved or not never brings up faded Focused controls. (`ProfileHeaderTests`, `PopoutStripTests`, `YouTubeDomBehaviorTests`.)
- Apply the active profile's accent. Navigate Source to its edited address when no Popout is open. Deselect the profile to restore global settings.
- **Save as profile** suggests a short name and, of the curated accents other than the app's, the first that the fewest profiles have. With an open Popout, **Remember this Popout's window and pin** (checked) stores both; unchecked or without one, a new profile leaves both unset and a replaced one keeps its own. Replacing keeps the old view, and the old color unless one was picked. No save takes the view from the Popout: only **Edit profile** gives a profile one. (`PopoutViewTests`.) **Update instead**, offered when the active profile holds another page, changes only its page. (`ProfileDialogsTests`, `ProfileDialogFlowTests`.)
- **Edit profile** holds name, address, color, and what happens on pop out: View, Pin and Window, each naming its global default. A window of its own starts from the stored place, else the open Popout, else the default window. **Delete...** asks first. The accent previews only while editing the active profile.
- Validate URLs, tolerate broken values and confirm duplicate names before replacing. Any YouTube page except Home can be saved. (`ProfileServiceTests`, `ProfileAccentServiceTests`.)

## 18. Logging

Rotate near `1,000,000` bytes (§19). Queue `4096` entries. Batch at `64 * 1024` characters and retain failed writes up to `512 * 1024` characters. Never log cookies, authorization headers, credential-bearing URLs, secrets or unsanitized search text. (`LoggingServiceTests`.)

## 19. Security and privacy

No telemetry, analytics, crash upload, or credential collection (`PrivacyService`, `Log`). Under the ADR-0007 data root:

| Data | Location | Contents |
|---|---|---|
| App state | `settings.json` | Schema `5` |
| Diagnostics | `logs\piplay.log` | plus one `.1` backup |
| Browser profile | `WebView2UserData\` | cookies, cache, permissions, YouTube/Google session; shared by Source and Popout |

**Reset app state** replaces app settings with defaults, removes stale settings quarantines, and does not touch browser data or logs. **Clear browser data** is separate and confirmed: closes the Popout, `ClearBrowsingDataAsync(AllProfile)`, single-flight through a `30 s` UI timeout. It is refused, and disabled in an open Settings dialog, while a Popout launch or return is in flight. The underlying browser clear determines when the session is actually gone; until it ends only Clear itself stays unavailable, and Pop out, Auto, Source commands, and Settings reopen after the UI timeout. (`PrivacyService`, `MainWindow.xaml.cs`, `PrivacyServiceTests`, `MainWindowClearDataTests`.)

## 20. Accessibility and usability

- Give icon-only controls keyboard focus and accessible names. Name Pin and Pop out video for the next action.
- Mark the control with the keyboard by a frame that changes by 3:1 or more, beside a border that shows a state. A held control gets a little smaller, by mouse, Space and Enter, and its label stays as readable. (`FocusMarkTests`, `PressLookTests`.)
- Start Settings on its tab, a question on **Cancel**, a message on **OK** and a profile dialog in the name. Tab goes down the body to the footer, then to the close button. (`DialogKeyboardTests`.)
- After a dialog, or work that switched a button off, the keyboard is back on that button, or on the one beside it when that stays off. (`DialogKeyboardTests`, `KeyboardPlaceTests`.)
- One press of Enter or Space is one click. Release the pressed appearance on loss of capture or focus. Never deliver a second click on key release. A key that is still held does nothing in the dialog it opened, nor behind the one it closed. (`DialogKeyboardTests`.)
- A typed color takes effect once it is whole. Until then the last one stays in force, and **Done** and **Save** work. One line names a real mistake. A field that is left, and Enter in one that is not finished, shows the color in force again and says that nothing changed. (`AccentEntryTests`, `AccentLeaveTests`.)
- While Source commands are available, focus the URL with `Ctrl+L` (Control only, excluding `AltGr+L`), `Alt+D` or unmodified `F6`. In `UrlBox`, `Escape` leaves the box and shows the address of the open page again, or nothing on Home.
- Require 3:1 for glyphs, focus marks and edges that show a state, and 4.5:1 for text, on every surface the accent tints. This holds for any accent at every intensity, also on hovered and checked controls. A field or button at rest needs no such edge. Its fill or the faint line around it must show its shape from intensity 50 up, on the title bar from 55 up. (`AccentIntensityTests`.) Require 4.5:1 for small accent text and for accent/destructive button labels on their state fills, disabled included.
- Keep the smallest windows free of cut-off or overlapping controls at a display scale of 100 to 250%.
- Limitation: Windows' text size does not reach the text of PiPlay's own windows, because WPF does not apply it. Only the display scale makes that text larger. YouTube's pages and the Focused view's buttons, which are part of the page, do follow it.

## 21. Packaging and release

Exact-source Stable requires a clean tree, committed `VERSION` and `BUILD_NUMBER`, and `PIPLAY_STABLE_ROOT` or `-DeployRoot`. Fetch before tests. Require origin's main tip or an ancestor already bearing its matching Stable tag. Run optional `-SignScript` before hashing. Verify manifest hashes and source identity. See [Stable acceptance](../README.md#stable-acceptance).

## 22. Quality gates

### 22.1 Automated contract coverage

Run the [local gate](../README.md#local-gate). `ReleaseScriptPolicyTests` exercises `scripts/Test-PublishLock.ps1`, `scripts/Test-DeploySwap.ps1` and `scripts/Test-PublishMetadata.ps1`. On an interactive desktop the placement tests can briefly paint a black window even at zero opacity.

### 22.2 Deployed UI smoke

Use `scripts/Test-UiSmoke.ps1` on the deployed executable with an interactive desktop and WebView2. It isolates data, foregrounds the HWND, rejects blank/uniform per-monitor-DPI captures and checks `PopOutButton`, `UrlBox`, `CloseButton`, `ProfilesButton` and `SettingsButton`.

Then it pops a video out, switches to Focused and back, and brings the video back. It fails if the Focused view shows no buttons or this run logs `could not authorize the current document`. What earlier runs left in a reused data root does not count. If YouTube itself does not answer, it reports this part as not tested. The [desktop probe](../tests/PiPlay.DesktopProbe/README.md) tries the Focused view and every failure of the Popout on live YouTube before a release build exists; it is a review aid.

### 22.3 End-user acceptance

On verified Stable, pop out a playing video and listen for duplicate audio through launch and return/close (Q-1). Repeat with a playlist or Mix when available. Record unavailable account, ad and profile states as not run.

## 23. Deferred scope

Alternate main-window layouts, chrome-only/video-opaque transparency, curve-following outer borders and shadows, tray mode, optional global hotkeys and import/export.

## 24. Unresolved work

- **Q-1 audio.** A plain-video Popout and return passed live listening on deployed Stable. Listen through ads, autoplay-next, SPA rerenders and `start_radio=1`. Visual smoke cannot detect brief overlap.
- **Start placement (§16.4).** Verify the opt-out on deployed Stable, including a saved maximized start and a live Popout opened from Source. Repeat about ten starts with the cursor on another display and “Move newly created windows to the current active monitor” off. The undocumented property covers FancyZones only. [FancyZones settings](https://learn.microsoft.com/windows/powertoys/fancyzones#settings)
  - On five displays before the opt-out, Source moved to the cursor's display after first show (3/4 starts on 0.16.2, 4/7 on 0.16.1, 43–58 ms on traced failures). Closing saved the moved position. Test-host Popouts moved in 24/195 unmarked starts, including 9/50 in alternating trials against 0/50 marked.
- **Expand/Restore.** Check a live Popout on that desktop. `Popout_shaped_window_expands_to_exactly_its_monitor_without_a_work_area_clip` intermittently restored one display left or right. All 20 later trials passed, including 11 with the FancyZones marker. The cause is open.
- **Navigation.** `NavigationPolicy.IsAllowed` permits top-level `about:`, `data:` and `blob:` on both surfaces. No product need is recorded for top-level `data:`.

## 26. Implementation constraints

### 26.3 Video selector

In `YouTubeDomBridge`, try `#movie_player video.html5-main-video`, then `video.html5-main-video`, then `video`. On a `/shorts/` page try `#shorts-player video.html5-main-video` before these, because YouTube also keeps a hidden `#movie_player` there.

Reads also ask the player around that video for its video ID, and during an ad for the video's own time: an ad plays in the same element, on its own clock. Without an answer the ID or time is unknown; the rate during an ad always is. (`YouTubeDomBehaviorTests`.)

### 26.4 Atomic settings save

Flush a temporary file, then `File.Replace` an existing destination or `File.Move` to a new one. Never `File.Copy` onto live settings. (`SettingsService.AtomicWrite`.)
