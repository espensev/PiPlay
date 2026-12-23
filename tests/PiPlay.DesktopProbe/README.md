# PiPlay desktop probe

Runs the real app in the real browser, on a desktop that is never shown. It clicks and types through window messages, so it can check what unit tests and off-screen renders cannot: focus, popups over the page, dialogs, the Popout's window and playback. Most scenarios use live YouTube. Those that begin with `offline` use a page of the probe's own.

```powershell
.\tests\PiPlay.DesktopProbe\Run-DesktopProbe.ps1 -Scenario popout -Out <dir>
```

## What it may do to a player

- **Reading is always allowed.** The recorder listens in every page and changes nothing.
- **A live player is touched in one way only,** through `Send` in `Inputs.cs`. The page asks and acts in the same script turn: the address and player agree on a known target, neither ad flag is present, and the video has played and is ready. A stream also needs explicit DVR support. Otherwise the log says `NOT SENT` and why, and what hangs on it counts as `NOT TESTED`, never as passed or failed.
- **No speed, no key and no press on YouTube's own controls on a live page,** because those cannot be asked for in the same turn. The probe refuses mouse presses and keys directed at a live browser window. It calls the native PiPlay handler for view changes. Trusted clicks, double clicks and keyboard input on the overlay run offline.
- **Never an ad class,** nor any other function or property of the player.
- **Everything else is offline.** What PiPlay itself does to a page stays as it is: that is what the probe tests.
- `live-back` and `live-far` are the only scenarios that seek in a live stream, with the same questions asked. They measure how to bring one back.

## Scenarios on live YouTube

| Scenario | Checks |
|---|---|
| `popout` | Pop out, pin, Focused view, all six controls present, switch back and return playback |
| `view` | The view button, its tooltip and the Source card name the view that is shown, and the top bar and the Focused buttons take turns. The probe makes the page refuse the Focused view, drop its buttons, hang and be busy. It also goes to the next video, to a channel and back, and switches views while a page loads |
| `fail` | Each way the Popout can fail to play: the exact line, what its button does, and **Bring video back** from there, timed. An address outside YouTube, no network, no answer, a page that is stuck, hangs or crashes, a browser that does not start |
| `hide` | How long the top bar and the Focused buttons stay after the pointer stops, for each hide delay, and after a click on Pin |
| `shorts` | A Short stops in the Source, carries its position over and plays on after the return |
| `settings` | Preview, tabs, cards and sliders, Cancel, Reset, Done. Then pictures of each theme at an accent intensity of 100, with the Popout's bar |
| `controls` | Where the keyboard is in every dialog and after it, also after a real reset and a real clearing of the browser data; a press that slides off a button; a color that is only half typed |
| `profiles` | The profile panel by mouse and keyboard, and each profile's own window |
| `panel` | The panel's edges: a resting pointer, Enter held down, F6, moving and minimizing the window, switching to the Popout |
| `window` | Address box, Pop out button, Source card, and a browser crash with a Popout open, then Retry |
| `race` | The Source stays silent when the Popout opens before the first frame, by a quick press and by Auto, also if YouTube starts its video again; it plays with sound after every way back |
| `start` | With Auto on, PiPlay pops the last video out as it starts (review L-66) |
| `position` | A video never gets the time of the one before it: a recommendation, **Next** and a Short in the Popout, a quick return, a quick press and Auto. A live stream has other clocks and counts by its distance to the live picture. The first pause in the Popout holds |
| `watch` | What YouTube does by itself after a video has begun to play: no change of speed, sound or pause may come, because PiPlay takes one for somebody's pick. And ContentLoading comes before the first frame |
| `live` | A stream goes out for some seconds and comes back at the live picture: from a page that has been open for a while, from one that has just begun, and by Auto, three times. Compare the launch timestamp with the stream clock and check the distance to the live edge. The clocks of a stream differ by its kind: `live` takes one older than 13 hours in which viewers may go back, `live-locked` one in which they may not, `live-young` a younger one |
| `live-long` | The Popout has a stream for almost three minutes, on two streams and from a page two minutes behind the live picture. The main window goes on where the Popout was, although its page has stood still and does not know how far the live picture has gone |
| `live-back` | No checks, but numbers: what a time in the address does to a stream, and six ways to bring one back, side by side. Also `live-back-locked` and `live-back-young` |
| `live-begin` | No checks, but a table: where YouTube begins a stream at its plain address, at the live picture or hours before it. In the main window with and without the recorder and with Auto, and in bare browsers without PiPlay, new and used |
| `live-far` | No checks, but numbers: how does a page that has stood paused and hidden for almost three minutes, as PiPlay leaves it, get to the live picture of now? By itself, by the player in two ways, and by the element |
| `ad` | A video that comes back while the Source shows a real ad: the ad is left alone, the position follows it. First with an address without a time, then from 60 seconds; `real-ad` and `real-ad-60` run one of them |
| `begin` | A position waits while YouTube starts a video on a slowed line, and through an ad if one comes. It only watches, and tells what a press on the bar would have hit |
| `picked` | Another video is picked and popped out or closed at once, a pause before PiPlay's first look, YouTube Music with its player page closed, and a clip |
| `small` | The Focused view's buttons in the smallest Popout with large text |
| `locked-retry`, `locked-continue`, `locked-cancel` | PiPlay starts while another program has `settings.json`: the question, each answer to it, a second launch meanwhile, and what is left in the file |
| `changed` | Another program edits `settings.json` while a pinned Popout lies over the main window: the message comes once and in front, and the edited file stays. Once that file is deleted, PiPlay saves again |
| `emptied` | Another program empties `settings.json` and still has it open while PiPlay closes. PiPlay then starts again, on the same data: the profiles are there, and it asks nothing |

