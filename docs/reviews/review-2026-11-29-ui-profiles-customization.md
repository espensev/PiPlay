# Review — UI, design, profiles, customization and simplification

The owner retained three presets, three Settings tabs, the accent dial and color wheel, fade-delay chips and **Save as profile** on the Source card (2026-11-30).

## 3. Findings

### 3.2 Medium

| ID | Evidence | Open decision |
|---|---|---|
| M-11 | Settings tabs are named, keyboard-operable `ToggleButton` controls in `SettingsWindow.xaml`. | Expose them as tab items to UI Automation? |
| M-13 | In 0.15.1 renders, moving intensity from 50 to 100 changed no header pixel by more than 24/255. Glyphs reach full accent at 50. | Should the upper half affect more than the wash and edge? |
| M-14 | `PlayerWindow.xaml` fixes the strip at 38 DIP and its buttons at 30 × 30 DIP across all presets. | Use `DensityIconButtonSize` for the strip or limit density to Source and Settings? |
| M-21 | On the closed profile list, an arrow key, **End**, a typed letter or one wheel notch opens a profile at once. Editing or deleting a profile means opening it first. Clicking the active profile does nothing. (`ProfilesCombo_SelectionChanged`.) | Replace the list with a panel where only Enter or a click opens? |
| M-22 | Closing a profile's Popout writes its Pin and window into the global defaults. The next video without a profile then uses them. The profile does not remember where its Popout was left. (`Player_OnClosed`.) | Write them back to the profile when it owns them? |
| M-23 | UI Automation names every saved profile `PiPlay.Models.Profile`. The list items set no name. | Name each item from `Profile.Name`? |
| M-24 | **Save** and **Done** have 2.3–3.6:1 label contrast. The implicit `TextBlock` style in `ControlStyles.xaml` overrides `OnAccent` on every accent button with a plain text label. The header button sets its own color and reaches 7.2:1. | Stop the implicit style at the button template? |

### 3.3 Low

