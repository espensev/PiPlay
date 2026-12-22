# Review — UI, design, profiles, customization and simplification

The owner retained three presets, three Settings tabs, the accent dial and color wheel, fade-delay chips and **Save as profile** on the Source card (2026-11-30).

## 3. Findings

### 3.2 Medium

| ID | Evidence | Open decision |
|---|---|---|
| M-13 | In 0.15.1 renders, moving intensity from 50 to 100 changed no header pixel by more than 24/255. Glyphs reach full accent at 50. | Should the upper half affect more than the wash and edge? |
| M-14 | `PlayerWindow.xaml` fixes the strip at 38 DIP and its buttons at 30 × 30 DIP across all presets. | Use `DensityIconButtonSize` for the strip or limit density to Source and Settings? |

### 3.3 Low

| IDs | Open issue or decision | Evidence |
|---|---|---|
| L-1, L-33 | Selecting a playable profile can pop it out with Auto off. With a Popout open, Auto can be turned off only. | `MainWindow.OpenProfile`, `AutoToggle` |
| L-8 | Measure in-window hide after the pointer stops. The timer suggests one to two selected delays. | `PlayerWindow.IdleTimer_Tick` |
| L-11 | Settings displays 45% for stored opacity values of 10–44%. A change to that floor requires revisiting ADR-0006. | `SettingsWindow.DisplayPercent`, `WindowOpacityPolicy` |
| L-12 | Confirm whether 72% idle opacity suits Soft Glass. The preset comment calls 82% active “near-opaque.” | `ThemeCatalog.cs` |
| L-13, L-14 | The presentation switch lasts for the session and profile retargeting can replace it. If the Focused overlay fails, the switch can still show Focused over the Standard view. | `PlayerWindow.SetPresentationAsync` |
| L-16 | Focused forwards accent, fade, pin and maximized state. Other overlay colors and sizes are fixed. | `YouTubeDomBridge` |
| L-27 | The 1 px divider before Settings was barely visible at 100%. | `MainWindow.xaml` |
| L-30, L-32 | Launch has no in-progress label, the return label disappears at narrow widths, and return failures go to the log. Generic browser initialization failures show the exception message. | `MainWindow.ApplyPopoutActionState`, `Player_OnClosed`, `InitializeBrowserAsync` |
| L-52 | Both dialog files sit at the project root. | `Prompt.cs`, `ProfileDialogs.cs` |
| L-66 | In a page's first moments an attempt to silence the main window can fail. Seen in two probe runs, cause unknown. PiPlay now tries for about a second and logs "attempts to go silent". If that is not enough, the launch still ends in a message box, and Auto skips that video. | `PopoutLaunchPolicy.RequireAcknowledgedSourceSuppressionAsync` |

## 4. Simplification plan

- Check callers before pruning these `scripts/Build-PiPlay.ps1` options — `-Help`, `-Configuration`, `-Framework`, `-Runtime`, `-NoRestore`, `-ClearCache`, `-PublishRoot`, `-PublishLabel`, `-NoLatest`, `-NoVersionTable` and `-NoArchive`.
- Keep the Back-button hook for testing browser history without WebView2. Retain the `AccentShellTint` brush used by tests and the six separate button templates. Sharing a template costs more maintenance here.

## 8. Verification

- Check browser-process recovery with a playing Popout open. Use the Default channel and a fresh `PIPLAY_DATA_ROOT`. Headless tests cannot exercise a dead WebView2 control's native getters.
- The live Focused overlay can fail while every unit test passes. Only `Test-UiSmoke.ps1` opens it, on the deployed build.
- Check native corners, screen readers and scales other than 150%. For off-screen measurements see the [UI review tool](../../tests/PiPlay.UiReview/README.md).
- Account for queued `SizeChanged` events that can correct a WPF layout before its assertion.
- Test modal Settings invisibly by applying `Opacity` 0 and `ShowActivated` false in its implicit style before construction. `Loaded` runs after rendering and WPF can pull an off-screen dialog back onto a monitor.
