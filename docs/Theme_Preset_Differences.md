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

Corner override `theme` inherits the preset, `square` uses zero radii and `Square`, and `round` uses Soft Glass radii and `Round`. Legacy `soft` maps to `round` and `small` to `theme`. See ADR-0008 for the native region.

## Accent and persistence

- Catalog order is cyan `#2BAED0`, steel-blue `#3F84C0`, steel `#4A8FAB`, violet `#9E84F0`, green `#2DB57F`, amber `#D69A2E`, crimson `#E24A5B`. Store valid `#RRGGBB` exactly and correct contrast at paint time. The color picker shows the painted color when it differs.
- `theme.accentIntensity` ranges from `0–100`, default `50`. At `0` the title/background wash and Popout edge disappear. Primary controls, checked chips (`AccentSubtle`) and profile identity rails retain color. Rails require 3:1 against `SurfaceHover`. Glyphs reach full accent at `50` and the wash deepens to `100`.
- Mix accent into black for `AccentLetterbox` (up to `0.06`) and into the preset background for `AppBackgroundWash` (up to `0.04`). Show the 1 px `PopoutAccentEdge` only on floating, non-round Standard Popouts with visible chrome and positive intensity. `PopoutHudBackground` is `Mix(Black, SurfaceBase, 0.35)`.
- Null overrides inherit. An opacity slider on the preset's own value is null. While Settings is open, each theme keeps the corners, fade delay, auto-hide and opacity it had when you left it; a theme not visited yet starts from its defaults. Re-selecting the active preset keeps overrides. **Reset to theme defaults** returns the current theme's own values, and resets intensity and the accent when editing the global color.
- **Done** commits the live preview. **Cancel** and closing restore the prior appearance. See [settings migration](PiPlay_Product_Engineering_Spec.md#126-settingsservice) and [contrast requirements](PiPlay_Product_Engineering_Spec.md#20-accessibility-and-usability).
