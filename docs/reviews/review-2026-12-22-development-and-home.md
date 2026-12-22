# PiPlay development and home-use review

22 December 2026 · Engineering review of [`9c49a34`](https://github.com/espensev/PiPlay/commit/9c49a34bbd7689c78cd8db4b8eb1998ee4c12978) and [Stable 0.16.3 build 47](https://github.com/espensev/PiPlay/releases/tag/stable-v0.16.3-b47)

**Keep the simpler Popout. Protect saved profiles and playback position before promoting the redesign.** A user should be able to leave a video playing on another display, switch profiles, and return to the right moment without changing how the next video opens. Two small tests below found ways PiPlay can break that promise even when the normal path works.

This review recommends an order of work. [Issue #92](https://github.com/espensev/PiPlay/issues/92) tracks the redesign and open decisions. The [specification](../PiPlay_Product_Engineering_Spec.md), [architecture decisions](../DECISIONS.md) and [page-script policy](../YouTube_Compliance.md) remain authoritative. The [UI review](review-2026-11-29-ui-profiles-customization.md) holds the detailed findings.

## Recommended order

1. Fix the startup overwrite independently. It also affects build 47, so it can ship as a small correction if the redesign takes longer.
2. Fix stale playback state on a change of video. Test ad sampling and the playlist exception separately so either can be corrected without changing the other.
3. Continue Profiles and the Source Window in parallel with those fixes. Integrate in dependency order and repeat the two regression cases on the combined build.
4. Check actual Popout behavior before changing the default view. Keep placement, distribution and optional tooling as separate changes so a failure has a clear cause.

## What is actually in use

| Evidence | What it establishes |
|---|---|
| Home installation | The Start menu shortcut and the command launcher both resolve to the configured Stable executable. From a clean checkout of `stable-v0.16.3-b47` at `9fd05cc`, [Verify-StableDeploy.ps1](../../scripts/Verify-StableDeploy.ps1) matched the marker, versions, tag, sizes and hashes of all 20 listed artifacts. No live settings, logs or browser data were needed. |
| Distribution | The latest published GitHub Release listed one uploaded Stable ZIP for build 47. The old missing-download report in [#43](https://github.com/espensev/PiPlay/issues/43) is historical for this snapshot. The ZIP was not downloaded or independently verified here. Repeatable publication and recovery remain separate questions in [#44](https://github.com/espensev/PiPlay/issues/44) and [#45](https://github.com/espensev/PiPlay/issues/45). |
| Development | The same version and build numbers remain on the reviewed commit. The [unreleased changes](../CHANGELOG.md) include the Focused repair, shared controls, lighter Popout, Settings redesign and Shorts selector fix. [Windows CI passed on this commit](https://github.com/espensev/PiPlay/actions/runs/50981825007). Use the commit and manifest to tell the two copies apart. |
| Work in progress at review | The profile panel and ownership changes, the Source Window built on them, and the hidden-desktop probe were separate worktrees. Recheck their merged descendants before starting another implementation. The probe is a development aid. |

## 1. Protect a valid profile file when startup cannot read it

**Reproduced on both the reviewed code and a hash-checked copy of the Stable assemblies.** With one saved profile and Auto on, the unlocked control retained both. In two locked trials on each version, the file was still byte-for-byte intact after unlocking. Closing the unshown Source Window then left zero profiles, Auto off and no quarantined copy. This demonstrates a loss path in a controlled fixture. It gives no estimate of how often a home installation encounters it.

To reproduce in a WPF test, give every case a new temporary `PIPLAY_DATA_ROOT`. Use the suite's STA thread and avoid showing the window or starting WebView2.

1. Save one valid profile and Auto on. Reload to confirm the seed and retain the original bytes.
2. Hold `settings.json` open with `FileShare.None`. Call `new SettingsService().Load()` and pass the result to `new MainWindow(bootSettings)`, as [startup](../../src/PiPlay/App.xaml.cs) does.
3. Release the handle. Check the file before closing, call `Close()`, then reload through a fresh service. Run the same sequence without a lock as a control.

[SettingsService.Load](../../src/PiPlay/Services/SettingsService.cs) treats a read failure like malformed JSON. The lock prevents quarantine too. [MainWindow_Closing](../../src/PiPlay/MainWindow.xaml.cs) later saves the defaults. Atomic replacement makes that overwrite complete. It cannot tell whether the defaults were intended.

**First change.** Distinguish first use, valid load, confirmed invalid content and temporarily unreadable state. Carry the outcome across the startup handoff. The window owns a different service instance, so a flag on the loader alone will be lost. Allow temporary defaults for browsing, explain why saving is unavailable, and offer Retry. Block automatic writes, including placement, profile changes and shutdown, until recovery. Preserve the original if quarantine fails. Keep explicit reset separate.

**Done when** closing without retry preserves the original bytes, Retry restores the profile and Auto, and a later deliberate edit persists. Cover missing files, malformed JSON and failed quarantine separately in [SettingsServiceTests](../../tests/PiPlay.Tests/SettingsServiceTests.cs) and a window lifecycle test. Force a failed edit, overwrite, delete, **Done** and **Reset app state** too. Report failure, preserve the previous state and prove that shutdown cannot silently commit a rejected edit. A pending appearance preview should never be committed as a side effect of **Clear browser data**.

## 2. Keep a return position attached to its video

**Reproduced in the WPF return path at `9c49a34`.** Seed Source with video A. Apply a paused sample of A at 73 seconds and 1.5×. Call `TrackReturnIdentity` for B, then close the Popout before a new sample. Feed the close report to `ApplyReturnActionAsync`. The pending URL for B contained `t=73s` for a Short, an ordinary watch page and a watch page with a playlist. The report still carried A's rate. With A unchanged, the expected action was a seek. This exercises real window code with simulated page events. Live timing and audible playback remain untested.

[PlayerWindow](../../src/PiPlay/PlayerWindow.xaml.cs) can update the video and list IDs while retaining the previous sample. Its periodic read accepts watch pages only. **Bring video back** requests a final sample, while an ordinary close can use the cached report. The [Shorts fix in #94](https://github.com/espensev/PiPlay/pull/94) chooses the correct player on a Shorts page. It does not cover this change of identity inside an open Popout.

- Bind one sample to the video, list context and navigation that produced it. Invalidate stale media fields immediately on a confirmed change. Keep window placement and Pin independent. Reject late results from A. A changed address with the same media identity should keep valid state.
- Extend [ProfilePlaybackTests](../../tests/PiPlay.Tests/Ui/ProfilePlaybackTests.cs) with A → B → close, A → B → late A, B at zero, and B with no readable sample. Repeat with **Bring video back**. B gets its own position or an unknown position, never A's. Preserve valid playlist or Mix identity. Queue index is still unspecified.
- Check manual launch in the opposite direction. A page can advance between the first read and target resolution. If the captured document and the resolved video disagree, resample or abandon that launch. Keep the playlist-only start at zero.

### Two nearby risks to test separately

**Ads.** [YouTubeDomBridge](../../src/PiPlay/Services/YouTubeDomBridge.cs) guards time and speed writes, but the read can still supply an ad's clock. Report content, ad or unknown with the sample. Accept a position only from confirmed content for the same identity. Preserve a genuine zero. Never seek or change speed during an ad or when the player cannot be identified. Keep the documented skipped seek initially. Consider one delayed resume only after a same-video check, with a deadline and cancellation on user action, navigation, close or failure. Never interfere with ad delivery.

**Playlist miniplayer.** Suppression returns the same false result for no video, refusal and timeout. [PopoutLaunchPolicy](../../src/PiPlay/Services/PopoutLaunchPolicy.cs) allows a playlist-only exception. Distinguish confirmed quiet, confirmed absence and unknown. Only a playlist-only page may proceed on confirmed absence. On unknown, keep Source usable and offer retry. Exercise a late completion after rollback, including [#40](https://github.com/espensev/PiPlay/issues/40), before claiming that duplicate audio is solved.

### Where the code should live

Keep WPF and WebView2. The recent failures concern which state survives a transition. Keep page observations in the bridge, decide whether a sample still belongs to the target in a small testable policy beside [ReturnPolicy](../../src/PiPlay/Services/ReturnPolicy.cs), and let the windows carry out that decision. Use the same rule on a timer tick, a final capture and ordinary close. For settings, return a load outcome to the caller and use one write path that can refuse unsafe saves. These changes can be tested without replacing either window.

## 3. Finish the redesign around the way people use it

Keep one native Popout and a real YouTube page. PiPlay earns its screen space through placement, Pin, focus, profile recall and a dependable return. YouTube already supplies playback, captions, quality and ad controls. Keep the three themes, three Settings tabs, accent controls and hide-delay choices. Defer new layouts, thumbnails, automatic reopening and manual sorting until switching and recovery are dependable.

**Integrate Profiles first, then the Source Window against the actual merged result.** In the reviewed worktrees the Source branch contained an earlier profile revision. Reconcile the specification, changelog, smoke selectors and UI review tool together. Recheck these interactions on the combined result.

| User action | Expected result |
|---|---|
| Browse profiles with arrows, typing, the wheel or assistive technology | Highlight changes without navigation. Enter or a click opens once. F2 edits in place. Escape returns focus. Holding Enter must not trigger a second action. |
| Open A with its own window, move it, unpin for tonight, switch to an inherited B, then open an unrelated video | A remembers its placement. Its saved Pin changes only through an explicit profile edit or save. B and the unrelated video keep their defaults. Repeat with A renamed, replaced or deleted while open. Source Pin stays independent. |
| Save, edit or update while the Popout changes track | The star follows the page that will be saved. An update of the address alone keeps the saved window. Align the panel, tooltip, README and specification on the proposed rule allowing supported YouTube pages except Home. A savable search or channel page need not be playable. |
| Type in the address box while YouTube advances | Preserve the draft. Escape restores the current address. The Source Placeholder identifies the playing item, its view and Pin, and offers **Show Popout** and **Bring video back**. Explain a failed profile launch where the user can see it. |
| Preview two themes, return to the first and cancel | Keep the first theme's adjustments during the visit. Cancel and window close restore the opening appearance on both windows and disk. **Done** persists only after a successful write. |

### Recommendations for the open choices in #92

- **Keep Standard as the initial view for now.** Preserve existing choices. Reconsider Focused after smoke can prove that the overlay actually appears on a live watch page and that a failed injection leaves a usable strip. A selected toggle alone proves only the request. Keep the hide delay available because it also times Focused buttons.
- **Keep the hidden-desktop probe as an optional test tool.** Document its build needs and use a fresh Default data root. Run the relevant scenarios before review and again after integration. Its muted browser and synthetic messages cannot prove audible handoff, real pointer routing or other programs' window placement.
- **Keep profile Pin deliberate and placement adaptive.** A temporary unpin should not change tomorrow's preference. On save, decide who supplied each value before writing it back. Test ownership independently of whichever row happens to be selected.
- **Check accessibility before further visual tuning.** Test tab roles and selected states with a screen reader. In the smallest Popout with large text, preserve access to YouTube's timeline and PiPlay's View, Pin and Close. Verify keyboard recovery after a dialog and after Fade.

## 4. Prove the result at home

The installed build is a reference point for comparison. A clean manifest establishes identity. It cannot demonstrate what a moving page, a second display or a loudspeaker does. Use disposable settings and keep account data, raw logs and screenshots out of the repository.

| Check | Evidence worth keeping |
|---|---|
| Deployed smoke | Use the [Stable procedure](../../README.md#stable-acceptance) and the script from the matching commit. The five current controls include `ProfilesCombo`. The panel changes this to `ProfilesButton`. Extend [Test-UiSmoke.ps1](../../scripts/Test-UiSmoke.ps1) to open one Popout, prove Standard → Focused → Standard, return and check that Source responds. Record unavailable network or consent as untested. |
| Listening | With a playing video, try both return routes. Repeat with a Short, playlist miniplayer, autoplay-next and Mix when available. Listen through the transition for overlap and unexpected silence. Confirm pause, mute, time and rate belong to the returned video. Record unavailable ads and account states separately. |
| Placement | Save Source and Popout on different displays. Start about ten times with the pointer elsewhere. Include maximized Source, mixed scaling, Expand/Restore and a missing saved display. Record the window manager setting, display at first show, settled display and placement after reopen. If a move occurs, trace who moved it before adding another reposition timer. |
| Recovery | In an isolated development session, exercise renderer failure, browser exit and Retry with a Popout open. Confirm one usable Source, no stranded placeholder and no duplicate playback. Keep destructive privacy tests confined to disposable data. |

**Before a future promotion**, run [local CI](../../scripts/Test-LocalCI.ps1) and the Windows PR check on the combined change. Commit fresh version and build stamps, project fields, script defaults and release notes together. Build 47's tag already belongs to `9fd05cc`. Keep deployment and any relocation separate. If the install moves, verify the deploy root, shortcut, command launcher and portable data as one unit. Never use a second empty profile as evidence of a successful migration.

Two changes to [Publish-Stable.ps1](../../scripts/Publish-Stable.ps1) merit independent tests. Recheck the expected tag after fetching so a remote collision fails before the swap. Refuse `-SkipTests` for release evidence or mark that run diagnostic and suppress tagging. Test both against a disposable remote and assert that the previous marker survives. [DeploySwap.ps1](../../scripts/DeploySwap.ps1) protects an interrupted replacement, then removes the backup after success. For a later regression, retain the last verified release, check settings compatibility, preserve `PiPlayData` and reverify the restored version. Reinstalling binaries cannot recover an overwritten settings file.

## What to carry forward

- A healthy Source screenshot once coexisted with a broken Focused overlay. Assert the visible result of a command and the fallback when it fails.
- The hidden watch player on a Shorts page fooled a valid selector. Build fixtures with both players present and assert which one changed. Test a switch between two good samples as well as the samples themselves.
- The earlier placement fix could start on the correct monitor and still finish on the wrong one. Measure the settled window and what was saved on close.
- Replacing a test can quietly remove a guarantee. Make the old failure happen, check that the new test catches it, and keep that assertion when refactoring. Attach the smallest reproducer and the evidence still missing to the relevant change.

**Review limits.** The normal local gate stopped when `dotnet --info` could not query Windows services. A separate serial Release build passed. The Debug suite passed 1,421 of 1,427 tests. All six failures were in `SingleInstanceHandoffTests`, with pipe access denials, unreachable results or timeouts. Recheck those on a normal Windows runner before attributing them to the app. The two focused reproductions above used temporary fixtures outside the product tree. No deployed UI smoke, live YouTube session, listening, screen-reader or physical display test was performed for this review. No release or change to the installation follows from this document.
