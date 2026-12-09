# Update-safe studio preferences (Windows)

The desktop app uses the same per-user directory for all versions, regardless of which folder the ZIP is extracted into:

`%LOCALAPPDATA%\Stream-sys32\`

- `preferences.json`: versioned setup preferences (route, adapters, encoder, bitrate/FPS/resolution, audio and camera, selected executable paths, recording choice, GPU and experimental preferences, manual ingest destinations, and selected live data file).
- `appearance.txt` and `shortcuts.json`: existing theme and keybinding storage.
- `layouts.json` and `custom-scenes.json`: horizontal/vertical layouts, scene IDs/names, layer positions, break/ending choices, cue settings.
- `scene-assets\<SHA256>\<filename>`: persistent copies of user-selected images, GIFs, mapped dynamic-image assets and WAV sounds.
- Existing extensions, compatibility engines and models remain in their existing AppData locations.

The app restores preferences after controls and device lists initialize. Changes are saved after a short debounce, before starting capture and on closing. JSON is written via a temporary file and atomic replacement, retaining a previous .bak. Existing scene files are migrated in place, including asset paths, when opened by the new version; missing originals are retained as paths and flagged rather than replacing the scenes. Original files and cached media are never deleted automatically. An unreadable or newer general preference file is left intact; restore its backup manually or move the file aside and restart.

Native engine opt-ins are restored only if the installed extension hash matches and the relevant control is supported. Missing adapters must be reselected; a missing display cannot automatically widen capture to the entire desktop. Only readable installed executable approvals are restored (not temporary window handles). Live data JSON stays at its original location because it is updated by an external source. An existing recording filename is not reused.

Manual destination metadata is restored for validated simple RTMP(S) application URLs; only previously explicitly saved keys are loaded from Windows Credential Manager. No plaintext keys, OAuth tokens, pairing material or API secrets enter preferences.json. OAuth-managed broadcast rows are session-specific and need reauthorization; phone pairing still requires verification/credentials. Security consent for unencrypted RTMP and stress-test mode remains session-specific. No capture or publishing starts automatically.

## Upgrade verification (Windows, not yet run)

1. Extract a test build to folder A. Select route, adapters, capture display or exact executable, resolution/bitrate/FPS, mic/camera, native preferences, theme, hotkeys, and manual outputs. Save a test key explicitly to Credential Manager.
2. Create horizontal/vertical layouts and custom scenes containing static images, GIFs, dynamic image mappings and cue WAV. Set standalone break/ending images and enable/disable flags. Close the app. Inspect AppData for preference and scene metadata and copied media, and verify that secrets do not appear in JSON.
3. Extract the next build to folder B and remove folder A and the original scene media after backing them up. Start B on the same Windows user. Check restored settings, media previews, scene IDs/shortcuts and saved key. Start only after confirming the usual consent.
4. Test a missing display, missing executable, disconnected adapter, changed native extension hash, existing recording filename, expired phone pairing, and unsaved destination key. Confirm no automatic wider capture, publishing or insecure fallback.
5. Test old scene files with valid/missing media, malformed/unsupported preferences, denied disk writes and a close before debounce. Confirm previous files remain recoverable, warning messages are visible and original assets are not deleted.
6. Exercise Direct, Phone Relay, Dedicated Network and compatibility tunnel after a restart; verify existing preflight protections and no auto-start.

General preferences which were never persisted by an older build cannot be recovered retroactively. For already saved scenes, migration needs the original media to still exist at least once.
