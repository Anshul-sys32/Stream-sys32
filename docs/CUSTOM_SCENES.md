# Custom scenes and switching sounds

## Create scenes

In Scenes, open **Scene editor & library**. Create a named scene, add local PNG/JPEG image layers, move/resize/crop and reorder them on the fixed horizontal and vertical canvases. Both orientations require a visible image. Save up to four scenes. Existing source files must remain available; the app stores composition metadata locally, not copies of every original asset.

The static-scene editor does not capture a display or camera, and does not animate GIFs. It reuses the established layout editor; ordinary stream layouts are unchanged.

## Live usage

Enable saved custom scenes before starting a native session (v0.1.4 or newer compatible engine). The application prepares only active orientations, at the chosen output resolution, before capture. Select **Switch custom scene** in Monitoring & controls and choose a saved scene or return to the stream layout. The first frame of a new scene must be an IDR; all groups must confirm the transition. Break and ending temporarily cover the custom scene and restore it afterward.

The native pipeline keeps up to four predecoded scene images per group and reuses the existing GPU break slot. No new engine DLL is needed. Native manual scene changes do not relax approved-window privacy. FFmpeg retains its existing break/ending overlays: choose **Use saved custom scene** in either card before starting. These assignments currently fit the saved landscape composition to the output; independent portrait compositions are used for native live custom-scene switching. The full custom-scene picker is native-only.

## Switching sound

Select a local PCM WAV (48 kHz, 16-bit stereo, maximum 3 seconds), set volume, choose output and preview locally. The optional cue plays once following a confirmed manual switch. Automatic privacy transitions do not trigger it.

- Local notification: both engines. Local playback may be picked up by system audio or a microphone.
- Outgoing stream only: native path. A bounded saturating PCM mix after the existing GPU mixer and approval/mute checks; no extra GPU dispatch or separate microphone capture. A new manual switch replaces the current cue. Audio-clock recovery can mute audio during stalls.

Settings persist locally. No source paths, audio content or scene names are included in the new numeric diagnostics. No new account or network service is required.

## Validation

1. Create and reopen both orientations; test drag, resize, crop and layer order.
2. Restart the app and verify scene names, assignments, enabled state and cue settings.
3. Test native live scene switching with a local discard session first; switch between several scenes, break, ending and resume. Verify fresh IDR, both encoder groups, actual rendered output and privacy when the approved window loses focus.
4. Test sound at zero, 50 and 100 percent, rapid transitions, mute/PTT and outgoing-only playback; verify no sound on automatic privacy changes. Check malformed WAV rejection.
5. Test a saved custom composition assigned to FFmpeg break and ending. The existing FFmpeg encoding options and normal layout editor should remain unchanged.

Smoke tests cover scene generation/confirmation and WAV parsing, gain, anti-click ramp, clipping and sample cursor. Actual desktop rendering, audio playback and live output require device validation.


## v0.4.49 text, GIF and live data

Add text or GIF in the custom scene editor; text also works in the regular gameplay layout. Text settings include size, color, bold and alignment. Use double-brace placeholders such as `{{valorant.rank}}`, `{{valorant.rr}}` or `{{valorant.wins}}` in any text layer. The app renders missing values as an em dash. The native live monitor offers **Edit live text values**; manual overrides have priority until cleared.

Optionally select one local JSON file under Scenes before native streaming:
```json
{"schema":1,"values":{"valorant.wins":"3","valorant.losses":"1","valorant.rank":"Diamond 2","valorant.rr":"64"}}
```
A future extension can write this file with atomic replacement once a match completes. The app polls once per second, accepts only declared keys, rejects malformed or oversized data, keeps the last valid snapshot on failure and never evaluates code. Values are text only; no arbitrary URL/file loading or provider authentication. External values are not persisted in logs. The SYS32-Extensions Valorant Tracker extension is now available in the Extension store. See [Valorant Tracker](VALORANT_TRACKER.md) for installation, manual stats, approved provider snapshots and the one-click scene text preset.

Native layout text uploads independent rasterized textures on changes. Custom scene image/GIF/text compositing uses a dedicated STA raster worker and existing GPU scene upload, capped at five scene updates per second; encoding stays at configured cadence. GIFs remain limited to small opaque full-canvas frames (one per custom orientation, 640x480, 120 frames, 32 MiB decoded); optimized transparent GIFs are not supported. Custom scene decoded asset budget: 128 MiB per encoder group plus bounded scene/output buffers. FFmpeg text is baked at startup, and break/ending assignments on either engine are static snapshots (GIF first frame). No engine DLL change. Physical performance and output testing required.


## v0.4.50 dynamic image bindings

Add dynamic image in the gameplay layout or custom scene. Give it a binding key, e.g. `valorant.rank_icon`. Map up to 32 IDs to local PNG/JPEG files (max 512x512, 2 MB each). Optionally select a fallback; no fallback means transparent. All images are staged and cached before streaming. The extension snapshot can send `"valorant.rank_icon":"diamond_3"`; on rank-down it sends `diamond_2` instead. The app updates only the affected gameplay texture without restarting the encoder. Custom scenes retain the bounded raster-worker cadence. An unknown ID never causes path/URL access.

For convenient extension integration, choose Import asset map in the binding editor. A local manifest uses schema 1, key, fallback (ID or null), and assets (ID-to-sibling-filename map). The user reviews the map before saving. No ZIP extraction or executable loading. Assets stay in their original folder until startup staging. FFmpeg and assigned break/ending snapshots use the configured fallback or transparent placeholder.

Test both rank directions with manual values or atomic JSON updates. Verify unknown IDs, missing keys, fallback, transparent PNG, both orientations, ordinary capture privacy, and no encoder restart. The previous v0.4.49 Windows compile error (duplicate local keys) is corrected here. No native engine rebuild required.

## Custom scene shortcuts
Settings → Keybindings. Change any scene action or choose a saved scene by name; shortcuts persist by stable scene ID. Assign a single keyboard key, modifier key, mouse button or combination. Single keys and mouse chords use a 15 ms session-only, non-consuming observer of assigned virtual keys; very brief taps can be missed. Standard modified keyboard chords retain Windows global registration. Windows-reserved combinations may be unavailable. The fixed emergency stop remains reserved. Avoid binding normal game movement/fire keys unless intended; single keys still reach the game. Native custom scenes support direct selection and return-to-layout shortcuts. No capture, input injection, or key recording. Changes apply next session. Physical keyboard and mouse validation pending.

Single modifier bindings fire on release; a simultaneous additional modifier cancels that press. Avoid using a standalone modifier that is also part of an ordinary game chord. The input observer does not monitor unrelated keys. The emergency stop chord remains reserved.


## Browser Source

Install the optional Browser Source extension, then add a browser layer in either scene editor. See [Browser Source](BROWSER_SOURCE.md) for supported URLs, native-only live rendering, preview, viewport limits and security precautions.