| IDs | Open issue or decision | Evidence |
|---|---|---|
| L-1, L-33 | Selecting a playable profile can pop it out with Auto off. After about 2 s without a readable player, only the log explains the fallback to browsing. With a Popout open, Auto can be turned off only. | `MainWindow.WaitForProfileVideoAsync`, `AutoToggle` |
| L-5, C6 | **Capture Popout** uses the bounds from when Edit Profile opened. Consider putting name, address and color first, with Popout overrides in an expander. | `Prompt.cs`, `capturableBounds` |
| L-6, L-23 | Quick-save checks for a failed settings write. Other writes, including **Done**, can fail silently. Confirming **Clear browser data** commits a pending appearance preview. | `MainWindow.OpenSettings`, `ApplyPlayerPreferences` |
| L-7 | With a curated global accent, new profiles cycle after six distinct colors. | `ProfileAccentService.PickDistinctProfileAccent` |
| L-8 | Measure in-window hide after the pointer stops. The timer suggests one to two selected delays. | `PlayerWindow.IdleTimer_Tick` |
| L-10, L-11 | Returning an opacity slider to its preset still stores an override. Idle above active is accepted and clamped. Settings displays 45% for stored values of 10–44%. A change to those floors requires revisiting ADR-0006. | `SettingsWindow.OpacitySlider_ValueChanged`, `WindowOpacityPolicy` |
| L-12 | Confirm whether 72% idle opacity suits Soft Glass. The preset comment calls 82% active “near-opaque.” | `ThemeCatalog.cs` |
| L-13, L-14 | The presentation switch lasts for the session and profile retargeting can replace it. If the Focused overlay fails, the switch can still show Focused over the Standard view. | `PlayerWindow.SetPresentationAsync` |
| L-15, L-29 | The Popout title is cut mid-letter, because `TextTrimming` cannot work inside its horizontal `StackPanel`. It has no tooltip. The Source card trims at 440 DIP. Check freshness after in-Popout navigation. | `PopoutTitleText`, `MainWindow.xaml` |
| L-16 | Focused forwards accent, fade, pin and maximized state. Other overlay colors and sizes are fixed. | `YouTubeDomBridge` |
| L-18–L-21, L-38 | The picker occupied 42% of Appearance in 0.15.1. Preset swatches lack a selection marker and the hue disc takes mouse input only. Its “readability” check validates hex. Partial input warns and disables **Done** on every tab. The swatch shows the stored color even when contrast correction lightens the painted accent. | `AccentColorPicker.xaml`, `AccentReadabilityPolicy`, `SettingsWindow.xaml` |
| L-25 | Check whether a repeat Settings request reaches the existing-dialog branch while `ShowDialog` is modal. | `MainWindow.OpenSettings` |
| L-27, L-31, L-39 | The 1 px divider before Settings was barely visible at 100%. `AccentAmber` has one fixed-color consumer. `DarkButton`, `IconButton`, `CloseIconButton` and `PinToggle` lack pressed states. | `MainWindow.xaml`, `src/PiPlay/Theme/ControlStyles.xaml` |
| L-30, L-32 | Launch has no in-progress label, the return label disappears at narrow widths, and return failures go to the log. Generic browser initialization failures show the exception message. | `MainWindow.ApplyPopoutActionState`, `Player_OnClosed`, `InitializeBrowserAsync` |
| L-34, L-36, L-52 | **Cancel** is the default in `AskConfirm`. Verify its initial keyboard focus. Dialogs still mix inline and footer buttons, widths and repeated label blocks. `Prompt.cs` remains at the project root. | `Prompt.cs` |
| L-56 | **Save as profile** accepts Home, search, history and account pages. The spec and tooltip allow a video, playlist or channel. A test asserts Home and search. | `YouTubeUrlHelper.IsSupportedProfileUrl` |
| L-57 | Text boxes apply their padding twice. Text starts 19, 23 and 31 DIP in for Sharp Dark, Minimal and Soft Glass. | `DarkTextBox` |
| L-58 | One long name widens the open profile list to 647 DIP. The closed list shows 78–118 DIP of it. | `DarkComboBox` |
| L-59 | The disabled **Pop out video** label has 1.7–2.1:1 contrast. On a page without a video the button is enabled and opens a message box. | `AccentButton`, `CanStartVideoPopout` |
| L-60 | The Popout's view button uses the full-screen arrows. | `PresentationToggle` |
| L-61 | Once the title is known, the Source card no longer says that the video plays in the Popout. | `MainWindow.SetPlaceholderTitle` |
| L-62 | The Focused overlay repeats YouTube's own play, seek, volume and captions controls. | `YouTubeDomBridge` |

## 4. Simplification plan

- Check callers before pruning these `scripts/Build-PiPlay.ps1` options — `-Help`, `-Configuration`, `-Framework`, `-Runtime`, `-NoRestore`, `-ClearCache`, `-PublishRoot`, `-PublishLabel`, `-NoLatest`, `-NoVersionTable` and `-NoArchive`.
- Keep the Back-button hook for testing browser history without WebView2. Retain the `AccentShellTint` brush used by tests and the six separate button templates. Sharing a template costs more maintenance here.

## 8. Verification

- Check browser-process recovery with a playing Popout open. Use the Default channel and a fresh `PIPLAY_DATA_ROOT`. Headless tests cannot exercise a dead WebView2 control's native getters.
- The live Focused overlay can fail while every test passes. After a Focused launch, look for `could not authorize the current document` in `piplay.log`. `Test-UiSmoke.ps1` does not open a Popout.
- Check native corners, screen readers and scales other than 150%. For off-screen measurements see the [UI review tool](../../tests/PiPlay.UiReview/README.md).
- Account for queued `SizeChanged` events that can correct a WPF layout before its assertion.
- Test modal Settings invisibly by applying `Opacity` 0 and `ShowActivated` false in its implicit style before construction. `Loaded` runs after rendering and WPF can pull an off-screen dialog back onto a monitor.
