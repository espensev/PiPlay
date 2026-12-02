# Review — the 0.16.0 to 0.16.2 releases (PRs #73–#78)

**Date:** 2026-12-02
**Surface:** `ad0ed56..c716590` on `main` — PRs #73 to #78: the earlier review report (#73), the 0.16.0, 0.16.1 and 0.16.2 release stamps (#74, #76, #78), the pinned-header fix (#75) and the placement-restore fix (#77). 13 files, 830 insertions, 47 deletions.
**Spec source:** `docs/PiPlay_Product_Engineering_Spec.md` §16.4, `docs/CHANGELOG.md`, the descriptions of PRs #75, #77 and #78
**Standards sources:** `CLAUDE.md`, `docs/AGENTS.md`
**Verdict:** FAIL for #77 and the 0.16.2 release that carries it. #73 to #76 pass with one Low note.

The 0.16.2 fix does not do what its changelog line says on the desktop it was written for, and the cause written into the spec and the code comments is contradicted by measurement. Nothing is worse than in 0.16.1: the added code is harmless. The deployed Stable copy is intact and matches `main`.

PRs #56 to #72 were reviewed in `docs/reviews/review-2026-11-29-ui-profiles-customization.md` §11 and are not re-audited here.

"Measured" numbers below were taken on 2026-12-02 on the five-display desktop the work was done on (all displays at 150 %; the primary is 5120 × 2160 with a display of the same size to its left and a narrower one to its right). Positions are physical pixels, the unit PiPlay stores. They are review evidence, not release evidence.

## 1. Findings at a glance

