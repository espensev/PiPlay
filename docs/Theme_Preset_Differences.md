# Current theme values

## Presets

| | Sharp Dark | Minimal | Soft Glass |
|---|---:|---:|---:|
| ID | `sharp-dark` | `minimal` | `soft-glass` |
| Default accent | `#2BAED0` | `#3F84C0` | `#9E84F0` |
| Fade / ms | normal / `1200` | long / `2200` | short / `700` |
| Active / idle opacity | `1.00 / 1.00` | `0.94 / 0.86` | `0.82 / 0.72` |
| DWM corners | Default | SmallRound | Round |
| Density / elevation | compact / none | normal / subtle | airy / soft |

All presets auto-hide the strip. Theme changes preserve playback presentation, placement, Pin, profile, browser data and input behavior.

## Palette

| Token | Sharp Dark | Minimal | Soft Glass |
|---|---|---|---|
| `AppBackground` | `#050609` | `#120E0B` | `#070C14` |
| `SurfaceBase` | `#0B0E12` | `#1B1510` | `#0E1726` |
| `SurfaceRaised` | `#12161D` | `#231C15` | `#162338` |
| `SurfaceHover` | `#2D3447` | `#41342A` | `#283751` |
| `BorderSubtle` / `BorderStrong` | `#1F2733` / `#2E394A` | `#231C15` / `#3E3226` | `#18263C` / `#263B59` |
| `TextPrimary` / `TextSecondary` | `#F4F7FA` / `#9AA2AD` | `#F5EFE6` / `#B5A895` | `#F2F6FC` / `#94A6C0` |
| `Danger` | `#E45D75` | `#E8564C` | `#E45D75` |

## Geometry and density

Radii (DIP) run from Popout frame through button, icon, input, panel, popup, swatch, scrollbar and tooltip. Padding is horizontal, vertical. Default border is `1` DIP. Elevation is blur / depth / opacity.

| | Sharp Dark | Minimal | Soft Glass |
|---|---:|---:|---:|
| Radii | `2; 3,3,3; 2,4; 4,3,4` | `12; 8,8,8; 10,10; 8,5,8` | `22; 12,12,12; 16,16; 12,6,10` |
| Control / icon / scrollbar | `30 / 30 / 8` | `34 / 32 / 10` | `38 / 36 / 10` |
| Button padding | `10,5` | `12,6` | `16,9` |
| Input padding | `8,0` | `10,0` | `14,2` |
| Menu padding | `8,5` | `10,6` | `14,9` |
| Tooltip padding | `7,4` | `8,5` | `10,7` |
| Popup elevation | none | `8 / 1 / 0.22` | `16 / 2 / 0.34` |
| Panel elevation | none | `6 / 1 / 0.16` | `12 / 2 / 0.26` |

Density sizes the controls of the Source and Settings. The Popout has the same size in every theme, a strip of `38` with buttons of `30 × 30`, so that its smallest window (`320 × 180`) still shows a readable title. It takes the theme's corners, colors and edges. Also the same in every theme are the title bar (`52`), the head of Settings (`42`), card padding, the space between sections, and the `12` beside the labels on the card in the main window, which its three buttons fill.

Corner override `theme` inherits the preset, `square` uses zero radii and `Square`, and `round` uses Soft Glass radii and `Round`. Legacy `soft` maps to `round` and `small` to `theme`. See ADR-0008 for the native region.

## Accent and persistence

- Catalog order is cyan `#2BAED0`, steel-blue `#3F84C0`, steel `#4A8FAB`, violet `#9E84F0`, green `#2DB57F`, amber `#D69A2E`, crimson `#E24A5B`. Store valid `#RRGGBB` exactly and correct contrast at paint time. The color picker shows the painted color when it differs.
- `theme.accentIntensity` ranges from `0–100`, default `50`. At `0` the title/background wash and Popout edge disappear. Primary controls, checked chips (`AccentSubtle`) and profile identity rails retain color. Rails require 3:1 against `SurfaceHover`. Glyphs reach full accent at `50`, and from there to `100` the accent [spreads to more surfaces](#accent-above-50).
- Mix accent into black for `AccentLetterbox` (up to `0.06`) and into the preset background for `AppBackgroundWash` (up to `0.02` at `50`). Show the 1 px `PopoutAccentEdge` only on floating, non-round Standard Popouts with visible chrome and positive intensity. Up to `50` `PopoutHudBackground` is `Mix(Black, SurfaceBase, 0.35)`.
- Null overrides inherit. An opacity slider on the preset's own value is null. While Settings is open, each theme keeps the corners, fade delay, auto-hide and opacity it had when you left it; a theme not visited yet starts from its defaults. Re-selecting the active preset keeps overrides. **Reset to theme defaults** returns the current theme's own values, and resets intensity and the accent when editing the global color.
- **Done** commits the live preview. **Cancel** and closing restore the prior appearance. See [settings migration](PiPlay_Product_Engineering_Spec.md#126-settingsservice) and [contrast requirements](PiPlay_Product_Engineering_Spec.md#20-accessibility-and-usability).

## Accent above 50

Each color goes in a straight line from its value at `50` to its value at `100`. The gap is the most that two of a color's R, G and B may differ. It keeps a loud accent from filling the window: what goes over it turns into gray of the same brightness. A color that is past it at `50` gets no louder.

| Token | Where | Contrast at 100 | Gap |
|---|---|---:|---:|
| `AccentShellTint` | Start of the title bar | `2.10` to `SurfaceBase` | `84` |
| `AccentShellBase` | Rest of the title bar, the notice below it, the card, the head of Settings | up to `1.45` to `SurfaceBase` | `56` |
| `AccentShellEdge` | Lines of these surfaces | `2.00` to `AccentShellBase` | `120` |
| `AccentShellHover` | Hovered buttons in the main window and on the Popout's strip | `2.35` to `SurfaceBase` | `84` |
| `AccentShellRaised` | Fields and buttons in the main window, darker than what they stand on | `1.45` to `AccentShellBase` | |
| `AccentShellOutline` | Thin line around them | as `AccentShellHover` | `84` |
| `AppBackgroundWash` | Frame around the browser | `1.40` to `AppBackground` | `56` |
| `PopoutHudTint`, `PopoutHudBackground` | Start and rest of the Popout's strip | `1.60`, `1.20` to the strip at `50` | `56` |

- What is drawn on these surfaces gets lighter only as far as it has to at `100`, and goes ahead of them: `AccentChromeGlyph`, `AccentShellMark` and `AccentBorder` to 3:1, `AccentText` and `AccentShellText` to 4.5:1. A surface waits at an earlier step until all that is drawn on it can be read.
- At `50` a field or button is lighter than `AccentShellBase`, at `100` darker. Near `60` both have the same brightness, and only `AccentShellOutline` shows its shape. The line fades in from `50` to `69` and is never lighter than `AccentShellHover`, so a focus mark has 3:1 against it.
- `AccentShellBase` stays darker for an accent whose main button would fall below 3:1 on the title bar.
- What touches the video takes no part: the line below the strip is `BorderSubtle`, and `AccentLetterbox` and `PopoutAccentEdge` keep their own rules. The profile panel, the panel for a missing WebView2 and the rest of Settings keep the theme's surfaces.
