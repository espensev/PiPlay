# PiPlay UI review tool

`PiPlay.UiReview` loads the real windows from `PiPlay.dll`, lays them out off-screen and reports three things for design reviews: a PNG render of every surface, layout measurements in DIP, and contrast ratios computed with the app's own theme code. It is a review aid. `scripts\Test-LocalCI.ps1` owns verification, and nothing this tool prints or writes is release evidence.

## Run

From the repository root:

```powershell
dotnet run --project tests/PiPlay.UiReview                                 # renders, layout metrics and contrast
dotnet run --project tests/PiPlay.UiReview -- render                       # renders only
dotnet run --project tests/PiPlay.UiReview -- metrics                      # layout numbers only
dotnet run --project tests/PiPlay.UiReview -- contrast                     # contrast table only
dotnet run --project tests/PiPlay.UiReview -- metrics --channel Stable     # the Stable channel's longer header title
dotnet run --project tests/PiPlay.UiReview -- render --only P              # only the shots whose name starts with P
dotnet run --project tests/PiPlay.UiReview -- --help
```

| Option | Meaning |
|---|---|
| `--out <dir>` | Output folder. Default `%TEMP%\PiPlayUiReview`. |
| `--channel Default\|Stable` | Channel the windows believe they run in. `Stable` shows `PiPlay — Stable v<version> (b<build>)` in the header. Default `Default`. |
| `--scale <n>` | Render scale, `0.5` to `4`. Default `1.5`, a 150% display. |
| `--only <prefix>` | Render only the shots whose name starts with the prefix. |

Exit codes: `0` done, `1` a shot or a table failed, `2` unknown option, mode or prefix. A full run takes about a minute.

## Output

| Path under the output folder | Content |
|---|---|
| `renders\*.png` | One image per shot, 78 in total, named by surface and by the single option that differs. |
| `metrics.txt` | Also printed. Settings content against the viewport for every preset and tab; URL box width by window width and preset (nine widths from 760 to 1180); a profile's stored pin against the main window's own pin. |
| `contrast.txt` | Also printed. For each preset and shipped accent: label on fill, accent as text, toolbar glyph on the title tint, and border ratios; then a 384-color custom-accent sweep. |
| `data-root\` | The tool's own `PIPLAY_DATA_ROOT`. Safe to delete. |

Shot names start with the surface: `M` main window, `S` Settings, `P` Popout strip, `D` dialogs. `S-<preset>-<tab>` is every tab under every preset; `sharp`, `minimal` and `softglass` in the other names are the presets; the rest of the name is the one option that differs from the default.

## How it works

- The project references `src\PiPlay\PiPlay.csproj`, which grants it `InternalsVisibleTo`, so it drives the same seams as the test suite.
- It merges `Theme/Colors.xaml` and `Theme/ControlStyles.xaml` into its own `Application.Resources` and applies each shot's theme with `ThemeResourceApplier`.
- It constructs the real `MainWindow`, `SettingsWindow` or `PlayerWindow` for a chosen `AppSettings`, then moves the window's content into a host window placed far off-screen. The source window's `Loaded` handlers never run, so no WebView2 is created and nothing navigates.
- `Prompt` dialogs open modally; a dispatcher tick inside the modal loop captures them and closes them.
- Each shot renders through `RenderTargetBitmap` at the chosen scale. The content is rendered directly and never through a `VisualBrush`: a brush of content that holds a `HwndHost` smears the element above it.
- Contrast calls `ThemeColors.DeriveAccentSet` and `ContrastRatio` from the compiled app, so the numbers are the app's own derivation.
- The tool is not part of `scripts\Test-LocalCI.ps1`, so nothing fails when it breaks. After changing a named control, a `...ForTests` seam or the one private member it calls by reflection (`MainWindow.ShowRuntimeError`), run `render`: a failed shot makes the run exit non-zero. The build compiles the tool but never runs it.

## Reading the output

- Black is the WebView2 surface, which cannot be captured. Titles are sample text.
- No browser is live, so the URL box is empty and **Pop out video** renders disabled at 40% opacity in most `M` shots. Do not read its darkness as a theme or accent result. The card's **Show Popout** and **Bring video back** buttons are disabled for the same reason.
- Text uses grayscale anti-aliasing rather than ClearType. Tooltips, hover and focus states, native window corners, the Popout's idle auto-hide and window translucency are not captured.
- `M15` and `M16` composite an open popup at an approximate offset.
- The tool points `PIPLAY_DATA_ROOT` at its own folder inside the output directory. It never reads or writes the app's settings, logs or browser profile.
