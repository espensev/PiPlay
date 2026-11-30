# Review — UI, design, profiles, customization and simplification

**Date:** 2026-11-29 (completed 2026-11-30)
**Surface:** whole repository at `0f5c3b1` (v0.15.1, build 43) — UI, design, profiles, customization, options, cleanup
**Spec source:** `docs/PiPlay_Product_Engineering_Spec.md`, `docs/DECISIONS.md`, `docs/Theme_Preset_Differences.md`, `docs/AGENTS.md`
**Standards sources:** `CLAUDE.md`, `docs/AGENTS.md`
**Verdict:** FAIL as a pre-release gate. One High regression should be fixed before the next Stable promotion. Nothing else blocks; the remaining findings are design, option and cleanup work.

**Remediation (2026-11-30):** done and shipped in 0.16.0 (build 44). Every finding above is addressed except the ones listed in §11.5. What changed, what review of the fixes caught, and what is still open: §11.

Paths are relative to `src/PiPlay/` unless they start with `docs/`, `scripts/`, `tests/` or are `README.md`. "Measured" numbers come from real window objects loaded from the built `PiPlay.dll`; "computed" contrast ratios come from the app's own `ThemeColors` and `ThemeCatalog`. Finding IDs: H (High), M (Medium), L (Low).

## 1. Findings at a glance

| ID | Sev | Area | Finding | Primary evidence |
|---|---|---|---|---|
| H-1 | High | Profiles | Saving or selecting a profile pins the main window | `MainWindow.xaml.cs:976`, `:829`, `:910` |
| M-1 | Medium | Accessibility | 20 toggles do nothing when driven through UI Automation | 20 `Click=` sites |
| M-2 | Medium | Profiles | Selecting a profile silently activates it; an edited URL is never applied | `MainWindow.xaml.cs:907-923`, `:1081-1084` |
| M-3 | Medium | Profiles | Retargeting moves the open Popout; overwriting a profile discards its pin and bounds | `PlayerWindow.xaml.cs:437-445`, `Services/ProfileService.cs:48-52` |
| M-4 | Medium | Popout | Fade off silently disables idle opacity; profile selection re-enables Fade; "In use" looks dead in preview | `PlayerWindow.xaml.cs:1257`, `:437`, `:1372` |
| M-5 | Medium | Reliability | No recovery for a browser failure after startup | no `ProcessFailed` handler |
| M-6 | Medium | Popout | Focused removes the strip, so "Auto-hide top bar" has nothing to act on | `PlayerWindow.xaml.cs:682-687` |
| M-7 | Medium | Source header | Breakpoints ignore density and channel; the Stable URL box collapses to 0–60 DIP | `MainWindow.xaml.cs:27-28` |
| M-8 | Medium | Settings | Appearance overflows by 208–264 DIP; tabs are unbalanced; the Focused default is on the wrong tab | `SettingsWindow.xaml:6`, `:141`, `:277` |
| M-9 | Medium | Settings | Re-clicking the selected theme card discards overrides; the Reset tooltip understates its scope | `SettingsWindow.xaml.cs:240-242`, `SettingsWindow.xaml:160` |
| M-10 | Medium | Contrast | The accent is used as text and glyphs on surfaces it is never checked against | `Theme/ThemeColors.cs:186-213`, `Theme/ControlStyles.xaml:93-116` |
| M-11 | Medium | Accessibility | No visible focus on a checked chip; highlight surfaces at about 1.2:1 | `SettingsWindow.xaml:45-52` |
| M-12 | Medium | Options | 12 corner combinations give 6 outcomes; "Small" means Sharp Dark radii | `Theme/ThemeCatalog.cs:319-337` |
| M-13 | Medium | Options | Accent intensity: every glyph changes by 50, then only the tint deepens and legibility falls | `Theme/ThemeColors.cs:182-183`, `:205-213` |
| M-14 | Medium | Options | Density reaches half the UI and never the Popout strip | `PlayerWindow.xaml:41`, `:67-91` |
| M-15 | Medium | Dialogs | Edit Profile is 722 DIP, validation sits far from the field, Reset is not styled as destructive | `Prompt.cs:321-528` |
| M-16 | Medium | Redundancy | Three actions repeat two to four times while a Popout is open | `MainWindow.xaml:181`, `:248-283`, `PlayerWindow.xaml:67-77` |
| M-17 | Medium | Dead code | Dormant Compact mode: about 920 production lines and 58 tests of unreachable code | `Services/PlaybackModePolicy.cs:75` |
| M-18 | Medium | Settings data | Six legacy mirrors and a triply stored fade delay with no reader | `Theme/ThemeSettingsWriter.cs:41-55` |
| M-19 | Medium | Copy | "Stage" is undefined vocabulary; Save Profile has seven phrasings and two glyphs | `SettingsWindow.xaml:131`, `:292`, `Prompt.cs:243` |
| M-20 | Medium | Scripts | No-argument `Build-PiPlay.ps1` is a release publish that stops every PiPlay and bumps stamps | `scripts/Build-PiPlay.ps1:18`, `:860-863` |

55 Low findings are listed in §3.3.

## 2. Option influence matrix

Impact is 0–5: 5 = impossible to miss, 3 = noticed without an A/B comparison, 1 = visible only in an A/B flip, 0 = no effect.

| Option | Where | What it actually changes | Impact | Verdict |
|---|---|---|---|---|
| Theme preset (Sharp Dark, Minimal, Soft Glass) | Settings → Appearance | Palette, corner radii, control density, popup elevation, window corner, default accent, default fade delay, default opacity | Soft Glass 4–4.5, Minimal 3, Sharp Dark 4 | Keep |
| Accent color (global and per profile) | Settings → Appearance; Edit Profile | Primary button, toolbar glyphs, title tint, sliders, selection, rails, Popout dot | 5 (3 by pixel count inside Settings) | Keep |
| Accent intensity 0–100 | Settings → Appearance | 0→50: glyphs go from neutral to accent, title tint appears. 50→100: title tint deepens only | 2–3 (0→50), 1–2 (50→100) | Simplify (M-13) |
| Corner style (Theme, Square, Small, Round) | Settings → Appearance | Control radii; native corner only on the Settings and Prompt windows (inferred) | 1–2 (Square on Soft Glass 4) | Simplify (M-12) |
| Focused overlay default | Settings → Appearance | Presentation of new Popouts only | 4 | Keep; move to the Popout tab (M-8) |
| Fade delay (Short, Normal, Long) | Settings → Popout & Stage | Wait before the top bar hides while the pointer rests inside the Popout; leaving the window always hides after 0.28 s | 2 (Standard), 4 (Focused) | Keep |
| Opacity "In use" / "When idle" | Settings → Popout & Stage | Whole Popout including the video (Soft Glass rests at 72%); main window: top-bar tint only (3–11/255) | 5 (Popout), 1 (main window) | Keep; disclose (M-4) |
| Auto-hide top bar | Settings → Popout & Stage | Collapses the strip row so the video fills the window; acts only while Fade is on | 4 | Keep |
| Fade toggle (session) | Popout strip | Fades the strip; gates auto-hide and idle opacity; "off" is not persisted | 4 | Keep; fix coupling (M-4) |
| Pin, presentation toggle, Expand | Popout strip | Topmost; Standard ↔ Focused for this Popout; full-monitor expand | 5 / 4 / 5 | Keep |
| Pin | Main window header | Main window topmost | 5 (2 in a still frame) | Keep; remove profile coupling (H-1) |
| Auto | Main window header | Pop out a video automatically when playback starts | 4 | Keep |
| Profile color | Edit Profile | Becomes the app accent while that profile is active | 5 | Keep; say so (M-2) |
| Profile Popout pin, position and size, presentation | Edit Profile | Launch overrides for the Popout | 3 / 3 / 3 | Keep; fix scope (M-3) |
| Profile Fade, profile playback mode | — | Fade has no control that sets it; the mode is dormant | 0 | Delete (M-17, L-27) |
| Density (part of the theme) | Theme | Heights and paddings in the main window header and Settings; never the Popout strip | 2 | Wire it fully or drop it (M-14) |
| Elevation (part of the theme) | Theme | Popup and card shadows: about 1 L\* on the dark chrome; the visible effect is a 12-DIP popup offset | 1 | Drop or leave |

Measured on the renders: Sharp Dark → Minimal changes 98.6% of header pixels but only 5.1% by more than 24/255, so the two are told apart mainly side by side. Accent intensity 50 → 100 changes no header pixel by more than 24/255 and nothing at all inside Settings. Corner style changes 0.6–1.5% of Settings pixels, all on control outlines. An accent change moves 3.6–3.8% of Settings pixels at high magnitude; activating a colored profile recolors 47.5% of the header.

**Options with little or no influence.** Profile Fade and profile playback mode; the letterbox, background and edge reach of the accent dial (at most 12/255 even at 100, and the 1 px edge is shown only while the strip is visible in 4 of 12 theme × corner combinations); the "Small" and "Round" corner chips on some themes; elevation; density on the Popout; the "• Pinned" hint (restates the toggle); 18 removable resource keys (§5); six legacy settings mirrors (M-18).

**Options that earn their keep.** Accent color, themes, opacity, auto-hide, Pin, Auto, Focused presentation, Expand.

## 3. Findings

### 3.1 High

