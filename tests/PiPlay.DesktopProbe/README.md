# PiPlay desktop probe

Runs the real app, with the real browser on live YouTube, on a desktop that is never shown. It clicks and types through window messages, so it can check what unit tests and off-screen renders cannot: focus, popups over the page, dialogs, the Popout's window and playback.

```powershell
.\tests\PiPlay.DesktopProbe\Run-DesktopProbe.ps1 -Scenario popout -Out <dir>
```

| Scenario | Checks |
|---|---|
| `popout` | Pop out, pin, Focused view, its buttons, keyboard place behind a dialog, bring back |
| `view` | The view button, its tooltip and the Source card name the view that is shown, and the top bar and the Focused buttons take turns. The probe makes the page refuse the Focused view, drop its buttons, hang and be busy. It also goes to the next video, to a channel and back, presses while a page loads, and double-clicks both view buttons |
| `fail` | Each way the Popout can fail to play: the exact line, what its button does, and **Bring video back** from there, timed. An address outside YouTube, no network, no answer, a page that is stuck, hangs or crashes, a browser that does not start |
| `hide` | How long the top bar and the Focused buttons stay after the pointer stops, for each hide delay, and after a click on Pin |
| `shorts` | A Short stops in the Source, carries its position over and plays on after the return |
| `settings` | Preview, tabs, cards and sliders, Cancel, Reset, Done |
| `controls` | Where the keyboard is in every dialog and after it, also after a real reset and a real clearing of the browser data; a press that slides off a button; a color that is only half typed |
| `profiles` | The profile panel by mouse and keyboard, and each profile's own window (needs the profile panel) |
| `panel` | The panel's edges: a resting pointer, Enter held down, F6, moving and minimizing the window, switching to the Popout (needs the profile panel) |
| `window` | Address box, Pop out button, Source card, and a browser crash with a Popout open, then Retry |
| `race` | The Source stays silent when the Popout opens before the first frame, by a quick press and by Auto, and when its video starts again; it plays with sound after every way back. A page that does not stop its video |
| `start` | With Auto on, PiPlay pops the last video out as it starts (review L-66) |
| `position` | A video never gets the time of the one before it: a recommendation, **Next** and a Short in the Popout, a quick return, a quick press and Auto. The first pause in the Popout holds |
| `ad` | A video that comes back while the Source shows an ad: the ad is left alone, the position follows it. With a mark set by the probe, then with a real ad when one comes. `real-ad` runs that last part alone, on up to five pages, and logs the place that the player tells for the video during the ad. `real-ad-60` does so with videos that start at 60 seconds |
| `begin` | The first moments of up to 18 page loads: PiPlay's own scripts read and set the time every millisecond. They read no other time than the video's start, and the first time that is taken holds |
| `picked` | Another video is picked and popped out or closed at once, a pause before PiPlay's first look, YouTube Music with its player page closed, a player that gives another name than the address, and a clip |
| `small` | The Focused view's buttons in the smallest Popout with large text, and the line that says why a profile did not pop out |
| `locked-retry`, `locked-continue`, `locked-cancel` | PiPlay starts while another program has `settings.json`: the question, each answer to it, a second launch meanwhile, and what is left in the file |
| `changed` | Another program edits `settings.json` while a pinned Popout lies over the main window: the message comes once and in front, and the edited file stays |

Most take 20 to 45 seconds; `race`, `position`, `ad` and `picked` take up to 90, `begin` 200, and `view`, `fail` and `hide` two to four minutes. The exit code is the number of failed checks. A line `NOT TESTED` names a check that YouTube gave no occasion for. Pictures and `log.txt` land in `-Out`.

## Limits

- Review aid, never release evidence. It uses the network and needs the WebView2 runtime, the Visual C++ build tools and permission to create symbolic links (Developer Mode).
- It runs the Default channel with a fresh data folder. Do not run two at once, or beside a development copy of PiPlay. A Stable copy is unaffected.
- The browser is muted. The cookie question is pre-answered with "decline" in the throwaway profile.

## How it works

- WebView2 starts its browser on the normal desktop, which then rejects the window ("Invalid window handle"). `Run-DesktopProbe.ps1` therefore builds a folder of links to the installed runtime with a stand-in `msedgewebview2.exe` that starts the real one on the hidden desktop.
- WPF asks Windows for the pointer and the button state. A hidden desktop has no pointer, so the probe answers `GetCursorPos` itself, in its own process only.
- Messages go to the window that has captured the mouse, or else to the one under the pointer. The real routing by Windows is assumed, not tested.
