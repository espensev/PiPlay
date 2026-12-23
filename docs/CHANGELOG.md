# Changelog

## Unreleased

- A jump or speed you pick while a video comes back stays put. A late page load no longer takes you back again. The sound returns even if PiPlay checks the page between restoring sound and starting playback.
- Closing the Popout keeps a paused stream at the place you chose. Changing speed works even while the main window waits for the stream to catch up.
- If Focused loses a button or cannot move the window, Standard comes back with a way to retry. The card in the main window shows which view is open.
- A button pressed with Space releases when it loses focus. Settings keeps the last complete color while you type.

- Saving a profile suggests a short name and lets you pick its color. With a Popout open, you choose whether to remember its window and pin.
- You can point the active profile at the page you are on with "Update instead", keeping its color and settings.
- Edit profile shows each Popout choice as buttons, names your default, and can delete the profile.
- Profiles open in a panel with a button that names the active one. Each row shows what the profile opens, and the "..." menu is gone.
- Picking the active profile opens it again. Arrow keys now only move the highlight; Enter or a click opens, and F2 edits.
- The star is filled when the open page is saved, and then edits that profile. Home can no longer be saved.
- A profile with its own window now remembers where you leave its Popout. Closing it no longer changes where other videos open.
- Opening a profile without its own window moves the Popout back from another profile's window to your default one.
- Settings has a new layout: underlined tabs, theme cards that show each theme's corners and see-through level, picture cards for the Standard and Focused views, and a switch for hiding the top bar.
- Screen readers announce the Settings tabs as tabs, with their position. They called them radio buttons.
- Settings has a Cancel button, which does what closing does. Reset to theme defaults moved to the bottom left and no longer shows on the Privacy tab.
- In Settings, trying another theme and coming back keeps your corners, hide delay, top-bar choice and opacity. Switching used to reset them.
- A selected card stays readable when the accent is a very pale color of your own.
- The hide delay can be set while Focused is chosen. It times the Focused view's buttons, but Settings had it greyed out.
- Popping out a Short stops it in the main window and keeps its position. It could keep playing there, with sound.
- Bringing a video back while YouTube shows an ad leaves the ad alone. When it is over, the video goes on where the Popout was.
- What you pick while a video comes back stays: a time, a speed, the sound or a pause, also by keyboard and before the page has finished loading.
- The Popout title no longer starts with YouTube's unread notification count.
- Focused view works again. YouTube blocked the way PiPlay added its controls, so a Focused Popout kept the top bar.
- Focused view now adds only the video title and one row of window buttons: Save as profile, Settings, Standard view, Pin, Expand and Close. Play, seek, volume, captions and next are YouTube's own.
- The Popout top bar has Save as profile and Settings again, with new icons. A narrow Popout drops them, then the Fade eye, to keep the title readable.
- The Popout title ends in an ellipsis when it is too long, and hovering the top bar shows all of it.
- Save, Done and the other colored buttons have readable labels. The text was near-white on a light color.
- A main button that cannot be used yet keeps a readable label instead of fading out.
- Pop out video is off when the page has no video, and its tooltip says "Open a video first".
- An empty address box says what it takes: "Search YouTube or paste a link". It stays empty on YouTube's home page.
- YouTube changing the address of its page no longer overwrites or mixes with what you are typing in the address box.
- After Escape in the address box, Ctrl+L, F6 and Alt+D work straight away. They did nothing until you clicked.
- While the video plays in the Popout, the address box says so and no longer shows the address of the hidden page.
- The card in the main window also shows the Popout's view and whether it stays on top. Bring video back now comes first.
- When the video is already saved, the card offers Edit profile, and the Popout's star is filled in the top bar and in Focused view.
- Opening or closing a Popout re-fits the header. At some window widths the address box was cut off until the window was resized.
- In Settings, picking the same accent again after "Reset to theme defaults" shows it. It kept showing the default.
- In Settings, moving Intensity after choosing a theme keeps the accent of that theme. The app showed the old accent until Done.
- Text in the address box and in dialog fields starts one theme padding from the edge. It was two.
- The color picker marks the color in use. A color of your own gets its own swatch, and the hex field sits beside R, G and B.
- A video no longer starts at the time of the one before it. With Auto on, that happened to nearly every video you picked. It also happened when you picked another video in the Popout and closed it at once, and after a Short opened there.
- With Auto on, a video whose link names a start time pops out at that time. It often started from the beginning.
- A live stream pops out at the moment you were watching, and comes back to the Popout's. On a stream that had run for more than 13 hours the Popout opened 12 hours behind. The main window could stand still, or come back behind by as long as the Popout had been open.
- An ad no longer hides where the video stood. Popping out or closing the Popout during an ad took the ad's own time.
- The first pause in a Popout holds. PiPlay started the video again.
- The main window stays silent while the Popout has the video. YouTube sometimes started the video there again, with sound for up to a second.
- Pop out video tries for about a second to stop the video in the main window. It gave up after one attempt, and Auto then skipped that video.
- When PiPlay finds no video on a profile's page, a line above the page says why nothing popped out. PiPlay now waits five seconds for the video, instead of two.
- Pop out video works on a clip. It opens the whole video where the clip is, and closing the Popout shows that video in the main window.
- With very large Windows text and a very small Popout, the Focused view keeps only Standard view, Pin and Close. Its six buttons covered all of YouTube's progress bar.
- Screen readers read the error under a field in the profile dialogs when it appears.
- On YouTube Music, Pop out video takes the song that is playing, also after you closed its page. It could open the song before. On the page of a playlist it opens that playlist.
- Your profiles and settings are no longer lost when another program has the settings file open as PiPlay starts. PiPlay waits a moment, then asks whether to try again or go on without them. PiPlay keeps a valid file you put back or edit while it runs. It warns once for each version. Restart to use that file, or remove it to resume saving a previously loaded copy. A session running without a readable copy stays read-only until restart or a confirmed reset.
- PiPlay can recover a complete save left beside a missing or damaged file, even after a failed reset. A profile change that failed to save stays undone after a restart. If another damaged file immediately replaces the first, PiPlay asks how to continue.
- Editing or deleting a profile, Done in Settings and Reset app state say so when PiPlay cannot save. They looked done.
- A message or question of PiPlay no longer opens behind a pinned Popout.
- When a video does not come back as it was in the Popout, a line above the page says so and names the time. It only stood in the log.
- When the browser does not start, PiPlay says what to do about it. It showed the browser's own error text.
- The Settings button works again right after Reset app state.
- Clear browser data no longer keeps a theme you were only trying out in Settings.
- The Popout's view button and the card in the main window name the view you see. They said Focused also when YouTube's page did not let it open.
- When the Focused view does not open, or goes away, the Popout's top bar comes back and a line offers to try again. The next video tries by itself.
- The Focused view's buttons no longer stay over the video when the top bar is back.
- When the Popout cannot play, a line says why, with a button to reload or to bring the video back. That covers a page that does not load, crashes or hangs, YouTube not answering, and a browser that does not start.
- Bring video back is quick when the Popout's page does not answer. It waited five seconds for it.
- The Popout's top bar hides one hide delay after the pointer stops. It took up to twice as long.
- After a click on a button in the Popout's top bar, the bar hides again. It stayed until you clicked the video.
- A double click on the Popout's view button switches once. Its second click could switch back, or turn off Fade.
- The Pin button in the Focused view follows the pin of a profile that you open.
- Accent intensity above 50% now has an effect you can see. The accent spreads over the title bar, the frame around the page, the card in the main window, the head of Settings and the Popout's top bar. Up to 50% nothing changes.
- The Settings tabs, the buttons on the Privacy tab and the Dismiss button above the page have the size of the chosen theme.
- The thin line before the Settings button can be seen.
- At a display scale of 125, 150 or 175%, the lines along title bars, messages and rows of buttons and around the Popout are sharp.
- A color you have only half typed no longer switches Done or Save off. The last whole color stays in use, and the field shows it again when you leave it.
- The color picker names what is wrong with a typed color. It also says when PiPlay paints a very dark color lighter, and shows that color.
- The arrow keys move the mark on the color disc, with Ctrl in bigger steps. A screen reader says where it is.
- Every button, card and switch gets a little smaller while you press it, by mouse, Space or Enter.
- You can see which control has the keyboard. On theme and view cards, choices in a row, the top-bar switch, Custom and an empty profile panel it hardly showed.
- Settings, questions and messages open with the keyboard on a control. A question starts on Cancel, and the close button comes last.
- Questions and messages have their buttons in a footer, like the profile dialogs.
- After a dialog the keyboard is back on the button that opened it. Reset app state, Clear browser data and a pop-out that failed lost it.
- Holding Enter a moment too long no longer answers the dialog it just opened, and holding Escape no longer closes Settings behind a question.
- A double click on the star in Focused view opens Edit profile once. It opened twice.
- An opacity slider put back on the theme's value follows the theme again.
- When the idle opacity is above the one in use, Settings says which value applies.
- The note on the card in the main window has the theme's text color. It was amber in every theme.
- Once all suggested profile colors are taken, PiPlay suggests the one the fewest profiles have.