**H-1 — Saving or selecting a profile pins the main window (regression since v0.15.0).**
Axis: regression. Partly working as designed: two tests pin "a profile's pin overrides the main window's pin" (`tests/PiPlay.Tests/Ui/MainWindowLifecycleTests.cs:154`, `tests/PiPlay.Tests/Ui/MainWindowProfileAccentTests.cs:97`).
Evidence:
- `Profile.Topmost` began as a main-window pin override. v0.14.0 (`de6d0d4`) reused it as a Popout launch override (`Services/ProfileService.cs:80-96`). v0.15.0 (`4a0160b`) relabelled it "Popout pin" (`Prompt.cs:372-379`) and changed quick-save from storing the main window's own pin to storing the Popout's: `MainWindow.xaml.cs:976` `profileTopmost = _settings.Player.Topmost;` (default `true`, `Models/AppSettings.cs:49`).
- Activating a profile applies that value to the main window: `MainWindow.xaml.cs:829` `ApplyTopmost((ProfilesCombo.SelectedItem as Profile)?.Topmost ?? _settings.MainWindow.Topmost);` and `:910`. `ApplyTopmost` sets `Topmost`, checks the Pin toggle and shows "• Pinned" (`:629-631`); `CaptureSourceTopmostPreferenceForClose` (`:671-676`) then saves it with the main window's own settings.
- Measured on real window objects: main window unpinned + active profile with `Topmost=true` → `Topmost=True`, Pin checked, hint visible. A profile with `Topmost=false` un-pins a pinned main window.
Impact: click the save-profile star, name the profile — the main window stays always-on-top until manually unpinned, and again after each restart. The editor and the v0.15.0 changelog (`docs/CHANGELOG.md:15`, "captured Popout `Topmost`/`Bounds` on quick-save") call it a Popout pin; neither says the main window is pinned too. Spec §17 scopes a profile's pin to Popout launches ("Popout launches apply matching profile `Topmost`…", `docs/PiPlay_Product_Engineering_Spec.md:179`) and §6.3 says the two Pin values are independent, so the code contradicts both.
Fix (recommended): make the field mean what the editor says. Stop applying a profile's pin to the main window (drop `profile.Topmost ??` at `:829` and `:910`), write `null` instead of the global when a quick-save runs without an open Popout, and update the two tests. Alternative: two fields if a per-profile main-window pin is wanted; that would need spec §17 to say so.

### 3.2 Medium

**M-1 — Toggles do nothing when driven through UI Automation.**
Axis: accessibility (the `Click` wiring dates from the initial commit, `184bb99`). All 20 `ToggleButton`s run their logic from `Click`: `MainWindow.xaml:170`, `:174`; `PlayerWindow.xaml:71`, `:78`, `:82`; `SettingsWindow.xaml:126`, `:130`, `:134`, `:179`, `:191`, `:203`, `:254`, `:258`, `:262`, `:266`, `:277`, `:303`, `:307`, `:311`, `:362`.
Evidence: WPF's `ToggleButtonAutomationPeer.Toggle()` only calls `OnToggle()`, which sets `IsChecked`; `Click` is raised only by `OnClick()`. Observed on an isolated instance: activating the main window's Pin through its Toggle action turned the glyph "on", while the accessible name, the "• Pinned" hint and the saved state did not change, and no settings file was written.
Impact: assistive technology or automation that uses the Toggle pattern gets Pin, Auto, Fade, presentation, every Settings tab, theme card and option chip out of step with the app. Mouse and keyboard are unaffected.
Fix: handle `Checked` and `Unchecked` (which every activation path raises) instead of, or in addition to, `Click`.

**M-2 — Selecting a profile silently activates it, and an edited URL is never applied.**
Axis: spec, usability (judgment on the first half).
Evidence: `ProfilesCombo_SelectionChanged` (`MainWindow.xaml.cs:883-924`) makes the profile active (`:907`), recolors the whole app (`:908`), saves settings (`:909`), applies the pin (`:910`), then retargets an open Popout (`:912-921`) or navigates (`:923`) — and for a playable profile launches a Popout once the page has loaded (`:303-328`), whether or not Auto is on. The only on-screen signals are the tooltip "Saved profiles" (`MainWindow.xaml:91`) and a 4 px color rail. After Edit Profile, `EditProfileButton_Click` ends with `LoadProfilesIntoCombo()` (`MainWindow.xaml.cs:1084`) and no navigation; re-selecting the already-selected item raises no event.
Impact: the dropdown looks like a saved-link list but behaves like an "activate" command. Editing the address of the active profile appears to do nothing.
Fix: say what selecting does in the tooltip and accessible name; after saving an edit to the active profile, navigate to the edited address.

