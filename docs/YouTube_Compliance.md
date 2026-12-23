# YouTube usage and compliance policy

Engineering boundary, not legal advice. Anchors: `YouTubeDomBridge`, `NavigationPolicy`, `PlayerFirstSurfaceProtocol`, `PlayerSurfaceDragProtocol`.

## Allowed surface

PiPlay displays real YouTube pages through WebView2 and adds native window behavior. YouTube owns login/session, playlists, mixes, captions, settings, quality, branding, and ads. PiPlay may read/apply local playback state, transfer playback to its native Popout, and add the optional Focused view over the real `/watch` page. It does not proxy, extract, replace, or re-host media.

Focused is best-effort and reversible. It adds the video title and PiPlay's window buttons, no playback control, and its page script never writes to the video or clicks YouTube's controls (`YouTubeDomBehaviorTests`). It uses `object-fit: contain`; nonmatching ratios letterbox rather than crop. Empty overlay pixels pass input. Native YouTube controls, branding, settings, quality, captions, fullscreen, ad UI, disclosures, links, and Skip controls remain reachable. Selector or injection failure withdraws the overlay and leaves the native recovery strip usable.

## Prohibited behavior

Do not download, rip, copy offline, proxy, extract, or re-host media; block, skip, accelerate, or hide ads; change monetization; bypass DRM, age, region, login, or playback restrictions; remove required controls/branding; or inspect/store Google/YouTube credentials.

While YouTube reports `ad-showing` or `ad-interrupting`, custom code must not write `currentTime`, call the player's `seekTo`, change playback rate, invoke Next, or issue another skip-capable action. Only one of PiPlay's scripts seeks or sets the playback rate. It writes neither while the video's player carries either class, when no player surrounds the video, or before YouTube has started the video. Play, pause, volume and mute have scripts of their own. A returned position waits until the ad is over and never shortens it (`LateSeek`). (`YouTubeDomBridge`, `YouTubeDomBehaviorTests`.) PiPlay must not automate play, pause or mute to affect ad delivery. The Focused view has no playback control at all.

The [desktop probe](../tests/PiPlay.DesktopProbe/README.md) checks the address, player ID, playback, timeline and both ad flags in the same script that sends a seek or Next. Require confirmed DVR support and a verified source clock for stream comparisons. Record refused or uncertain trials as NOT TESTED. Simulate ad changes and direct speed or keyboard input only on the offline page.

## Host-action boundary

Focused may request only `close`, `pinToggle`, `fullscreenToggle`, `settings`, `saveProfile`, and `togglePresentation`. Messages require the exact schema/version, window nonce, current document token, trusted top-level HTTPS YouTube source, and trusted input. Reject unknown fields/actions, malformed payloads, stale documents, foreign sources, and synthetic events. No message may expose arbitrary URLs, scripts, shell commands, credentials, filesystem access, or pointer coordinates. (`PlayerFirstSurfaceProtocol`, `PlayerSurfaceDragProtocol`.)

Before public distribution, check the current [YouTube Terms of Service](https://www.youtube.com/static?template=terms) and [IFrame API documentation](https://developers.google.com/youtube/iframe_api_reference) against the requested behavior.
