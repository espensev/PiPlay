# PiPlay UI review tool

## Run

```powershell
dotnet run --project tests/PiPlay.UiReview
```

Run from the repository root for off-screen renders, layout and contrast. After `--`, pass `render`, `metrics`, `contrast` or `intensity` for one mode, or `--help` for usage. Without a mode it runs the first three.

| Option | Use |
|---|---|
| `--out <dir>` | Output folder, default `%TEMP%\PiPlayUiReview`. |
| `--channel Default\|Stable` | Select the header to measure. Defaults to `Default`. |
| `--scale <n>` | Render at `0.5` to `4` times layout size. Default `1.5`. |
| `--only <prefix>` | Select renders by shot-name prefix. |

Exit `0` means success, `1` a failed shot or table, and `2` an invalid argument or unknown prefix.

## Output

| Path | Contents |
|---|---|
| `renders\*.png` | Prefixes are `M` Source, `S` Settings, `P` Popout strip and `D` dialogs. `S-<preset>-<tab>` identifies Settings shots. |
| `metrics.txt` | Settings overflow and address-box widths in DIP, plus profile and Source Pin states. Then the smallest windows of each theme at a display scale of 100 to 250%: what is cut off, what overlaps and whether lines are sharp. Last, the texts that follow a larger system font. |
| `contrast.txt` | Label, glyph and border contrast by preset and shipped accent, plus 384 custom colors per preset at 0, 25, 50, 75 and 100. The Source badge uses AccentText on AccentShellBase. |
| `intensity-<preset>.png` | A contact sheet from `intensity`: main window, card, Popout beside a dark and a bright video, and Settings at accent intensity 0, 25, 50, 75 and 100, each with the preset's accent, a light and a dark one. `intensity\` holds every picture at full size. |
| `intensity.txt` | How far these surfaces move from 50 to 75 and to 100, in steps of 255. |
| `data-root\` | Disposable `PIPLAY_DATA_ROOT` isolated from the app's settings, logs and browser profile. |

## How it works

Render window content directly with `RenderTargetBitmap`. A `VisualBrush` over a `HwndHost` smears adjacent content. The local gate and CI neither build nor run the tool. Run `render` after changing named controls, test hooks or `MainWindow.ShowRuntimeError`, which the tool calls by reflection.

## Reading the output

- Black stands in for WebView2. Sample titles, an address box with only its hint and disabled playback actions reflect the absence of a live browser.
- Text uses grayscale anti-aliasing. Inspect tooltips, hover/focus, native corners, idle auto-hide and translucency in the app. The profile panel shots approximate popup offsets.
- Use [deployed Stable](../../README.md#stable-acceptance) for release acceptance.