**M-3 — Two documented profile behaviours have surprising side effects.**
Axis: design (judgment); both behaviours are documented and tested. Selecting a profile applies the global saved position when the profile has none of its own, which follows "unset fields inherit" (spec §17) and "An open Popout applies the selected profile's … placement" (`docs/CHANGELOG.md:8`): `RetargetInPlace` (`PlayerWindow.xaml.cs:428-449`) restores `bounds` whenever they are non-null (`:438-445`), and the caller passes `profile.Bounds ?? player.Placement` (`MainWindow.xaml.cs:914-915`). The side effect is that a Popout the user just placed by hand jumps to the last-closed position. Overwriting a profile by quick-save refreshes its pin and bounds with the current values (`Services/ProfileService.cs:33-53`; `docs/CHANGELOG.md:15`; asserted by `tests/PiPlay.Tests/ProfileServiceTests.cs:48`), which discards a pin or position that was set in Edit Profile.
Fix (the owner's call): on retarget, keep the Popout where it is when the profile has no position of its own; on overwrite, keep the existing explicit values unless the user changed them (count `ProfileServiceTests.cs:48`).

**M-4 — Fade and idle opacity are silently coupled.**
Axis: spec §6.2 ("Popout chrome visibility only").
Evidence: `ApplyFadeState` (`PlayerWindow.xaml.cs:1245-1259`) — with Fade off the idle timers stop and `ExitWindowOpacityIdle(); // no idle source while fade is off, so no idle opacity either` (`:1257`). `RetargetInPlace` calls `SetFadeEnabled(fadeEnabled)` (`:437`) with `profile.FadeEnabled ?? Player.FadeEnabled`, which is always `true`, so selecting a profile turns a session's Fade-off back on. During the Settings preview `ApplyWindowOpacityToHwnd` paints `_windowOpacityIdle ? idle : active` (`:1372`), so a Popout sitting idle shows no change while the "In use" slider moves.
Fix: let idle opacity have its own idle source, or say in the UI that it needs Fade; do not re-enable Fade on retarget; preview the active level while that slider is being moved.

**M-5 — No recovery for a browser failure after startup.**
Axis: spec §15.4. `git grep ProcessFailed -- src/PiPlay` returns nothing, so the recovery panel is reachable only from initialization. `TryGetSourceCore()` exists (`MainWindow.xaml.cs:1698`) but 17 direct `Browser.CoreWebView2` reads remain in the file.
Impact: a later WebView2 failure leaves an enabled toolbar whose commands fail through the generic "unexpected problem" dialog.
Fix: subscribe `CoreWebView2.ProcessFailed` and route it to `ShowRuntimeError`.

**M-6 — Focused presentation removes the strip.**
`ApplyFocusedSurfaceActive` sets `ChromeStrip.Visibility = Collapsed` (`PlayerWindow.xaml.cs:682-687`). In Focused there is no Fade toggle, "Auto-hide top bar" has nothing to act on, and the Popout & Stage helper "Controls hide 0.28s after the pointer leaves the Popout…" (`SettingsWindow.xaml:299`) describes the strip, not the overlay.
Fix: state it in the copy, or disable the two strip controls while the default is Focused.

**M-7 — Header breakpoints ignore density and channel.**
Axis: spec (layout), regression for the Stable channel. `CompactToolbarThreshold = 980` and `NarrowTitleCollapseThreshold = 840` (`MainWindow.xaml.cs:27-28`) are applied from width alone (`ApplySourceToolbarLayout`, `:566-582`) and assume a 35-DIP "PiPlay" title. The Stable channel's header title is `PiPlay — Stable v0.15.1 (b43)` (165 DIP).

| Channel | Window width | Sharp Dark | Minimal | Soft Glass |
|---|---|---|---|---|
| Default | 1180 | 390 | 364 | 312 |
| Default | 980 | 190 | 164 | 112 |
| Default | 760 | 142 | 120 | 76 |
| Stable | 1180 | 260 | 234 | 182 |
| Stable | 980 | 60 | 34 | 0 (toolbar 6 DIP wider than the window) |
| Stable | 840 | 57 | 35 | 0 |

Values are URL box widths in DIP, measured on real window objects. Below 980 the primary button also loses its text label (`:572`).
Fix: keep "PiPlay" as the header text and the long title for the OS only (an optional small "Stable" tag); decide the collapse from the width actually left for the URL box, or from per-density thresholds; give `UrlBox` a `MinWidth`; consider a short label such as "Pop out" for 840–980.

**M-8 — Settings → Appearance does not fit, and the tabs are unbalanced.**
Axis: design, regression. v0.15.0 (`4a0160b`) shortened the dialog from 520 × 680 to 540 × 620 (`SettingsWindow.xaml:6`) while adding the tab strip and a header row.

| Tab | Sharp Dark | Minimal | Soft Glass |
|---|---|---|---|
| Viewport height | 477 | 471 | 461 |
| Appearance content | 685 | 703 | 725 |
| Below the fold | 208 | 232 | 264 |
| Popout & Stage content | 326 | 334 | 342 |
| Privacy content | 233 | 237 | 249 |

Values in DIP, measured. Hidden until scrolled: the accent intensity slider, all four corner chips and the Focused overlay toggle with its helper text; at Soft Glass even the color picker's preset row is clipped. The scrollbar thumb is `SurfaceHover` on the app background (`Theme/ControlStyles.xaml:327-391`), 4–6 DIP wide. The Focused default sits on Appearance (`SettingsWindow.xaml:277-281`, pinned by `tests/PiPlay.Tests/Ui/XamlInvariantTests.cs:440`) although the Popout tab's tooltip promises "Popout presentation" (`SettingsWindow.xaml:131-132`).
Fix: move the Focused group to the Popout tab, drop the "Appearance" header that repeats the tab label, move the preview hint up to the tab strip, and collapse the reserved 28-DIP warning row. The moves recover about 160 DIP, which still leaves Sharp Dark about 48 DIP over its viewport and Soft Glass about 100; combined with raising `Height` from 620 to about 720 that fits all three presets.

**M-9 — Re-clicking the selected theme card discards overrides; "Reset to preset" understates its scope.**
`ThemePreset_Click` (`SettingsWindow.xaml.cs:222-255`) resets the corner style, the fade delay and the three behaviour overrides to the clicked preset's defaults on every click, including a re-click of the already-selected card (`:240-242`). No document states the rule. `ResetPresetDefaultsButton_Click` (`:292-323`) also restores the preset accent and clears the top-bar auto-hide override, neither of which its tooltip mentions (`SettingsWindow.xaml:160`).
Fix: return early when the clicked card is already selected; correct the tooltip; document the rule.

**M-10 — The accent is used as text and glyphs on surfaces it is never checked against.**
Axis: standards (WCag AA). `EnsureContrast(requested, surfaceHover)` guarantees 3:1 against `SurfaceHover` only (`Theme/ThemeColors.cs:186`); `OnAccent` is chosen against `AccentPrimary` only (`:215`); the toolbar glyph is checked against `SurfaceHover` (`:212-213`) but painted on the title tint.

| Foreground / background | Where | Worst result with shipped accents | Gate |
|---|---|---|---|
| Badge text, accent 11 px on accent-tinted surface | `MainWindow.xaml:257-260` | 3.52 (Steel blue, Soft Glass); Minimal's default accent 3.84; Soft Glass's default accent 4.42 | 4.5 |
| Checked chip and selected combo item, accent 12–13 px | `Theme/ControlStyles.xaml:553-556`, `SettingsWindow.xaml:45-49` | 3.96 (Steel blue, Soft Glass) | 4.5 |
| White label on the red destructive button, 13 px | `Theme/ControlStyles.xaml:114-145` | 3.43 (Sharp Dark and Soft Glass) | 4.5 |
| "• Pinned" hint, accent 12 px on the title tint (left end of the bar) | `MainWindow.xaml:62-64` | 3.11–3.18 at intensity 50; all seven accents 2.35–4.10 at 100 | 4.5 |
| Back / Reload / Home glyphs on the title tint (left end of the bar) | `MainWindow.xaml:38-43`, `:70-75` | 3.1–3.7 for Steel blue, Crimson and Steel at intensity 50; 2.35–2.78 at 100; below 3 for 214 of 384 custom accents at 50 on Sharp Dark and 231 on Minimal | 3.0 |
| Label on a hovered accent button | `Theme/ControlStyles.xaml:93-95` | shipped accents 6.0–10.1; 57% of 384 custom accents below 4.5 on Sharp Dark and Minimal (minimum 3.14 and 2.94); none on Soft Glass | 4.5 |

Fix: pick the hover and pressed label against the hover and pressed fill; check the toolbar glyphs against the tint they sit on (holding the tint at its intensity-50 level is not enough; see the glyph row); derive a text-safe accent (at least 4.5:1) for text; use a dark label on the danger button; add the missing gates to `ThemeCatalogTests`.

**M-11 — Focus and highlight visibility.**
A checked Settings chip shows no keyboard focus: focus and checked both paint `AccentBorder` (`SettingsWindow.xaml:45-52`, `:77-82`). The menu highlight, the combo highlight and the scrollbar thumb are `SurfaceHover` on `SurfaceBase` (1.19–1.47:1; `Theme/ControlStyles.xaml:557-558`, `:697-702`, `:341`). The strip hides on pointer inactivity with no keyboard-focus guard, so a collapsed strip leaves the tab order (`PlayerWindow.xaml.cs:1623-1642`; inferred from source). Settings tabs are exposed as toggle buttons and validation text is not announced (no `LiveSetting` anywhere).
Checked and fine: every icon-only control has an accessible name; Pin and transfer names state the next action (spec §20); the slider and the combo do show keyboard focus; access keys are unique.

**M-12 — Corner chips: 12 combinations, 6 outcomes.**
`RadiiFor` and `DwmCornersFor` (`Theme/ThemeCatalog.cs:319-337`): Soft Glass + Round equals its "Theme" chip in all 12 radii, the window corner and the Popout region; Sharp Dark + Small differs from "Theme" only by the Settings dialog's window corner and a hidden edge line. "Small" applies the Sharp Dark radii, so on Minimal it sharpens 5–12 → 2–4 DIP and on Soft Glass 6–22 → 2–4 DIP and drops the 22-DIP rounded Popout, although its tooltip says "Small, sharp corner rounding" (`SettingsWindow.xaml:262-265`). The window corner itself most likely shows only on the Settings and Prompt windows, because the main window and the Popout keep a window region (inferred; worth one look on screen). Of 14 radius keys, 5 are written but never read, and Button, IconButton and Input radii are equal in every preset.
Fix: drop "Small" (or rename it "Sharp"); delete the write-only keys.

**M-13 — Accent intensity has a narrow effect, misleading copy, and it hurts legibility above 50.**
The dial drives five tokens (`Theme/ThemeColors.cs:172-233`): the title tint, seven toolbar glyphs, the letterbox tint, the background tint and the Popout edge. Glyphs finish changing at 50 (`:183`) and do not change again; the title tint goes from 1.00 to 1.46 to 1.90 contrast against its surface. The letterbox and background tints stay at or below 12/255 even at 100. The tooltip says "0 colors only the main action" (`SettingsWindow.xaml:241`), but sliders, checked toggles and chips, the combo selection, the Popout dot and the profile rails keep the accent at 0. From 50 to 100 the toolbar glyphs lose contrast (M-10).
Fix: snap the slider to steps of 10 and correct the tooltip; consider a three-step control (Off / Default / Strong); consider retiring the letterbox, background and edge reach.

**M-14 — Density is half wired.**
15 of 22 sized groups in the main window header follow `Density*` tokens, inside a fixed 52-DIP row. The Popout strip is hard-coded (38 DIP strip, 30 × 30 buttons; `PlayerWindow.xaml:41`, `:67-91`), so the airy and compact presets look identical there. On Soft Glass the larger controls cost 78 DIP of URL box and push 56 DIP more below the Settings fold.
Fix: size the strip buttons from `DensityIconButtonSize`, or stop presenting density as a theme difference.

**M-15 — Dialogs.**
Edit Profile is 722 DIP tall; its three Popout override rows are 49% of the form and the color picker 43%; two rows read "Use global default". The position row shows only the size, and Reset is enabled when nothing is saved. Validation text appears at the bottom of the form, about 570 DIP from the field, never clears and does not refocus. "Reset app state" — which deletes every saved profile — is confirmed with a normal button (`SettingsWindow.xaml.cs:399`), while deleting one profile is red (`MainWindow.xaml.cs:1092-1093`). Saving from a non-video page opens a modal that says "Enter a supported YouTube URL." although there is no field to type in (`MainWindow.xaml.cs:982`).
Fix: make Reset destructive; put validation next to its field; replace the modal with a disabled button and a reason; reduce the form per §4.

**M-16 — The same actions repeat while a Popout is open.**
With a Popout open the main window offers "Bring video back" twice (header and card), "Show Popout" twice (header and card) and "Save as profile" four times (header star, its menu item, the card, the strip star) — `MainWindow.xaml:181`, `:248-283`, `PlayerWindow.xaml:67`. The strip's Save and Settings duplicate main-window controls. Dropping the two from the strip cuts its button cluster from 210 to 150 DIP and leaves a 124-DIP title slot at the minimum width. Spec §5 lists both among the Popout controls, so removing them is the owner's call.

**M-17 — Dormant Compact mode is about 920 unreachable production lines.**
`const CompactPlayerEnabled = false` (`Services/PlaybackModePolicy.cs:75`) since 2026-06-25. Six files exist solely for it (563 lines): `Services/PlaybackModePolicy.cs`, `Services/PlayerShellBridge.cs`, `Services/PlayerShellProtocol.cs`, `Services/PlayerShellErrorPolicy.cs`, `PlayerShell/player.html`, `PlayerShell/player-shell.js`; 15 more carry Compact-only lines (about 355). Tests: 58 methods, about 850 lines (the lock-in map in §4 counts 59). Nothing else uses the local shell — the Focused overlay has its own bridge — and the error bar can never show. The comment's reason for keeping it ("the shell is the compact timestamp source") is circular.
Fix: delete it with tombstones in spec §10.2, §10.3, §12.3, §12.4 and §23, one ADR and `docs/YouTube_Compliance.md:3`. Git history keeps it.

**M-18 — Six legacy settings mirrors and a triply stored fade delay have no reader.**
`ThemeSettingsWriter.Apply` still writes `PlayerSettings` `FadeIdleDelayMs`, `ConstantWindowOpacity`, `IdleWindowOpacity` and `StripAutoHide` as "legacy mirrors" (`Theme/ThemeSettingsWriter.cs:51-55`); `PinAccent` and `FadeAccent` are only normalised. On a schema-5 file the only reads are the writer's own read-back, `Sanitize` and the seed for a file without a theme block. The fade delay is stored as an integer and a preset key, with legacy millisecond constants and a dialog integer on top; only `theme.fadeDelayPreset` is authoritative. The migration ladder can collapse to one presence-based seed. Removing the mirrors touches 25 test methods, 14 of them migration-only.

**M-19 — Copy.**
"Stage" is not in the product-language table but reaches users in five strings, one of them an accessible name (`SettingsWindow.xaml:131`, `:133`, `:292`; `Prompt.cs:243`, `:383`). Save Profile has seven phrasings and two glyphs: E734 (FavoriteStar) on the toolbar and the strip, E74E (Save) in the menu (`MainWindow.xaml:127` vs `:139`). The window noun appears as "popout" (17 strings), "Popout" (25) and "Popout Player" (4); two accessible names say "Show Popout Player" where the canonical action is "Show Popout" (`MainWindow.xaml:184`, `:277`). §7 has the table.

**M-20 — `Build-PiPlay.ps1` without arguments is a release publish.**
Axis: standards ("a tool without arguments must perform its real default action"). Defaults are `$Stage = "Release"` and `$StopProcessName = "PiPlay"` (`scripts/Build-PiPlay.ps1:18`, `:50`); the Release stage stops every running `PiPlay.exe` (`:860-863`, `:401`) and bumps the stamps unless told not to. `-SkipDeploy` still requires and locks the deploy root before its skip branch (`scripts/Publish-Stable.ps1:62`, `:364`). 12 of 22 build parameters are never passed by any caller (`Help`, `Configuration`, `Framework`, `Runtime`, `SelfContained`, `NoRestore`, `ClearCache`, `PublishRoot`, `PublishLabel`, `NoLatest`, `NoVersionTable`, `NoArchive`). `BUILDINFO.json` is written twice and is byte-identical to `build-info.json`. 19 of 22 script tests are pins on script text. A literal machine path sits in `tests/PiPlay.Tests/ReleaseScriptPolicyTests.cs:153` and `:171`; replace it with an environment-variable or pattern check (owner-confirmed).

### 3.3 Low

| ID | Finding | Evidence |
|---|---|---|
| L-1 | Selecting a playable profile launches a Popout even with Auto off, and silently falls back to navigation-only if the player is not readable within about 2 s (log line only) | `MainWindow.xaml.cs:923`, `:327-348` |
| L-2 | The toolbar star says "Save current page as profile" but saves the Popout's video while a Popout is open | `MainWindow.xaml:127`, `MainWindow.xaml.cs:948-960` |
| L-3 | Overwriting a profile moves it to the end of the list; `ProfileService.Save` has one caller | `Services/ProfileService.cs:99-110` |
| L-4 | Browse-only profiles ignore presentation, pin and bounds, yet quick-save fills those fields | `Services/ProfileService.cs:61-62` |
| L-5 | The position row shows size only; "Capture Popout" uses the bounds taken when the dialog opened | `Prompt.cs:239-244`, `:400-417` |
| L-6 | One of eleven settings writes is checked for failure | `MainWindow.xaml.cs:1013-1019` |
| L-7 | Seven curated profile colors give six distinct profiles, then repeat | `Services/ProfileAccentService.cs:113-120` |
| L-8 | The in-window hide fires between D and 2D after the pointer stops, not at the labelled delay (inferred) | `PlayerWindow.xaml.cs:1320-1325` |
| L-9 | Theme cards show the active opacity ("Glass · 82%") while the Popout rests at the idle one (72%) | `SettingsWindow.xaml:187`, `:199`, `:211` |
| L-10 | Moving a slider back to the preset default still stores an explicit override; idle above active is accepted and then clamped | `SettingsWindow.xaml.cs:382-384` |
| L-11 | Two opacity floors cost about 15 production and 37 test lines; the only visible effect is "45%" shown for a 10–44% value | `Services/WindowOpacityPolicy.cs:25`, `:32` |
| L-12 | A comment says "near-opaque … not heavy see-through" beside 0.82 / 0.72 | `Theme/ThemeCatalog.cs:248-254` |
| L-13 | The live presentation toggle persists nothing and is overridden on retarget | `PlayerWindow.xaml.cs:714-736` |
| L-14 | If Focused fails to activate, the toggle still reads Focused while the window shows Standard | `PlayerWindow.xaml.cs:717-718` |
| L-15 | The Popout title shows about 11 characters at the minimum width, with no tooltip | `PlayerWindow.xaml:59-61` |
| L-16 | The Focused overlay receives only accent, fade, pin and maximized state; its other colors and sizes are hard-coded | `Services/YouTubeDomBridge.cs:457-539` |
| L-17 | The accent dial has three names ("Accent intensity", "Reach", both in tooltips) | `SettingsWindow.xaml:228-242` |
| L-18 | The accent block is 42% of its tab with three entry paths; preset squares have no selected marker | `SettingsWindow.xaml:217-223`, `Controls/AccentColorPicker.xaml:96-113` |
| L-19 | "Readability" is a leftover: the policy only validates hex; "Use default" replaces a bad hex with global cyan but restores the previous color after a bad RGB value | `Theme/AccentReadabilityPolicy.cs:14-24`, `Controls/AccentColorPicker.xaml.cs:66-77` |
| L-20 | A partial hex fires the warning on the first keystroke and disables Done on every tab | `SettingsWindow.xaml:398` |
| L-21 | The swatch shows the stored color although 257–345 of 576 sampled colors are lifted at paint time | `Controls/AccentColorPicker.xaml:87-91` |
| L-22 | The preview hint sits under the "Theme" label and nothing says that closing undoes | `SettingsWindow.xaml:167-170` |
| L-23 | Confirming "Clear browser data" commits a pending appearance preview; a failed save after Done is silent | `MainWindow.xaml.cs:1200-1227` |
| L-24 | Two Settings handlers share 19 statements; the 14-parameter constructor carries a dead `compactMode` | `SettingsWindow.xaml.cs:222-255`, `:292-323` |
| L-25 | The "existing Settings dialog" branch cannot be reached while the dialog is modal | `MainWindow.xaml.cs:1147-1152` |
| L-26 | Below 980 DIP the primary action loses its text label | `MainWindow.xaml.cs:572` |
| L-27 | The 1 px separator before Settings is about 1.1–1.3:1 and invisible at 100% | `MainWindow.xaml:210` |
| L-28 | "Clear active profile" only deselects but reads as destructive above "Delete selected profile" | `MainWindow.xaml:149-151` |
| L-29 | Placeholder title is trimmed at 440 DIP and can stay stale after in-Popout navigation | `MainWindow.xaml:264` |
| L-30 | Launch has no in-flight label; "Returning video..." is hidden below 980 DIP; return failures are log-only | `MainWindow.xaml.cs:2032-2033` |
| L-31 | `AccentAmber` is used once and is never re-themed | `MainWindow.xaml:289` |
| L-32 | The runtime panel's XAML text is overwritten at runtime; a generic failure shows the raw exception message | `MainWindow.xaml:301`, `MainWindow.xaml.cs:266-268` |
| L-33 | Auto can be switched off but not on while a Popout is open | `MainWindow.xaml.cs:870` |
| L-34 | AskConfirm never focuses Cancel; the first Tab likely lands on the confirm button | `Prompt.cs:549-552` |
| L-35 | 38 DIP stay blank under the color picker (the warning row is Hidden, not Collapsed) | `Controls/AccentColorPicker.xaml:115` |
| L-36 | Dialogs mix a fixed footer with inline buttons, 90 with 110 DIP minimum widths, and repeat six label blocks | `Prompt.cs:287-292`, `:462-467`, `:549-554` |
| L-37 | Reset says profiles are cleared but not that it cannot be undone | `Services/PrivacyService.cs:18-22` |
| L-38 | The hue and saturation disc is mouse-only | `Controls/AccentColorPicker.xaml:25-27` |
| L-39 | No pressed state on DarkButton, IconButton, CloseIconButton or PinToggle; three disabled opacities across 11 sites | `Theme/ControlStyles.xaml:57`, `:105`, `:139`, `:185`, `:229`, `:276` |
| L-40 | Hover erases the checked background of a pin toggle | `Theme/ControlStyles.xaml:266-271` |
| L-41 | Button, IconButton and Input radii are equal in every preset; three preset radii fields are read by nothing | `Theme/ThemeCatalog.cs:140`, `:145`, `:150` |
| L-42 | Dead members: `PlayerReturnState.FadeEnabled`, `Player.FadeAccent`, `Player.FadeEnabled` (constant), `ThemePreset.Description`, `FadeDelayOption.DisplayName`, both `ResolveProfileOverride` helpers, `ProfileService.ValidateUrl`, `_suppressPreview` | `Models/PlayerReturnState.cs:43`, `Models/AppSettings.cs:72-73`, `Theme/ThemeCatalog.cs:89-103`, `Services/PopoutPresentationPolicy.cs:59`, `Services/PlaybackModePolicy.cs:124`, `Services/ProfileService.cs:149` |
| L-43 | 124 `ForTests` members in 9 files; three add a runtime path rather than wrapping one | `MainWindow.xaml.cs`, `PlayerWindow.xaml.cs`, `Services/LoggingService.cs:135` |
| L-44 | The same two lifecycle guards are hand-spelled at 16 sites, with two divergences; `OpenExternal` and the accent-brush derivation are duplicated in both windows | `MainWindow.xaml.cs:2052-2053`, `:756`, `:593-605`, `:692-695`; `PlayerWindow.xaml.cs:1698-1704`, `:1238-1241` |
| L-45 | 43 of 48 `REQ-*` citations in source name 11 IDs no document defines; 101 plan references point at deleted plans; 13 `spec N.N` citations name a missing or wrong section | 26, 30 and 13 files |
| L-46 | Stale comments: "off at defaults" probe (it always runs), "32x32" icon button, cyan/purple headers, "Schema 3" on a constant that is 5, a `<Description>` claim that is false | `PlayerWindow.xaml.cs:1521-1528`; `Theme/ControlStyles.xaml:147`; `Theme/Colors.xaml:2-3`; `PiPlay.csproj:50` |
| L-47 | Spec: sections 1, 2, 4, 15.1, 25, 26.1 and 26.2 are gone; §5 and §11 omit the error bar and pipe retry delays; "transfer" is undefined | `docs/PiPlay_Product_Engineering_Spec.md` |
| L-48 | Theme doc: rails are corrected against `SurfaceHover`, not `SurfaceRaised`; the HUD seed is `#040506` at runtime; accent order differs from the catalog | `docs/Theme_Preset_Differences.md:53`, `Theme/Colors.xaml:65` |
| L-49 | `HEAD` carries two fixes after the 0.15.1 stamp with an empty "Unreleased"; `1fa667d` is not described | `docs/CHANGELOG.md:3` |
| L-50 | README says feature branches are `snd-host/...`; the last two were `snd-desk/...` | `README.md:21` |
| L-51 | `docs/assets/monogram-logo` (5 files) is unused and no document references either assets folder | `docs/assets/` |
| L-52 | `Prompt.cs` is the only non-code-behind C# file at the project root | `Prompt.cs` |
| L-53 | The hand-edit opacity unlock is tested on the mirrors, not on the value the window uses | `tests/PiPlay.Tests/SettingsServiceTests.cs:341-348` |
| L-54 | `lastWidth` / `lastHeight` are consulted only while placement is null | `MainWindow.xaml.cs:2199-2205` |
| L-55 | Two October review/plan documents (799 lines, both added 2026-10-19) are packaged into every release archive and pinned by a test whose comment says the spec links to them; nothing does. Their findings are fixed: delete both, the two packaging lines and the two test lines | `scripts/Build-PiPlay.ps1:80-81`, `tests/PiPlay.Tests/ReleaseScriptPolicyTests.cs:248-249` |

Checked and not found: TODO/FIXME/HACK markers, debug or console output, `#if`, commented-out code, an unused style, a control on default WPF chrome, a missing accessible name.

## 4. Simplification plan

Ranked by value over effort. "Tests" is the number of test methods that must change, from the lock-in map in `tests/PiPlay.Tests`.

**A. Fix first — behaviour, no design decision needed**

| # | Change | Addresses | Behaviour change | Tests | Size |
|---|---|---|---|---|---|
| A1 | Make the profile pin Popout-only; quick-save writes `null` without an open Popout | H-1 | The main window keeps its own Pin regardless of profile | 2–3 | ~10 lines |
| A2 | Wire the 20 toggles through `Checked`/`Unchecked` | M-1 | None for mouse and keyboard | UI tests that raise `Click` on toggles | 20 XAML lines |
| A3 | Short header title; collapse from available width or per density; `MinWidth` on the URL box | M-7, L-26 | Header stays usable at every width | 1 (`tests/PiPlay.Tests/Ui/WpfRuntimeTests.cs:1218-1238`) | ~25 lines |
| A4 | Contrast: hover label, glyph-on-tint, text-safe accent, danger label, new gates | M-10 | Accent text and glyphs become readable everywhere | add to `ThemeCatalogTests` | ~30 lines |
| A5 | Give idle opacity its own idle source; stop re-enabling Fade on retarget; preview the active level | M-4 | Fade off no longer disables idle opacity | a few | ~15 lines |
| A6 | Apply an edited URL; retarget only with the profile's own bounds; keep explicit values on overwrite | M-2, M-3 | Edits take effect; Popout stops jumping | 2–3 (incl. `ProfileServiceTests.cs:48`) | ~15 lines |
| A7 | Handle `CoreWebView2.ProcessFailed` | M-5 | A later browser failure shows the recovery panel | 1 | ~15 lines |
| A8 | Settings: move the Focused group to the Popout tab, drop the repeated header, move the hint, collapse the warning row, `Height` ≈ 720 | M-8 | Nothing hidden below the fold | 6 | ~20 lines |
| A9 | Theme card: return early when already selected; fix the Reset tooltip | M-9 | Overrides survive a re-click | 0–1 | ~5 lines |
| A10 | Dialogs: destructive styling for Reset; validation beside its field; disabled save with a reason instead of the modal | M-15 | — | 0 | ~30 lines |

**B. Trim options — cheap, the owner's call**

| # | Change | Addresses | Tests | Size |
|---|---|---|---|---|
| B1 | Drop the "Small" corner chip (or the whole corner override, leaving radii theme-owned) | M-12 | 8 for the chip, 20 with the setting | −30 to −90 lines |
| B2 | Accent intensity: snap to steps of 10 and fix the tooltip; optionally a three-step control | M-13 | 0 for copy, 19 for the three-step control | −40 lines for three-step |
| B3 | Accent picker: drop the RGB boxes, delete `AccentReadabilityPolicy`, make "Use default" restore the last valid color | L-17 to L-21 | 5 (one test file deleted) | about −120 lines |
| B4 | Delete `Profile.FadeEnabled`, `Profile.Mode` and both `ResolveProfileOverride` helpers | §2 | 3–4; spec §17 | about −60 lines |
| B5 | Popout strip: drop Save and Settings | M-16 | 6; spec §5 | about −15 lines |
| B6 | Placeholder card: drop "Save as profile" | M-16 | 3 | about −8 lines |
| B7 | Density: size the strip from the density tokens, or stop treating it as a theme axis | M-14 | 0 to 4 | ±10 lines |

**C. Structure**

| # | Change | Addresses | Tests | Size |
|---|---|---|---|---|
| C1 | Delete the dormant Compact mode with spec tombstones | M-17 | 58–59 (3 files deleted, 28 methods); spec §10.2, §10.3, §12.3, §12.4, §23 | about −920 production lines, −850 test lines |
| C2 | Settings schema: remove the six mirrors, store the fade delay once, one-step migration | M-18 | 25 (14 deleted) | about −80 lines |
| C3 | Remove the 18 unused and alias resource keys | §5 | 9 (about 25 lines) | about −45 lines |
| C4 | Name the two lifecycle predicates; share `OpenExternal` and the accent-brush derivation | L-44 | none | about −40 lines |
| C5 | One shared reseed method in Settings | L-24 | none | about −20 lines |
| C6 | Edit Profile: Name, address, color first; the Popout overrides behind an expander | M-15 | none | net zero, shorter dialog |

C1 to C5 together remove roughly 1,100 production lines with no behaviour change. Merging the six near-identical button templates is not worth it for one owner; leave them.

**D. Docs, tests, scripts**

| # | Change | Addresses | Tests |
|---|---|---|---|
| D1 | Delete the two October documents and their packaging lines | L-55 | 2 lines |
| D2 | Spec §17 (dormant Fade and mode); theme doc fixes; a CHANGELOG entry for `1fa667d`; README branch naming | L-47 to L-50 | none |
| D3 | Replace stale `REQ-*`, plan and spec-section references with current names; refresh the stale comments | L-45, L-46 | none |
| D4 | Relax the 77 `x:Name` pins and the about 10 tests that copy source literals; add tests for the slider wiring, the session-only Fade rule and Done-versus-Close | `tests/PiPlay.Tests/Ui/XamlInvariantTests.cs:105`, `:444`, `:512`, `:546`; `tests/PiPlay.Tests/ThemeCatalogTests.cs:229-238` | — |
| D5 | Scripts: make the no-argument default a plain build; fix `-SkipDeploy`; remove the 12 unused parameters; stop writing `BUILDINFO.json`; replace the machine path in the test | M-20 | a few of the 22 script tests |

## 5. Cleanup list

Safe to delete without any behaviour change.

| Item | Evidence | Note |
|---|---|---|
| Resource keys with no reference anywhere: `AccentCyan`, `AccentCyanLight`, `AccentPurple`, `AccentViolet`, `AccentGreen` brushes and the `AccentCyanLightColor`, `AccentPurpleColor` seeds | `Theme/Colors.xaml:75-79`, `:27-28` | also fix the comments at `Theme/ControlStyles.xaml:4`, `:8` and `Theme/Colors.xaml:36` |
| 11 more keys with no production consumer: `AccentPrimaryLight` and its color, `AccentCyanColor`, `AccentGreenColor`, `AccentVioletColor`, `RadiusMainWindowFrame`, `RadiusPopoutFrame`, `RadiusTitleBar`, `RadiusThumbnail`, `ControlCornerRadius`, `ButtonCornerRadius` | `Theme/Colors.xaml:87`, `:39`, `:26`, `:29-30`, `:108-110`, `:116`, `:124-125` | 1–6 test lines each |
| The `AccentShellTint` brush (its color is live) | `Theme/Colors.xaml:92` | five test references; cheaper to keep |
| `docs/assets/monogram-logo` (5 files) | no reference | keep `app-icon` |
| Two October documents (799 lines) | `scripts/Build-PiPlay.ps1:80-81` | see D1 |
| Redundant `Style` attributes on four menu items; dead default tooltip on `PinToggle` | `MainWindow.xaml:135-156`, `Theme/ControlStyles.xaml:248` | — |
| Write-only members: `ThemePreset.Description`, `FadeDelayOption.DisplayName`, `CornerStyleOptions`, `AccentGate` | `Theme/ThemeCatalog.cs:89-103`, `Theme/AccentReadabilityPolicy.cs:3-7` | — |

## 6. What is working well

- The Settings preview / Done / revert transaction is sound on every traced path: previews never touch persisted state, the 33 ms accent timer stops on all exits, and a revert repaints both windows.
- Every icon-only control has an accessible name, and Pin and transfer names state the next action (spec §20). No control falls back on default WPF chrome. "Pop out video" and "Bring video back" are used correctly throughout.
- Neutral text contrast passes everywhere (primary text 13–18.8:1, secondary 6.3–7.9:1), and the shipped accents pass on their resting fills.
- The three presets are genuinely different (Soft Glass 4.5, Sharp Dark 4, Minimal 3), and the theme-card literals are guarded by tests.
- `PlacementData` is clean and `ActiveProfileName` is kept valid by three helpers and a reconcile on every load and save. Every timer stops on close.
- Every spec number checked is accurate (fade delays, opacity floors, all ten timers, sizes, schema, privacy inventory), and the changelog's 0.15.0 and 0.15.1 bullets trace to their commits.

## 7. Copy table

Only strings that break the product-language rule or are genuinely unclear. 23 user-facing strings are pinned literally by tests; rewording any of them needs the matching test change.

| Current | Where | Proposed | Why |
|---|---|---|---|
| "Popout & Stage" (tab and header); accessible name "Popout and Stage tab" | `SettingsWindow.xaml:131`, `:133`, `:292` | "Popout"; accessible name "Popout tab" | "Stage" is not a defined term |
| "Saved stage: 960 × 540 DIP"; "Popout stage position & size" | `Prompt.cs:243`, `:383` | "Popout size: 960 × 540"; "Popout position and size" | same, and users do not need "DIP" |
| "Save current page as profile" (star); "Save current video or playlist as profile" (strip); "Save as profile" (card); "Save Popout as profile" (accessible name) | `MainWindow.xaml:127`, `:271-273`; `PlayerWindow.xaml:69-70` | "Save as profile" everywhere; tooltip "Save the current video or playlist as a profile" | one action, one name |
| "Show Popout Player" (accessible names) | `MainWindow.xaml:184`, `:277` | "Show Popout" | canonical action |
| "Drag to move popout"; "Close popout (return video)" | `PlayerWindow.xaml:54`, `:92` | "Drag to move the Popout"; "Close Popout (bring video back)" | casing; defined action (`:54` pinned by `tests/PiPlay.Tests/Ui/XamlInvariantTests.cs:590`) |
| "Clear active profile" | `MainWindow.xaml:150` | "Deselect profile" | it only deselects |
| "Bring video back before opening a browsing profile." | `MainWindow.xaml.cs:902` | "Bring the video back before opening a browse-only profile." | "browsing profile" appears nowhere else |
| "PLAYING IN VIDEO POPOUT" above "Playing in Video Popout" | `MainWindow.xaml:259`, `:262` | drop the badge | the same statement twice |
| "Enter a supported YouTube URL." (modal) | `MainWindow.xaml.cs:982` | disabled star with tooltip "Open a video to save a profile" | there is no field to enter it in |
| "Enter a name." vs "Enter a profile name." | `Prompt.cs:502`, `:303` | "Enter a profile name." | consistency |
| "Overwrite profile?" | `MainWindow.xaml.cs:998`, `:1066` | "Replace profile?" for a quick-save over an existing name; "A profile with this name already exists. Replace it?" for a rename | two different situations |
| "Reach" | `SettingsWindow.xaml:236` | drop the row label; keep the heading | three names for one control |
| "0 colors only the main action…" | `SettingsWindow.xaml:241` | "0 keeps the accent on primary actions only; 50 is the default; 100 gives the strongest title-bar tint" | the current text is false |
| "Reset to preset" and its tooltip | `SettingsWindow.xaml:159-161` | "Reset to theme defaults"; tooltip "Resets accent, intensity, corners, hide delay, top-bar auto-hide and opacity to the selected theme's defaults" | the tooltip omits accent and auto-hide |
| "Auto-hide timing"; "Controls hide 0.28s after…" | `SettingsWindow.xaml:297-299` | "Hide delay"; "The top bar hides 0.28 s after the pointer leaves the Popout, or after this delay when the pointer rests inside." | "Controls" and "hide" mean other things elsewhere |
| "In use affects the Source top bar and whole Popout; idle affects only the whole Popout." | `SettingsWindow.xaml:322` | "Applies to the whole Popout, including the video. The idle level needs the Popout's Fade toggle on." | says so |
| "Crisp · 100%", "Quiet · 94%", "Glass · 82%" | `SettingsWindow.xaml:187`, `:199`, `:211` | drop the percentage, or show the resting level | the number is not what the Popout rests at |
| "Fade the top bar when idle; Settings controls whether its row also hides" | `PlayerWindow.xaml:80-81` | tooltip "Stop fading the top bar" when on; name "Fade the top bar" | name the next action (`:80-81` pinned by `tests/PiPlay.Tests/Ui/XamlInvariantTests.cs:578`) |
| "Use default" | `Controls/AccentColorPicker.xaml:125`, `Controls/AccentColorPicker.xaml.cs:66-77` | "Restore previous color" | it should not discard the typed color |

## 8. Verification

- Read-only on the repository: no source, test or script was changed; this file is the only addition.
- `dotnet build src/PiPlay/PiPlay.csproj -c Debug` — 0 warnings, 0 errors — to refresh the binary the measurements load.
- Layout measured on real window objects from the built `PiPlay.dll`, in the Default channel and again with `PIPLAY_CHANNEL=Stable`, at nine widths for each preset.
- Contrast computed by calling the real `ThemeColors.DeriveAccentSet`, `EnsureContrast`, `MixTowardContrast` and `PickReadableForeground`, swept over the seven shipped accents and 384 custom colors; the derivation reproduces the accent seeds in `Theme/Colors.xaml` (one other seed differs at runtime; see L-48).
- 79 off-screen renders of the real windows at 150% (every tab × preset, dialogs, placeholder, Popout strip) and two live captures, reviewed by four visual passes. The renders, the layout tables and the contrast tables come from the UI review tool, which is kept in the repository as `tests/PiPlay.UiReview` (see its README).
- One live check on an isolated instance with its own data root and channel: the UI Automation toggle behaviour of M-1. The instance was closed afterwards.
- Every High and Medium finding was re-checked against the cited lines or reproduced by measurement. Inferred, not observed: the window corner in M-12, the tab-order effect in M-11, the timing in L-8.
- Not run: `scripts/Test-LocalCI.ps1` (no source changed; the owner's gate passed 1,165 tests at this commit), screen readers, other display scales, live playback.

## 9. Coverage notes

- Read fully: all XAML, `Theme/*`, `Models/*`, `Services/SettingsService.cs`, `Services/ProfileService.cs`, `Services/ProfileAccentService.cs`, `Prompt.cs`, `Controls/AccentColorPicker.xaml(.cs)`, `SettingsWindow.xaml.cs`, `App.xaml.cs`, the policy classes.
- Reviewed through focused passes: `MainWindow.xaml.cs`, `PlayerWindow.xaml.cs`, `Services/YouTubeDomBridge.cs`, `tests/PiPlay.Tests/Ui/XamlInvariantTests.cs` and the theme tests.
- Sampled: `scripts/*.ps1` (one pass), the documentation (one pass), the remaining tests (mapped, not read line by line).
- Not covered: the Focused overlay on a playing video, the single-instance hand-off, logging, playback and audio, behaviour of the release scripts (read, not executed), display scales other than 150%, native window corners on screen.
- Render limits: the WebView2 surface is blank, tooltips and hover states are not captured, and the small Minimal and Soft Glass dialog renders were not re-themed, so their theme behaviour is read from source. An earlier capture path smeared some Popout renders; they were re-rendered before use.

## 10. Open questions for the owner

1. Profile pin: Popout-only (recommended) or one value per window?
2. Is 72% at rest the Soft Glass viewing level you want, given that the theme card advertises 82%?
3. Keep three presets? Decoupling the default accent, fade delay or opacity from the presets would reverse the anti-collapse gates in `tests/PiPlay.Tests/ThemeCatalogTests.cs:269` and `:298`.
4. Corner chips: drop "Small" only, or the whole override?
5. Accent intensity: three steps instead of a dial? Keep the wheel in the color picker?
6. Popout strip: drop Save and Settings?
7. Compact mode: delete now, or keep it dormant?
8. Settings: keep three tabs, or fold the Popout controls into Appearance and keep Privacy?
9. This review is not linked from the spec. Keep `docs/reviews/` out of `$PublishExtras`.

## 11. Remediation status

Done on 2026-11-30 and shipped in 0.16.0 (build 44). This section records what changed after the review. The findings above are left as they were written, at `0f5c3b1`.

**In one paragraph.** Seventeen pull requests, #56 to #72. Every High and Medium finding is addressed, except the three named at the top of §11.5. Of the 55 Low findings, 32 are fixed, 3 in part, and 20 are not addressed; §11.5 lists them. Nine further defects were caught and fixed before they merged (§11.2), and one rare defect is open (§11.2, item 10). Measured from `0f5c3b1` to `ad0ed56`: the app's source lost 517 net lines (1,421 added, 1,938 removed); the test suite grew by 2,000 (3,643 added, 1,643 removed); documents, comments and scripts shrank by 757.

**Owner decisions (2026-11-30).** Profile pin: Popout only. Corner chips: drop "Small". Popout strip: drop Save and Settings. Accent intensity dial and the color picker: kept as they are. Compact playback: delete. Settings: keep three tabs. Defaults unchanged: the three presets, the fade-delay chips, the color wheel, the placeholder card's Save button, the idle-opacity level.

**How each change was verified.** One worktree and one builder per lane. Every handoff was read before anything merged. `scripts\Test-LocalCI.ps1` had to print `LOCAL CI: PASS`, the Windows CI job had to be green, and each lane merged with a merge commit. Lanes that touch the browser's startup and crash paths were also run against the real WebView2 runtime (§11.3).

**Order.** Changed from §4 in one place. The Settings/dialogs lane and the Compact deletion both edit the Edit Profile code in `Prompt.cs` and `MainWindow.xaml.cs`, so Compact goes first.

### 11.1 Merged

| Findings | Change | PR | Tests at merge |
|---|---|---|---|
| H-1, M-2, M-3 | A profile's Pin applies to the Popout only; the Source Window keeps its own. An edited address takes effect in the Source Window at once. An open Popout moves only by the profile's own saved placement. A quick-save without a Popout leaves Pin and placement unset. | #57 | 1,170 |
| M-10; M-11 (focus ring, strip) | Accent text and glyphs are checked against the surface they sit on; new `AccentText`, `OnAccentHover` and `OnDanger` tokens. A checked theme chip shows a focus ring. The Popout strip no longer hides while a control in it has keyboard focus. | #58 | 1,189 |
| M-7, L-26 | Header collapse tiers are chosen from the header's measured needs at the current density and channel, with a 140 DIP floor on the address box. The brand always reads "PiPlay"; a Stable copy shows a small "Stable" tag with the full title as its tooltip. | #59 | 1,384 |
| M-1, M-4, M-5 | All 20 toggles act on their checked state. Fade off keeps idle dimming, and profile selection no longer turns Fade back on. A browser failure after startup shows a recovery panel with a working Retry. | #60 | 1,438 |
| L-3 | Overwriting a profile keeps its place in the list. | #61 | 1,439 |
| M-20; scripts appendix | `Build-PiPlay.ps1` with no arguments is a plain build that bumps no stamp and stops no process, and prints a header first. `-SkipDeploy` is decided before the deploy root is required or locked. The duplicate `BUILDINFO.json` and `entries` writes are gone. No literal machine path remains in the tests. | #62 | 1,442 |
| §5 rows 1, 2, 4, 6; L-39 (disabled opacities), L-40, L-41 | Sixteen unused theme resources, four write-only theme members and three unread radii fields removed. One disabled opacity (0.4) where there were three. A switched-on Pin keeps its accent fill while hovered. The dead default ToolTip on the Pin style and the redundant `Style` attribute on four menu items are gone. | #63 | 1,439 |
| M-17, L-27; C1 | Compact playback deleted: six files that existed only for it and the plumbing in about twenty more, about 990 production and 835 test lines. Playback is unchanged; the mode had been unreachable since 2026-06-25. ADR-0010 records the restore point. | #64 | 1,304 (the Compact-only tests went with it) |
| L-21-04, L-21-05; L-43 (two of three seams) | The Settings dialog's Done and Close decision is driven end to end with a live preview and asserted on the settings file; the accent-intensity slider's wiring is tested; the logging test seam is queue data instead of a branch on every write. | #65 | 1,307 |
| M-11 (highlight surfaces) | `SurfaceHover` raised on every preset to at least 1.5:1 against `SurfaceBase`, from 1.19 to 1.48: Sharp Dark 1.56, Minimal 1.51, Soft Glass 1.50. It cannot go further without a design change: the gate that keeps every accent at least 3:1 on the hover surface caps it, and Soft Glass now clears both gates by about 0.01. A comment above the presets says so. | #66 | 1,310 |
| M-18, L-11, L-42, L-53; B4, C2 | The six legacy mirror fields, the fade delay stored twice, `ExtensionData`, the three dead `FadeEnabled` fields, `LastWidth` / `LastHeight` and both unused `ResolveProfileOverride` helpers are gone. A settings file without a theme block still seeds from the old keys, read from the raw JSON; four migration tests assert effective values. About 240 lines removed. | #67 | 1,275 (the mirror-only tests went with the mirrors) |
| M-6, M-8, M-9, M-15, M-19; L-5, L-17, L-22, L-34 to L-37; A8 to A10 | Settings is 720 DIP tall and nothing is below the fold on any preset. The Focused default lives on the Popout tab and explains why it disables the hide-delay chips. Re-clicking a theme card keeps the overrides. Reset states its scope. Validation sits under its field and is announced. Saving from an unsavable page disables the button with a reason instead of a modal. Replace prompts say what happened. The whole copy table is applied: "Popout", "Save as profile", "Deselect profile", "Show Popout". | #68 | 1,280 |
| M-12, M-16, L-16; B1, B5 | The "Small" corner chip is gone (a stored "small" follows the theme's own corners). The Popout strip loses Save and Settings and keeps Presentation, Fade, Pin, Expand/Restore, Close; both actions remain in the Focused overlay. The title gains about 50 DIP at the minimum window width. | #69 | 1,279 |
| L-24, L-42, L-44, L-43 (third seam examined); C4, C5 | The two lifecycle guards have names (`IsSourceWindowCurrent`, `IsNavigationCurrent`) instead of about fourteen hand-spelled copies; one drifted Popout site now also checks that the window is not closing. One `ExternalLinks.Open` and one `ToggleAccent.ResolveCheckedBrush` replace code that was byte-identical in both windows. One reseed method in Settings. Dead members removed, `NavigationPolicy.IsAllowed` loses its unused parameter, and two test-named getters that production reads have production names. The Back-button test seam stays: its one caller needs it. About 90 lines removed. | #70 | 1,270 |
| L-21-04, L-21-08, L-21-10; D4 | The suite asserts behavior instead of names and copied colors. The accessible-name and tooltip lists become whole-window rules; the section-order rows become containment, plus a test that pins which Settings tab owns each of seventeen controls. The shipped palette is compared with the design document instead of being copied into three tests. New tests: the session-only Fade rule end to end, the Fade tooltip's flip, announced validation text. Literal color values in tests: 298 → 262. | #71 | 1,286 |
| L-45 to L-52, L-55; D1 to D3 | Every document matches the code. Two finished review documents are deleted and no longer ship inside release archives; the theme document, the spec, the README, the changelog and the decisions are corrected; 192 stale comments in the source are rewritten; 21 test names lose a requirement id that no document defines. A script checked that each of the 310 identifiers the documents cite exists. About 800 lines of documents and comments removed. | #72 | 1,286 |

### 11.2 Found while fixing

None of these are in §3. The first three were caught in review of a lane's handoff, before merge.

1. **A theme change left the header tier stale (fixed in #59).** A theme change re-measures the header's fixed columns without resizing the window, so no `SizeChanged` follows. With the lane's first version the tier chosen for the old density stayed and the wider columns ran under the address box: 13 DIP of overlap at 985 DIP wide, Sharp Dark to Soft Glass. The tier is now re-picked after every full theme application. 23 of the 140 new test cases failed first.
   Writing that test exposed a trap for layout tests here: WPF delivers `SizeChanged` on a later dispatcher pass, so a manual layout in a test queues an event that lands after whatever runs next and can heal the very bug under test.
2. **Every startup would have opened a YouTube search for "about:blank" (caught in #60).** The recovery lane's first version started each launch on the browser core's own `Source`. A fresh `CoreWebView2` reports `about:blank` there (measured on the real runtime, SDK 1.0.3967.48), and the Source treats an unknown address as a search. All 1,209 tests passed with that bug in place. Retry now returns to the page recorded when the failure happened, and only if it is a real web address.
3. **Retry after a browser crash failed every time (caught in #60).** After a browser-process exit the WPF control throws from its `CoreWebView2` getter. The command refresh at the top of the retry read that getter for the Back button before the rebuild ran. Only a live run on an isolated instance exposed it. The rebuild now runs first; command state and the close path read the core through the existing safe getter (a throw on close used to skip saving settings, on the very close the recovery panel suggests).
4. **The Popout's automatic crash reload had no limit (fixed in #60).** A renderer that crashes again on load would have looped crash, reload, crash. One automatic reload per Popout; after that WebView2's own crash page stays.
5. **A second literal machine path (fixed with the scripts lane).** The review found one, in `ReleaseScriptPolicyTests.cs`. A scan for the owner's rule found another in `AppPathsTests.cs`.
6. **#60 broke one shot of the off-screen review tool (found by the theme lane, fixed in #63).** It added an optional `title` parameter to `ShowRuntimeError`; the tool's runtime-error shot calls that method by reflection with a fixed argument list and threw from then on. Nothing runs the tool in the gate. It now fills optional parameters, and its README says it is ungated and must be run after changing anything it reaches.
7. **A deletion grew a guard test (removed before #64).** The Compact lane added a test that greps about 85 production files for banned names. It protects no behavior, would block legitimate future names, and is the kind of pin D4 removes.
8. **New tests put a window on the desktop (caught in review, fixed before merge).** The lane that tests the Settings dialog's Done and Close decision opened the real modal dialog and moved it off-screen from a 40 ms timer, so it showed for a few frames on every gate run, and −4000 px is a real position on a second monitor. See §11.3 for what it took to open that dialog invisibly.
9. **A legacy settings file would have lost auto-hide (caught in review, fixed in #67).** The new migration seed read `stripAutoHide` from the raw file and gave `false` when the key was absent. The old model initialized it to `true`, so a file written before the key existed would have come up with the top bar never auto-hiding. The lane's own migration test did not see it, because its fixture spelled the key out.

**Open, not fixed: a window can be restored one display to the side (found in #71).** `Popout_shaped_window_expands_to_exactly_its_monitor_without_a_work_area_clip` failed in about one of six gate runs on the five-display desktop this work was done on, and never on the single-display CI runner. Caught on a failing run: both "covers the display exactly" checks passed, and after Restore the window came back one display width to the left of where it started (150 → −4970); in a later run one width to the right (2200 → 7321). Windows resolved the restored position against a neighbouring display. The app's full-monitor maximize code only answers Windows' size question and never sets a position on restore, and it was right on every observed run. The trigger is not isolated: an instrumented replica did not reproduce in over 300 runs, and 80 fresh runs with and without the test's own intermediate step all passed. The test now names the display under test and fails with a diagnostic, so it passes about 99 times in 100 and cannot pass by accident when two same-sized displays cannot be told apart. **Not verified in the product:** whether a real Popout can do this after Expand and Restore. Worth one manual check on that desktop.

### 11.3 What the headless suite cannot see

The suite never starts a browser and never shows a window, which is the right default. It also means three things cannot be tested there: what the browser core reports, what a dead control does, and what `InitializeBrowserAsync` does (it needs the real `App`). Both regressions in §11.2 came from that gap.

A live check closes it for the browser paths: the built app is started on the Default channel with `PIPLAY_DATA_ROOT` in a fresh Temp folder, so it has its own single-instance mutex and its own WebView2 data folder and cannot touch the running Stable copy. Its window stays minimized, only WebView2 processes whose command line names that folder are stopped, and it is driven and read through UI Automation. On #60 it passed 21 of 21 checks after the fixes, and failed 3 before them.

Not covered live: a browser crash **with a Popout open** (a Popout needs a playing video, which would put audio on the desktop). That path was reviewed by reading: the Popout's closing handlers never read the core, and the Source closes it through the normal path. It deserves one manual run.

The suite's "windows are never shown" rule has one trap, measured while fixing §11.2 item 8. `MainWindow.OpenSettings` constructs the Settings dialog and shows it in one call, so a test cannot reach the instance before it is on screen. Nothing applied after that call starts is early enough: the dialog's `Loaded` event fires after two render passes, a callback queued at the dispatcher's highest priority before the call runs after three, a timer shows it for its interval, and WPF clamps a `CenterOwner` dialog back onto the nearest monitor even when its owner is parked far off-screen. What works is an implicit style for the dialog type in the application resources, because its setters apply while the dialog initializes: `Opacity` 0 and `ShowActivated` false, which is also how an earlier test shows this dialog. `SettingsDialogTransactionTests` asserts the dialog is already transparent the first time it sees it.

### 11.4 Where each finding landed

High and Medium:

| Finding | Pull request |
|---|---|
| H-1 | #57 |
| M-1 | #60 |
| M-2 | #57 |
| M-3 | #57, #61 |
| M-4 | #60 |
| M-5 | #60 |
| M-6 | #68 |
| M-7 | #59 |
| M-8 | #68 |
| M-9 | #68 |
| M-10 | #58 |
| M-11 | #58 (focus ring, strip keeps keyboard focus), #66 (highlight surfaces), #68 (validation is announced); the tab control type is open (§11.5) |
| M-12 | #69 |
| M-13 | #68 (tooltip only); the dial's reach is unchanged, by decision |
| M-14 | open (§11.5) |
| M-15 | #68 |
| M-16 | #69 (strip); the placeholder card keeps its Save button, by decision |
| M-17 | #64 |
| M-18 | #67 |
| M-19 | #68 |
| M-20 | #62 |

Low, fixed:

| Pull request | Findings |
|---|---|
| #57 | L-4 |
| #59 | L-26 |
| #61 | L-3 |
| #63 | L-40, L-41 |
| #65, #71 | L-21, L-43 (two of the three seams thinned; the third was examined in #70 and left with a reason) |
| #67 | L-42 (with #63 and #70), L-53, L-54 |
| #68 | L-2, L-5, L-9, L-17, L-19, L-22, L-28, L-34 to L-37 |
| #70 | L-24, L-44 |
| #72 | L-45 to L-51, L-55 |

Low, fixed in part: L-15 (#69 widens the title slot; there is still no tooltip), L-32 (#60 gives the panel a title; a generic failure still shows the raw message), L-39 (the disabled opacities in #63; pressed states are open).

### 11.5 Not addressed

Medium:

- **M-14** (density reaches half the UI and never the Popout strip). No decision was asked for; it changes how the Popout looks on each preset. The strip now has its final set of buttons, so this is the right time to decide it.
- **M-13, the dial's reach above 50.** The dial stays, by decision; only its tooltip was corrected.
- **M-11, the tab control type.** Settings tabs are still exposed to UI Automation as toggle buttons rather than tab items. They work by keyboard and are named, so only the control type differs.

Low, not addressed. None was put in a lane; they are grouped by what it would take to close them.

- Owner decisions: **L-1** (selecting a playable profile pops a video out even with Auto off, and falls back silently when the player is not readable in time); **L-10** (a slider moved back to the preset default still stores an override, and idle above active is accepted and then clamped); **L-13** (the live presentation toggle persists nothing and is overridden on retarget); **L-33** (Auto can be switched off but not on while a Popout is open).
- Robustness: **L-6** (one of eleven settings writes is checked for failure); **L-23** (confirming "Clear browser data" commits a pending appearance preview, and a failed save after Done is silent); **L-25** (the "existing Settings dialog" branch cannot be reached while the dialog is modal); **L-14** (if Focused fails to activate, the toggle still reads Focused); **L-30** (launch has no in-flight label, and return failures are log-only).
- Design polish: **L-7** (seven curated profile colors give six distinct profiles); **L-8** (the in-window hide delay; inferred from source); **L-18** (the accent block's share of its tab, and no selected marker on the preset squares); **L-20** (a partial hex fires the warning on the first keystroke); **L-29** (the placeholder title is trimmed at 440 DIP and can stay stale); **L-38** (the hue disc is mouse-only).
- Cleanup left on the table: **L-11** (two opacity floors and their tests); **L-16** (the Focused overlay's hard-coded colors and sizes); **L-31** (`AccentAmber` is used once and never re-themed); **L-52** (`Prompt.cs` sits at the project root); **L-12** (a comment says "near-opaque" beside 0.82 / 0.72).
- Merging the six near-identical button templates (§4, C): left alone, as recommended.

Open questions in §10: question 3 is answered (three presets kept, by decision); question 9 is resolved (this folder is not in `$PublishExtras`, and this document is now committed); question 2 is still the owner's call (the Soft Glass card no longer shows a percentage, which removes the visible contradiction, but the resting level is unchanged).

## Appendix — Method

Twenty-six passes, each on one narrow topic (22 are listed below; control styles were folded into L07 and the dialogs into V05 and L15), then an independent re-check of every High and Medium candidate and a red-team read of the finished document. The first attempt at fifteen code passes and six visual passes was cut off by a usage limit; they were rerun from their partial results.

| Pass | Topic |
|---|---|
| L01 | Accent intensity reach and perceptibility |
| L02 | Opacity sliders |
| L03 | Fade toggle, fade delay, auto-hide |
| L04 | Corner chips and radius tokens |
| L05 | Theme presets |
| L06 | Density and hard-coded sizes |
| L07 | Resource keys and control styles |
| L09 | Settings schema and migration |
| L10 | Dormant Compact mode |
| L11 | Profile model |
| L12 | Profile workflows |
| L14 | Color picker and readability policy |
| L15 | Copy audit and header icons |
| L16 | Popout strip and Focused overlay |
| L17 | Settings information architecture and transaction |
| L18 | Placeholder card, privacy, edge states |
| L19 | Accessibility and contrast |
| L20 | Stale comments and dead code |
| L21 | What the tests pin |
| L22 | Documentation drift |
| L23 | Build and release scripts |
| L24 | Structure of the two large code-behind files |
| V01 | Source window and Popout strip |
| V02 | Settings |
| V05 | Dialogs |
| V06 | Pixel differences between option states |
