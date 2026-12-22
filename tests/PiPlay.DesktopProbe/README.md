# PiPlay desktop probe

Runs the real app, with the real browser on live YouTube, on a desktop that is never shown. It clicks and types through window messages, so it can check what unit tests and off-screen renders cannot: focus, popups over the page, dialogs, the Popout's window and playback.

```powershell
.\tests\PiPlay.DesktopProbe\Run-DesktopProbe.ps1 -Scenario popout -Out <dir>
```

| Scenario | Checks |
|---|---|
| `popout` | Pop out, pin, Focused view, its buttons, keyboard place behind a dialog, bring back |
| `shorts` | A Short stops in the Source, carries its position over and plays on after the return |
| `settings` | Preview, tabs, cards and sliders, Cancel, Reset, Done |
| `profiles` | The profile panel by mouse and keyboard, and each profile's own window (needs the profile panel) |
| `panel` | The panel's edges: a resting pointer, Enter held down, F6, moving and minimizing the window, switching to the Popout (needs the profile panel) |
| `window` | Address box, Pop out button, Source card, and a browser crash with a Popout open, then Retry |
| `race` | The Source stays silent when the Popout opens before the first frame, by a quick press and by Auto. It can fail now and then (review L-65) |
| `start` | With Auto on, PiPlay pops the last video out as it starts (review L-66) |

Each takes 20 to 45 seconds. The exit code is the number of failed checks. Pictures and `log.txt` land in `-Out`.

## Limits

- Review aid, never release evidence. It uses the network and needs the WebView2 runtime, the Visual C++ build tools and permission to create symbolic links (Developer Mode).
- It runs the Default channel with a fresh data folder. Do not run two at once, or beside a development copy of PiPlay. A Stable copy is unaffected.
- The browser is muted. The cookie question is pre-answered with "decline" in the throwaway profile.

## How it works

- WebView2 starts its browser on the normal desktop, which then rejects the window ("Invalid window handle"). `Run-DesktopProbe.ps1` therefore builds a folder of links to the installed runtime with a stand-in `msedgewebview2.exe` that starts the real one on the hidden desktop.
- WPF asks Windows for the pointer and the button state. A hidden desktop has no pointer, so the probe answers `GetCursorPos` itself, in its own process only.
- Messages go to the window that has captured the mouse, or else to the one under the pointer. The real routing by Windows is assumed, not tested.