## 0.16.3 — 2026-12-03 (build 47)

- With PowerToys FancyZones' "Move newly created windows to the current active monitor" option on, the Source Window now stays on the display it was closed on when PiPlay starts. FancyZones moved it to the display the pointer was on; 0.16.2 was meant to stop that and did not.
- With the same FancyZones option on, a Popout that opens at a saved position now stays on that display. FancyZones could move it to the display the pointer was on.
- Switching Pin on or off re-fits the header straight away. Before, switching Pin on at some window widths cut off the address box until the window was resized.

## 0.16.2 — 2026-11-30 (build 46)

- This build was meant to make PiPlay open on the display it was closed on when you are working on another display as it starts. It does not. Where another program moves new windows (seen with PowerToys FancyZones and its "Move newly created windows to the current active monitor" option), the Source Window still opens at its saved position and can then be moved to the display the pointer is on. Corrected 2026-12-02.

## 0.16.1 — 2026-11-30 (build 45)

- A pinned Source window keeps the app icon and the full profile name at narrow window widths. The "• Pinned" hint now steps away first when the header gets tight; the pin button still shows the pinned state.

## 0.16.0 — 2026-11-30 (build 44)

- **Profiles behave predictably:** A profile's Pin now applies to the video Popout only; the Source Window keeps its own Pin no matter which profile is active. Saving a profile without an open Popout no longer copies the global Popout Pin and placement into it: new profiles leave both unset, and overwriting keeps what the profile already had. Editing the address of the active profile now takes effect in the Source Window right away, and selecting a profile without its own saved placement no longer moves an open Popout. Overwriting a profile by saving onto its name keeps its place in the list instead of moving it to the end.
- **Honest profile prompts:** Saving over an existing profile name now asks "Replace profile?", and renaming a profile onto an existing name asks whether to replace it. The save-profile star and its menu item are disabled with the reason "Open a video to save a profile" while the current page (or, with a Popout open, the Popout's address) is not a video, playlist or channel page, instead of opening a message box. In the profile dialogs, validation messages now sit directly under the field they concern, clear as soon as you change that field, move focus back to it, and are read out by screen readers. The Edit Profile position row shows both the position and the size ("Popout position and size: 1200 × 675 at 240, 120"), and its Reset button is disabled while nothing is saved.
- **Recovery when the browser fails:** If the browser component stops working after startup, the recovery panel with Retry appears and Source commands are disabled instead of silently failing. Only failures that take the page down show it (the browser's own process stopping, or the page's); other process exits recover on their own. Retry restarts the browser and goes back to the page the Source was on; when the browser's process stopped, an open Popout is closed and its video brought back first. A Popout whose page crashes reloads it once.
- **Toggles work for everyone:** Toggles now respond when switched by assistive tools and automation, not only to mouse clicks: Pin, Auto, Fade, the Popout view switch, and every Settings tab, theme card, and option chip act the same however they are switched. Turning Fade off no longer disables the idle dimming of the Popout: when a lower idle opacity is set, the Popout still eases down after inactivity, and moving the "In use" opacity slider shows the change on a resting Popout. Selecting a profile no longer turns Fade back on in an open Popout. A profile that explicitly saved Fade off still applies.
- **Settings and dialogs:** Settings fits on screen again: the dialog is taller and the Appearance tab no longer scrolls its accent slider, corner chips, and color picker below the fold on any theme. The Focused overlay default moved to the Popout tab where it belongs, and the reset button sits next to the tabs since it resets settings on several tabs. One line under the Settings tabs now explains the whole dialog: changes preview live, Done keeps them, and closing Settings undoes them. Clicking the theme card that is already selected no longer discards your adjustments. The reset button's tooltip now states its full scope: accent, intensity, corners, hide delay, top-bar auto-hide and opacity. With the Focused overlay chosen as the default, the hide-delay chips and the top-bar auto-hide switch are disabled with a note that Focused Popouts show overlay controls instead of a top bar. The blank row under the accent color picker is gone; it only takes space while a color warning is showing. The accent picker's recovery button restores the color you had before the invalid entry instead of replacing it with the global default. Reset app state now asks for confirmation with a red, clearly destructive button, matching what it does (it deletes every saved profile).
- **A slimmer Popout top bar:** The video Popout's top bar dropped its Save and Settings buttons; both remain in the Focused overlay, and the top bar keeps more room for the video title. A switched-on Pin button keeps its color while the pointer is over it.
- **A header that always fits:** The header keeps the address box usable at every window width and theme density. It now collapses in steps chosen from the space the header actually needs instead of fixed width breakpoints, so the address box never shrinks below a readable width and the caption buttons always stay inside the window. The steps are re-checked when the theme changes, so a denser theme never covers the address box. The header brand always reads "PiPlay". A deployed Stable copy shows a small "Stable" tag next to the brand (with the full version title as its tooltip) instead of stretching the header with the long channel title.
- **Readable at every accent intensity:** Toolbar icons stay readable on the colored title bar at every accent intensity. Hovered and pressed buttons pick a label color for their own fill, and destructive buttons use a label that is readable on their red fill. Small accent text (the pinned hint, selected theme chip and selected dropdown item) uses a brighter, text-safe accent. Highlighted menu items, the selected dropdown item and the scrollbar thumb are easier to see on every theme. A checked theme chip now shows a keyboard-focus ring distinct from its checked border, and the Popout's top bar no longer hides itself while keyboard focus is inside it.
- **Fewer options, clearer words:** The corner choices are Theme, Square and Round; the Small option is gone, and a saved Small corner now follows the theme. Wording was cleaned up throughout: the Settings tab is just "Popout", saving a profile is always "Save as profile", "Clear active profile" became "Deselect profile", the profile list explains that selecting a profile opens it, the accent intensity tooltip no longer overstates what the dial does, "Auto-hide timing" became "Hide delay", theme cards no longer show an opacity percentage the Popout does not rest at, the Popout's Fade tooltip states the next action, and the picker's recovery button says "Restore previous color". The "PLAYING IN VIDEO POPOUT" badge above the card title is gone; the title already says it.
- **For the build:** Building PiPlay with no arguments now performs a plain build: it leaves the version stamps alone, stops no running copy, and prints the stage, configuration, stamp handling, process handling and output folders before doing anything. Publishing and releasing remain explicit stages. Removed the unused Compact player code; playback is unchanged.
## 0.15.1 — 2026-11-29 (build 43)

- The Source card follows the playing track through profile selection and playlist advances. Bring video back checks the current Source page, and Auto can be switched off during playback.
- Video and playlist profiles wait for their destination. An open Popout applies the selected profile’s Fade, presentation, Pin, and placement. Standard view persists across track changes.
- Edited channel links and shared Mix links retain their destination. A failed quick-save restores the previous profile selection and list.
- Bring video back identifies the returning item by its video and playlist, not only by its address, so the Source lands on the right page after the Popout moves on.

## 0.15.0 — 2026-11-29 (build 42)

- **Obsidian Stage UI redesign:** Consolidated `MainWindow` into a unified `52 DIP` Studio Deck header with a Live Stage Monitor card in the Popout placeholder, added the `#E24A5B` Crimson accent preset and `#05070B` `PopoutHudBackground` token, upgraded `SettingsWindow` to a 3-tab segmented inspector (`Appearance` / `Stage` / `Privacy`) with `Reset to preset`, labeled `AccentColorPicker` RGB/HEX channels, and applied elevation-aware popup shadow margins.
- **Popout fast auto-hide & live controls:** Tightened Fade delay presets to `700 / 1200 / 2200 ms`, added a `280 ms` pointer-leave fast-hide timer and `38 DIP` HUD strip with live `Standard ↔ Focused` toggle and 1-click `Save Profile`, reduced collapsed Popout resize inset to `6 DIP`, unlocked schema `3`/`4` fade preferences on schema `5` upgrade, and stopped persisting `FadeEnabled = false` from Popout session toggles.
- **Profile & playlist reliability:** Preserved `index` and `start_radio=1` in YouTube target URLs, kept Profile commands active while Popout is open, prefilled stage titles with non-empty validation in scrollable `Prompt` dialogs, captured Popout `Topmost`/`Bounds` on quick-save and in `Edit Profile`, launched/retargeted Popout directly on Profile selection, and raised YouTube popup/overlay containers above `Focused` `#movie_player`.
- An exact-source Stable publish now proves, before the test lane, that the source commit is already on origin's main line, so a Stable build can no longer be cut from an unmerged branch.

## 0.14.1 — 2026-10-25 (build 41)

- **Bring video back** after starting a Mix or playlist on the same video in the Popout now opens the Source in that Mix or playlist instead of seeking the bare video and dropping the queue.
- A second launch waits for the running PiPlay to acknowledge its link. The link is applied once even while the running window is briefly busy, and a launch that gets no answer says PiPlay did not respond instead of dropping the link silently.
- Clear browser data is unavailable, with a reason, while a Popout is still opening or returning, and a Popout launch overtaken by Clear browser data or closing PiPlay rolls back instead of opening.
- Expanding the Popout covers the whole monitor, taskbar included, in every corner style; the chrome strip, video edges, and YouTube's control bar are no longer cropped.
- A window restored onto a monitor with a different display scale keeps its saved size instead of being rescaled.
- Reconciles the 0.14.0 Stable build, which was cut from a branch that predated the changes above, with the main line; 0.14.0 is superseded.

## 0.14.0 — 2026-10-19 (build 40)

- `PiPlay.exe --help`, `-h`, and `/?` show native usage and exit before normal startup; command-line launch targets remain limited to values accepted by the shared YouTube parser.
- Refreshed the `sharp-dark`, `minimal`, and `soft-glass` theme palettes with distinct temperature/elevation hierarchies, live `AccentSubtle` selection tokens, and side-by-side Settings preset cards.
- Improved profile identity and workflow: quick-saving a new profile auto-seeds a distinct curated accent, active profiles can be cleared from the profile menu, canceling or aborting Edit Profile restores the live accent preview, and Popout launches honor matching profile `Topmost`, `FadeEnabled`, and `Placement` overrides.
- Removed Popout edge borders in borderless/auto-hidden/focused/rounded states via `RoundedWindowRegionPolicy.ShouldShowPopoutEdgeBorder`, switched borderless Popout letterboxing to pure black and Source letterboxing to neutral `AppBackgroundWash`, added 6 DIP resize insets when the Popout strip collapses, and enabled full-monitor maximize (`useWorkArea: false`) for `PlayerWindow`.
- Refined the Focused DOM overlay (`:focus-visible,:active` attention gating, distinct muted/restore icons, zero-volume unmute recovery, immediate seek fill), added `DarkSlider` and `DarkCheckBox` control styles with keyboard focus rings, and fixed non-primary taskbar and mixed-DPI window placement math.
- Hardened the build/release pipeline and test suite: synced `build-info.json` and `VERSION_TABLE.json` into release archives prior to latest-snapshot promotion, removed uncalled production shims, added `ContrastBrushConverterTests`, wired real Focused DOM `buildRoot()`/`configure` execution into the Node VM harness, and wired behavioral PowerShell lock/swap/metadata test harnesses into `dotnet test`.

## 0.13.2 — 2026-08-23 (build 39)

- The deployed UI smoke now isolates browser/app data, captures the foreground PiPlay HWND in the correct mixed-DPI coordinate space, and fails closed on blank or uniform frames.

## 0.13.1 — 2026-08-23 (build 38)

- Playlist-only launches start the adopted first playable item at the beginning instead of inheriting an unrelated miniplayer, preview, or playlist-URL timestamp.
- Project guidance and the Stable release path are slimmer: one local CI command, an explicit machine-local deployment root, and no single-file/self-contained packaging.

## 0.13.0 — 2026-08-20 (build 37)

- Playlist-only pages can launch the first rendered playable item; return preserves the current video and playlist/mix context.
- Normal Popouts retain `RD...` mix/radio queues. Compact builders omit auto-generated lists; malformed list IDs fall back to one video with a non-blocking reason.
- Profile accents reach the Source/Popout letterbox, Source background wash, profile-row wash, and 1 px Popout identity edge. Intensity `0` removes shared background/edge reach while retaining primary-action identity.
- Source title wash extends through the washed background.
