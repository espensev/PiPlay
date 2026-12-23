# Review — UI, design, profiles, customization and simplification

The owner retained three presets, three Settings tabs, the accent dial and color wheel, fade-delay chips and **Save as profile** on the Source card (2026-11-30).

## 3. Findings

### 3.3 Low

| IDs | Open issue or decision | Evidence |
|---|---|---|
| L-1, L-33 | Selecting a playable profile can pop it out with Auto off. With a Popout open, Auto can be turned off only. | `MainWindow.OpenProfile`, `AutoToggle` |
| L-11 | Settings displays 45% for stored opacity values of 10–44%. A change to that floor requires revisiting ADR-0006. | `SettingsWindow.DisplayPercent`, `WindowOpacityPolicy` |
| L-12 | Confirm whether 72% idle opacity suits Soft Glass. The preset comment calls 82% active “near-opaque.” | `ThemeCatalog.cs` |
| L-16 | Focused forwards accent, fade, pin and maximized state. Other overlay colors and sizes are fixed. | `YouTubeDomBridge` |
| L-30 | At narrow widths the button shows no label while the video returns. Its tooltip and its accessible name still say it. | `MainWindow.ApplyPopoutActionState` |
| L-52 | Both dialog files sit at the project root. | `Prompt.cs`, `ProfileDialogs.cs` |
| L-66 | A page that never acknowledges silence still prevents a Popout. PiPlay mutes the Source browser before asking the page to stop. It retries for about a second, logs the attempts and restores the browser on failure. Auto skips that failed launch. The original two samples did not record enough to identify the first refusal. | `PopoutLaunchPolicy.RequireAcknowledgedSourceSuppressionAsync` |

## 4. Simplification plan

- Check callers before pruning these `scripts/Build-PiPlay.ps1` options — `-Help`, `-Configuration`, `-Framework`, `-Runtime`, `-NoRestore`, `-ClearCache`, `-PublishRoot`, `-PublishLabel`, `-NoLatest`, `-NoVersionTable` and `-NoArchive`.
- Keep the Back-button hook for testing browser history without WebView2. Retain the `AccentShellTint` brush used by tests and the six separate button templates. Sharing a template costs more maintenance here.

## 8. Verification

The [desktop probe](../../tests/PiPlay.DesktopProbe/README.md) covers drag refusal, late Focused completion and retry. `KeyboardPlaceTests` checks focus after an actual failed launch. `PressLookTests` covers Space and lost capture. `ReturnedPickTests` exercises page completion and changes made during return.

- Check browser-process recovery with a playing Popout open. Use the Default channel and a fresh `PIPLAY_DATA_ROOT`. Headless tests cannot exercise a dead WebView2 control's native getters.
- The live Focused overlay can fail while every unit test passes. `Test-UiSmoke.ps1` opens it on the deployed build, and the [desktop probe](../../tests/PiPlay.DesktopProbe/README.md) on a development build.
- Check native corners, screen readers and scales other than 150%. For off-screen measurements see the [UI review tool](../../tests/PiPlay.UiReview/README.md).
- Account for queued `SizeChanged` events that can correct a WPF layout before its assertion.
- Test modal Settings invisibly by applying `Opacity` 0 and `ShowActivated` false in its implicit style before construction. `Loaded` runs after rendering and WPF can pull an off-screen dialog back onto a monitor.