## Offline scenarios

`offline` runs all of these but the last. A video comes back at 200 seconds and 1.5 times the speed. What somebody picks meanwhile has to stand; otherwise both have to be there.

| Scenario | Checks |
|---|---|
| `offline-inputs` | A harmless counter verifies that the input guard rejects unknown or stale IDs and each ad flag. |
| `offline-presses` | Before anything has played: the bar, a key, a pause, an ad that comes late, a press that the page does not take (it counts), one on something that lies over the bar (it does not), and presses that move nothing (Home and End on the page, arrows on the volume and in the menu, a right click) |
| `offline-jumps` | A jump that PiPlay does not know, such as a line of the transcript: between its look and its write, right after the write, while it buffers. And the page itself taking the place back |
| `offline-speeds` | The speed menu by mouse and by Enter, its slider by arrow key and dragged for two seconds, Shift+period on a US and a Norwegian keyboard |
| `offline-loads` | A return that loads a page: nobody picks, it plays on before the page has finished loading, or a time or a speed is picked before that |
| `offline-pauses` | A paused video comes back and stays paused: also when an ad begins just as PiPlay pauses it, and when somebody opens the full screen meanwhile. M as the page has loaded stays. A page that hangs for seven seconds gets everything afterwards |
| `offline-ads` | An ad in the main window when a Popout closes: left alone, then the position follows; another video opened meanwhile; popped out again meanwhile. One that was popped out during an ad and paused in the Popout is played by hand after the return, by button, key or Skip. And the sound comes back when a pop-out fails after somebody has changed the volume |
| `offline-moves` | Another video in the Popout or in the main window, whose player follows late: the old time never goes along |
| `offline-streams` | Live streams of all three kinds, out and back: at the live picture, ten minutes behind it, and with an ad in either window. During an ad the player tells of the ad, for a moment after it too, and then the stream goes on further ahead. Somebody presses LIVE as soon as PiPlay has written the place, or just as an ad ends. And YouTube begins the main window's page hours behind, so that the live picture lies beyond the end of its element, or the Popout lasts for three minutes, in which the page that stands still does not hear how far the live picture has gone |
| `offline-live` | Unplayed streams and the first whole second, with a paused return at a different position |
| `offline-edge` | The Popout runs 165 seconds past the Source’s last known live edge, at the edge and two minutes behind |
| `offline-app` | Pages that do not stop their video, start it again, go on giving it another name, or have no player |
| `offline-popout` | The scenario `popout` with overlay clicks, a slide off Close, Space, keyboard focus through Settings and double clicks on both view buttons |

Most take 20 to 45 seconds; `race`, `position`, `ad` and `picked` up to 120, `begin` and `watch` 200, `view`, `fail` and `hide` two to four minutes, `live-begin` and `live-far` three to four, `live`, `live-back` and `offline` up to eight, `live-long` ten to fourteen. The exit code is the number of failed checks. Pictures and `log.txt` land in `-Out`.

A failing check prints the record that led to it: every document, the player's own video, ads, ready state, both clocks, seekable range and speed; every seek, change of speed, play and pause; every real press and key with its target; and what PiPlay still wants to write and has written. `record.txt` holds that record for the whole of every run. Every live run also ends with the ads that were over in it: how long each showed, where the video stood meanwhile and went on, and what PiPlay said then.

## Limits

- Review aid, never release evidence. It uses the network and needs the WebView2 runtime, the Visual C++ build tools and permission to create symbolic links (Developer Mode).
- The offline page does what was measured on YouTube, in the order in which it was measured. It is a model: what YouTube does beyond that, only a live run can show.
- It runs the Default channel with a fresh data folder. Do not run two at once, or beside a development copy of PiPlay. A Stable copy is unaffected.
- The probe stops if it cannot create the muted browser. Each run uses a unique profile. Only the restart inside `emptied` opens its own data again. The cookie question is pre-answered with "decline" in the throwaway profile.

## How it works

- WebView2 starts its browser on the normal desktop, which then rejects the window ("Invalid window handle"). `Run-DesktopProbe.ps1` therefore builds a folder of links to the installed runtime with a stand-in `msedgewebview2.exe` that starts the real one on the hidden desktop.
- WPF asks Windows for the pointer and the button state. A hidden desktop has no pointer, so the probe answers `GetCursorPos` itself, in its own process only.
- Messages go to the window that has captured the mouse, or else to the one under the pointer. The real routing by Windows is assumed, not tested.
- A thread begins with the keys that somebody holds on the real keyboard at that moment, and on the hidden desktop they never come up. The probe lets go of them before it presses a key, and says so.
- The offline page answers every request inside the app (`WebResourceRequested`), and the browser cannot look up a name. Every line of such a run says `OFFLINE`, and its videos are called `OFFLINE0001` and so on. Presses and keys come through the browser's own input, so the page cannot tell them from a visitor's.