| ID | Sev | Axis | Finding | Primary evidence |
|---|---|---|---|---|
| H-1 | High | Regression, spec | The 0.16.2 build is still moved off its saved display at start; the changelog says it is not | `docs/CHANGELOG.md:7`, `src/PiPlay/App.xaml.cs:118-121`, §5.1 |
| M-1 | Medium | Spec, standards | The cause recorded in the spec and comments ("Windows resolves a never-shown window's position against the user's display") is contradicted by measurement | `docs/PiPlay_Product_Engineering_Spec.md:171`, §5.1 |
| M-2 | Medium | Regression | The new test checks an order of calls the app does not use, and nothing checks the app's own call | `tests/PiPlay.Tests/Ui/WindowPlacementRestoreTests.cs:98-100`, §5.3 |
| L-1 | Low | Regression | The Popout takes the same start path and was neither covered nor tested | `src/PiPlay/PlayerWindow.xaml.cs:227`, `src/PiPlay/MainWindow.xaml.cs:2188` |
| L-2 | Low | Regression | The maximized branches of the new `Reassert` have no test and were not reached in any observed start | `src/PiPlay/Services/WindowPlacementService.cs:113-121`, `:128` |
| L-3 | Low | Regression (older than #75) | Switching Pin on does not re-pick the header step, so the address box can be clipped below its minimum until the next resize | `src/PiPlay/MainWindow.xaml.cs:850-874`, §5.4 |
| L-4 | Low | Standards | The new test's window is not invisible, although its comment says so | `tests/PiPlay.Tests/Ui/WindowPlacementRestoreTests.cs:16-17`, `:92` |
| L-5 | Low | Release | The tag `stable-v0.16.2-b46` exists only locally; the two tags before it are on origin | `scripts/Publish-Stable.ps1:141` |
| L-6 | Low | Housekeeping | A finished release lane and its branch are still registered | `git worktree list` |

Found outside the surface (§3): one test that has not run since #71, and the status of the flaky maximize test the earlier review left open.

## 2. Findings

### 2.1 High

**H-1 — The 0.16.2 build is still moved off its saved display at start.** [regression, spec]

`docs/CHANGELOG.md:7` says: "PiPlay opens on the display it was closed on, even when you are working on another display as it starts." The changelog ships with the product (`docs/AGENTS.md:9`).

Evidence: the published 0.16.2 build (its `PiPlay.dll` hash equals the deployed Stable copy's) was started four times as an isolated instance with a saved Source Window placement on the primary display and the cursor on the left display. It was first seen at the saved position all four times, and in three of them it was then moved to the left display, to x = −4437. In the traced start the move came 58 ms after the window was first seen (§5.1, runs 2, 3, 5, 8). The 0.16.1 build, which has no fix, was moved in four of seven starts. These samples are too small to compare the two rates; they show that the fixed build is still moved.

Why the fix cannot act: `App.xaml.cs:118-121` re-applies the placement on the same turn as `Show()`. At that moment the window is already at the saved position, so the call changes nothing (8 of 8 in §5.2). The move arrives afterwards.

Impact: on this desktop the 0.16.2 build was moved to the display under the cursor in 3 of 4 starts made from another display (0.16.1: 4 of 7; the real window class in a test host: 2 of 8), and the moved position is then saved on close (`MainWindow.xaml.cs:2727`; "saved on close" in §5.1), so the saved display is overwritten. Only the window position is affected; no data is lost and 0.16.2 is no worse than 0.16.1.

Recommendation: treat the symptom as open. The choices are in §8, questions 1 to 3.

### 2.2 Medium

**M-1 — The recorded cause is contradicted by measurement.** [spec, standards]

The spec now states as fact: "Windows resolves a position given to a never-shown window against the display the user is on at the first show, not the saved display" (`docs/PiPlay_Product_Engineering_Spec.md:171`). The same sentence is the stated reason in `WindowPlacementService.cs:90-96`, `App.xaml.cs:119-120`, `MainWindow.xaml.cs:159-161` and `:206-211`, and in the test's summary (`WindowPlacementRestoreTests.cs:10-17`). `CLAUDE.md:3` asks that behavior claims stay tied to source and tests.

Three claims, at three strengths:

1. **That mechanism is not what happens (measured directly).** The 0.16.1 build has no re-assert and starts with `CenterScreen`. With the user on another display it was first seen at the saved position in 7 of 7 starts and stayed there in 3. Three of those starts carried a launch hint for a third display, as a taskbar launch from that display would; the window never went there.
2. **The move comes later and from outside the first show (measured directly).** In every traced start that was moved, the window was first seen at the saved position and moved 43 to 58 ms later, always to the display under the cursor.
3. **The mover is very likely PowerToys FancyZones (forensic, no control run).** FancyZones is running on this desktop with "Move newly created windows to the current active monitor" switched on, and PiPlay is not in its exclusion list. Microsoft documents the option as moving a newly created window to the active monitor (<https://learn.microsoft.com/windows/powertoys/fancyzones#settings>). The window property `FancyZones_MovedOnOpening` was present on 4 of 4 moved windows whose properties were read and on 0 of 3 that held (§5.1). Test windows show the same: in the app's order and with no re-assert, the marker was present on every moved window and absent on every one that stayed (§5.2). The control run, the same starts with the option off, changes the owner's own settings and was not made (§8, question 1).

One detail in PR #77 points the same way: it reports x = −4437 as "exactly 682 − 5120", but 682 − 5120 is −4438. A position that is off by one pixel fits a tool that converts through the 150 % scale; it does not fit Windows adding a display origin.

Impact: the wrong cause steers later work. The earlier report already explains the flaky maximize test with it (`docs/reviews/review-2026-11-29-ui-profiles-customization.md:443`, §3 here), and #77 left the Popout out (L-1).

Recommendation: correct the sentence in §16.4 and the five comments once question 1 is answered. Until then they should not be read as established.

**M-2 — The new test checks an order the app does not use, and nothing checks the app's own call.** [regression]

`WindowPlacementRestoreTests.cs:98-100` shows the window, pumps the dispatcher to idle, then re-asserts and reads the rectangle at once. The app re-asserts on the same turn as `Show()`, with no pump (`App.xaml.cs:118-121`). The test's comment says it starts the window "the way the app starts it" (`:16`, `:90-91`).

The pump is what makes the test pass. In the test's order the outside move can land during the pump, and the re-assert then undoes it: in 3 of 8 runs the FancyZones marker was set and the window still ended on the saved position. In the app's order 2 of 8 windows were moved after the re-assert (§5.2). The PR's "24 of 24" came from this test. How its "0 of 16 as shipped" figure was measured is not recorded, and this review did not reproduce that rate: with no re-assert 7 of 8 windows held (§5.2), and the test passed 5 of 10 runs with the re-assert removed (§5.3).

Mutation checks in a detached lane (§5.3):

- With `Reassert` turned into a no-op the test failed 5 of 10 runs. It is a probabilistic guard, and only on a desktop where something moves new windows. On the single-display CI runner it passes with or without the fix, as PR #77 and `:50-51` say.
- With the `App.xaml.cs:121` call removed, the whole suite passed. The line that makes the fix part of the product is not guarded.
- With the `Manual` start location removed (`MainWindow.xaml.cs:163`), the test failed every time. That part is guarded.

The test also asserts immediately and never looks again, so it cannot see a move that arrives after the re-assert, which is the case that occurs in the app.

Recommendation: whatever is decided for H-1, a test for it has to follow the app's order and look at the window after the dispatcher has gone idle.

### 2.3 Low

**L-1 — The Popout takes the same start path and was not covered.** [regression] `PlayerWindow.xaml.cs:227` restores the Popout's placement before its first show and `MainWindow.xaml.cs:2188` shows it, with no re-assert. If the cause in the spec were right, the Popout would need the same fix; under the cause measured here it is equally exposed. A Popout-shaped test window carried the FancyZones marker in 11 of 20 runs (§3). No live Popout was opened in this review.

**L-2 — The maximized branches of `Reassert` are untested and were not reached.** [regression] `WindowPlacementService.cs:113-121` and `:128` restore a maximized window, move it and maximize it again. No test covers them, and in every observed start the window was not maximized when `Reassert` ran. A start with a saved maximized placement was not run (§7).

**L-3 — Switching Pin on does not re-pick the header step.** [regression; older than #75, which changed the same lines] `PinToggle_CheckedChanged` calls `ApplyTopmost`, which shows the "• Pinned" hint (`MainWindow.xaml.cs:850-874`, `:885-888`), but the header step is only re-picked on a resize or a theme change (`:736`, `:1743`). Measured at the narrowest width of the full and compact steps, on all three themes and both channels (12 cases): after pinning with no resize the step is unchanged, the hint costs 52.7 DIP and the header is 51.7 to 52.4 DIP short. In the one case that was laid out (Sharp Dark, Stable, 966 DIP) the address box's slot fell from 152.3 to 99.6 DIP and the box was clipped to 87.6 DIP, below its 140 DIP minimum (§5.4). It corrects itself at the next resize. The 0.16.0 changelog says the address box "never shrinks below a readable width" (`docs/CHANGELOG.md:21`). The #75 test lays the header out again after pinning (`tests/PiPlay.Tests/Ui/WpfRuntimeTests.cs:1339`), so it does not cover this. The fix on the resize path itself is correct.

**L-4 — The new test's window is not invisible.** [standards] The summary says the window is "shown invisible: opacity 0, no activation, no taskbar button" (`WindowPlacementRestoreTests.cs:16-17`). Measured: while it was shown, 5 of 5 sampled screen points inside its rectangle were black, and `ShowInTaskbar` was true; nothing at `:92` sets it, unlike `WpfRuntimeTests.cs:1662`. Each gate run on a desktop shows a black 1241 × 881 rectangle on the primary display and a taskbar button for a moment.

**L-5 — The 0.16.2 tag is not on origin.** [release] `git ls-remote --tags origin 'stable-v0.16*'` lists `stable-v0.16.0-b44` and `stable-v0.16.1-b45` only; `stable-v0.16.2-b46` exists locally at `c716590`. `Publish-Stable.ps1:141` creates the tag locally and no script pushes it, and `Verify-StableDeploy.ps1` checks the local tag, so it reports "tagged". No written rule requires the push; this is a break from the two releases before it. Not pushed by this review.

**L-6 — A finished release lane is still registered.** [housekeeping] The lane `release-0.16.1-20261130` on the machine's worktree shelf still holds the branch `snd-desk/release-0.16.1` at `407c83e`. It is clean, its remote branch is deleted and its head is an ancestor of `main`. Left in place by this review.

## 3. Found outside the surface

These do not carry the verdict.

- **A test that has not run since #71.** `tests/PiPlay.Tests/Ui/ToggleStateChangeTests.cs:169`, `Popout_fade_toggle_acts_on_IsChecked_changes`, has no `[Fact]`. Commit `b50095b` put a new test and a helper between the attribute and this method. Every build of the test project prints warning xUnit1013 for it, and neither the local gate nor CI looks at warnings (PR #75 raised the same gap for compiler warnings). With the attribute restored in a detached lane the test passes and the suite counts 1,289 instead of 1,288. It is the guard for the Popout's Fade toggle from finding M-1 of the earlier review.
- **The flaky maximize test is still unexplained.** The earlier review left open that `Popout_shaped_window_expands_to_exactly_its_monitor_without_a_work_area_clip` (`tests/PiPlay.Tests/Ui/WpfRuntimeTests.cs:680`) sometimes restored one display to the side (that report, §11.2). Here it passed 20 of 20 runs, and its window carried the FancyZones marker in 11 of them. The window is within FancyZones' reach; the cause of the failure is not shown.

## 4. What holds

- **The deployed Stable copy is intact and current.** `Verify-StableDeploy.ps1` reports RELEASE VERIFIED for v0.16.2 b46 at `c716590`: all 20 artifacts re-hash clean, the executable's versions match the manifest, the manifest's commit is `HEAD`, and the working tree is clean.
- **The stamps are consistent** in all three release PRs: `VERSION`, `BUILD_NUMBER`, the four version properties in `src/PiPlay/PiPlay.csproj` and the two defaults in `scripts/Build-PiPlay.ps1`.
- **`main` equals `origin/main`**, and all six PRs merged with the required check green.
- **The gate passes at `HEAD`:** 1,288 passed, 0 failed, and the Release build has no warnings.
- **#75 is correct on the path it fixed.** The hint is hidden from the narrow step down and is decided before the header is measured (`MainWindow.xaml.cs:800`, `:885-888`). The `?.Key` change in `SettingsWindow.xaml.cs` removes a possible null dereference without changing behavior.
- **The code added by #77 is harmless.** `Reassert` uses the same screen coordinates that capture stores, and it changes nothing in an ordinary start because the window is already at the saved position. The `Manual` start location is sound and guarded.

## 5. Evidence

### 5.1 Isolated starts of the published builds

Each start used a throwaway data folder (`PIPLAY_DATA_ROOT`) holding a settings file with a Source Window placement of 1241 × 881 at (682, 1050) on the primary display, and `PIPLAY_CHANNEL=Default`. The build was started through the shell, the window rectangle was read in physical pixels (every 8 ms in the traced runs), the window's properties were listed, and the window was closed with a close request. "Marker" is the window property `FancyZones_MovedOnOpening`. The builds are the release pipeline's published 0.16.1 b45 and 0.16.2 b46 outputs.

| Run | Build | Start | Cursor on | First seen at | Then | Marker | Saved on close |
|---|---|---|---|---|---|---|---|
| 1 | b45 | normal | right display | (682, 1050) | moved to (5803, 1050), right display | not read | (5803, 1050) |
| 2 | b46 | normal | left display | (682, 1050) | moved to (−4437, 1050), left display | not read | (−4437, 1050) |
| 3 | b46 | normal, traced | left display | (682, 1050) | moved to (−4437, 1050) after 58 ms | present | (−4437, 1050) |
| 4 | b45 | minimized requested | left display | (682, 1050) | held | not read | (682, 1050) |
| 5 | b46 | minimized requested | left display | (682, 1050) | moved to (−4437, 1050) | not read | (−4437, 1050) |
| 6 | b45 | normal, traced | left display | (682, 1050) | held | absent | (682, 1050) |
| 7 | b45 | minimized requested, traced | left display | (682, 1050) | moved to (−4437, 1050) after 47 ms | present | (−4437, 1050) |
| 8 | b46 | minimized requested, traced | left display | (682, 1050) | held | absent | (682, 1050) |
| 9 | b45 | normal, traced, launch hint for an upper display | left display | (682, 1050) | moved to (−4437, 1050) after 43 ms | present | (−4437, 1050) |
| 10 | b45 | as run 9 | left display | (682, 1050) | held | absent | (682, 1050) |
| 11 | b45 | as run 9 | left display | (682, 1050) | moved to (−4437, 1050) after 48 ms | present | (−4437, 1050) |

Totals: b45 moved in 4 of 7 starts, b46 in 3 of 4. Every start was first seen at the saved position. In run 3 the cursor was on the left display while the foreground window was on the primary; the window went to the cursor's display. A requested minimized start came up as a normal window in both builds.

FancyZones settings read on this desktop: FancyZones enabled and running; "Move newly created windows to the current active monitor" on; "Move newly created windows to their last known zone" on; PiPlay not in the exclusion list.

### 5.2 The real window class in three orders

Source at `c716590`, built in a detached lane. The real `MainWindow`, a saved placement on the primary display, the cursor on the left display, 8 starts per order. The window was read right after the re-assert and again 700 ms later.

| Order | On the saved position right after the re-assert | Moved 700 ms later | Marker present |
|---|---|---|---|
| The app's: `Show()`, re-assert on the same turn | 8 of 8 | 2 of 8 | 2 of 8 (the two that moved) |
| The test's: `Show()`, pump to idle, re-assert | 8 of 8 | 0 of 8 | 3 of 8 |
| No re-assert | — | 1 of 8 | 1 of 8 (the one that moved) |

### 5.3 Mutation checks on the new test

| Mutation (detached lane only) | Run | Result |
|---|---|---|
| `Reassert` returns at once | `Saved_placement_holds_through_the_first_show`, 10 runs | 5 passed, 5 failed with `window=(-4437, 609) saved=(682, 609)` |
| `App.xaml.cs:121` call removed | whole suite | 1,289 passed, 0 failed (1,288 plus the test restored in §3) |
| `Manual` start location removed (`MainWindow.xaml.cs:163`) | the same test | failed: `Expected: Manual, Actual: CenterScreen` |

### 5.4 Pin switched on at a fixed width

For each theme and channel, the narrowest width at which the unpinned header picks the step; then Pin switched on through the toggle with no layout call after it.

| Theme | Channel | Step | Width (DIP) | Header short by (DIP) | A re-pick would choose |
|---|---|---|---|---|---|
| Sharp Dark | Default | Full | 931 | 51.7 | Compact |
| Sharp Dark | Default | Compact | 793 | 52.4 | Narrow |
| Sharp Dark | Stable | Full | 966 | 52.4 | Compact |
| Sharp Dark | Stable | Compact | 829 | 52.1 | Narrow |
| Minimal | Default | Full | 957 | 51.7 | Compact |
| Minimal | Default | Compact | 815 | 52.4 | Narrow |
| Minimal | Stable | Full | 992 | 52.4 | Compact |
| Minimal | Stable | Compact | 851 | 52.1 | Narrow |
| Soft Glass | Default | Full | 1009 | 51.7 | Compact |
| Soft Glass | Default | Compact | 859 | 52.4 | Narrow |
| Soft Glass | Stable | Full | 1044 | 52.4 | Compact |
| Soft Glass | Stable | Compact | 895 | 52.1 | Narrow |

Laid out at 966 DIP (Sharp Dark, Stable): unpinned, the address box's slot is 152.3 DIP and nothing is clipped; pinned with no resize, the slot is 99.6 DIP and the box is clipped to 87.6 DIP.

## 6. Verification

- `pwsh -NoProfile -File .\scripts\Test-LocalCI.ps1` in a detached lane at `c716590` — LOCAL CI: PASS; 1,288 passed, 0 failed, 0 skipped; Release build 0 warnings, 0 errors; the test project prints xUnit1013 once (§3).
- `pwsh -NoProfile -File .\scripts\Verify-StableDeploy.ps1 -DeployRoot $env:PIPLAY_STABLE_ROOT` — RELEASE VERIFIED, exit 0 (§4).
- `git rev-list --left-right --count main...origin/main` — `0 0`.
- `git ls-remote --tags origin 'stable-v0.16*'` — b44 and b45 only (L-5).
- `gh pr view` for #73 to #78 — all merged, `Build and test (Windows)` green on each; no human review on #75 to #78; one automated comment on #77, addressed in `fb45043`.
- `dotnet test tests\PiPlay.Tests\PiPlay.Tests.csproj --filter FullyQualifiedName~WindowPlacementRestoreTests` under the three mutations — §5.3.
- `dotnet test tests\PiPlay.Tests\PiPlay.Tests.csproj --filter FullyQualifiedName~Popout_shaped_window_expands_to_exactly_its_monitor_without_a_work_area_clip`, 20 runs — 20 passed (§3).
- Isolated starts and in-process probes — §5.1, §5.2, §5.4. The probe code lived only in the detached lane and is not committed.

No source file in the repository was changed by this review.

## 7. Coverage notes

- **Read in full:** `src/PiPlay/Services/WindowPlacementService.cs`, `src/PiPlay/Services/PlacementMath.cs`, `tests/PiPlay.Tests/Ui/WindowPlacementRestoreTests.cs`; the changed regions and their callers in `src/PiPlay/App.xaml.cs`, `src/PiPlay/MainWindow.xaml.cs`, `src/PiPlay/SettingsWindow.xaml.cs`, `src/PiPlay/PlayerWindow.xaml.cs` and `tests/PiPlay.Tests/Ui/WpfRuntimeTests.cs`; the changed lines of the spec and the changelog.
- **Checked as diffs only:** `VERSION`, `BUILD_NUMBER`, `src/PiPlay/PiPlay.csproj`, `scripts/Build-PiPlay.ps1` (stamps in #74, #76, #78).
- **Checked mechanically:** the 0.16.0 changelog regrouping in #74, which folded 32 "Unreleased" bullets into ten grouped ones. Of 43 sentences in the old bullets, 42 are carried over word for word. The one that changed dropped "placeholder badge" from a list, and the same release removes that badge. A cosmetic nit: there is no blank line before `## 0.15.1` (`docs/CHANGELOG.md:24-25`).
- **Not re-read:** the 548-line report added by #73, beyond its §11 and the lines cited here.
- **Not re-audited:** PRs #56 to #72.
- **Not run:** a start with a saved maximized placement or a requested maximized start (L-2); a live Popout (L-1); any start with the FancyZones option off (§8, question 1); any other desktop. A single-display or FancyZones-free desktop would show no move at all, with or without #77.
- The isolated starts used the pipeline's published builds, not the deployed copy, so that the deployed folder was left untouched.

## 8. Open questions for the owner

1. **Control run.** Switch off "Move newly created windows to the current active monitor" in PowerToys → FancyZones (or exit PowerToys) and start PiPlay about ten times with the cursor on another display. If the window holds every time, the cause in M-1 is confirmed.
2. **Which should win on a desktop that has that option on: the option, or PiPlay's saved display?**
   - Leave it to FancyZones: PiPlay opens where the user is. Then the 0.16.2 changelog line and the §16.4 sentence need correcting.
   - Exclude PiPlay in FancyZones. The exclusion list is documented for snapping; whether it also stops the move on open was not tested.
   - Have PiPlay put the window back after the move. In the test's order a later re-assert undid the move in 3 of 3 marked runs, but this is a race against another program and needs a test in the app's own order (M-2).
3. **Keep `Reassert`?** As called today it has no observed effect. Keeping it costs about 60 lines and two untested branches (L-2).
4. **Correct the changelog line for 0.16.2 now**, or with the next release?
5. **Push `stable-v0.16.2-b46`** to origin (L-5)?
6. **Remove the finished 0.16.1 lane and its branch** (L-6)?
7. **Restore the `[Fact]`** on the orphaned test, and should warnings from the test project fail the gate (§3)?
