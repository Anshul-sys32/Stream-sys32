# Experimental MVP: build and test

## Android Studio
Open the repository's **android/** directory (not src/StudioCore). Use JDK 17, Android SDK 35 and Gradle 8.9. The official Gradle wrapper is included. Run `./gradlew :app:assembleDebug` (Windows: `gradlew.bat :app:assembleDebug`) from android/ if you prefer the terminal. Run app on Android 8+; actual hotspot, cellular and background behavior is OEM-dependent.

## Windows
Install .NET 8 SDK and FFmpeg (Windows build with RTMP, FLV, gdigrab, desired encoders). From repo root:
```powershell
dotnet run --project src/Desktop/Desktop.csproj
```
A framework-dependent Windows build and Android debug APK are available from successful GitHub Actions runs. FFmpeg is not bundled. Use only trusted binaries. On the phone, start the relay, choose the local hotspot/LAN address and allow exact ingest hosts. In the desktop Network tab, choose the Android relay mode and the streaming Wi-Fi adapter, then click Pair with phone QR. On Android, tap Scan desktop QR and approve the PC address. The desktop fills the phone address, fingerprint and token automatically. The one-time QR expires after 90 seconds; only a temporary TLS certificate fingerprint and challenge are encoded, not the phone credentials. The phone sends the credentials over a certificate-pinned local TLS connection. If the PC cannot be reached, check both devices are on the same hotspot/LAN and Windows Firewall permits this application on the trusted private network. Manual entry and Paste pairing details remain available; avoid cloud-synced clipboard tools for pairing secrets. Select Wi-Fi (not gaming Ethernet) in the desktop app, and separately select the gaming Ethernet adapter. Protected modes check sample OS routes and stop when adapters or routes change. Actual game-server routes and latency still need validation.

## First test: OBS companion + phone
1. Connect PC Ethernet to game internet and Wi-Fi to phone hotspot. Verify actual OS game route separately. Enable cellular data.
2. In the Android Overview tab, select its private local IPv4 address. Use Settings to override it manually or configure exact publishing hostnames (no URLs, wildcards or ports). Start relay. Keep phone paired credentials private.
3. In desktop select Android single-feed mode, input phone details, add an authorized RTMPS test destination and key. Prefer an unlisted/private test broadcast. Select horizontal or vertical per row. Click Go Live / Record.
4. In OBS set custom server `rtmp://127.0.0.1:19350/live`, stream key `input` for landscape. For a second portrait feed use port 19351 with an OBS vertical-output plugin or other separate local encoder. OBS owns the encoder settings; Stream-sys32 remuxes H.264/AAC without transcoding. Do not select HEVC or AV1 in this experimental relay.
5. Confirm publishing status, actual platform ingest, and packet capture on both adapters. Disconnect Wi-Fi/cellular and verify publishing stops without falling back to Ethernet.

Standalone desktop capture uses GDI via FFmpeg; optional DirectShow audio source, otherwise silence. Two formats share one capture process but need separate encoding. This is not yet the planned GPU-native compositor or application-specific audio mixer. Android compatibility tunnel is available for ingest servers not yet interoperable with the native RTMP publisher.

## Limits
- No automatic YouTube Studio event creation/OAuth. Configure official dual format in Live Control Room before publishing; automatic mode sends one horizontal feed, custom sends distinct linked keys.
- Protected Windows connections use explicit IPv4 adapter binding. Direct dedicated mode requires explicit destination IPv4; Android resolves ingest hostnames on cellular. IPv6-only protected Windows paths are not implemented.
- Pairing TLS certificate is pinned; stream keys are in memory only in the phone-side publisher mode. PC FFmpeg publishing modes expose keys to local process inspection; do not use on untrusted/shared PCs. Plain RTMP is opt-in and is not encrypted beyond relay.
- No guaranteed gaming latency/FPS impact; validate on real hardware and network. Current GDI capture can be expensive. No anti-cheat injection.
- Phone-side publishers attempt bounded independent reconnects from the next H.264 keyframe. Direct/compatibility publishers now retry independently up to four times from the next configured H.264 keyframe; validate interruption and recovery on your hardware. Full scene editor, chat API, replay buffer, automated encoder adaptation and installers remain pending. This is an experimental MVP, not a production release.

Portable profile import/export is available on the desktop; credentials and pairing details are intentionally excluded. The destination cards offer optional Windows Credential Manager Save, Load and Forget actions for the same account label and ingest URL. No automatic key persistence occurs. Direct FFmpeg command-line exposure still applies. Read-only OBS scene inspection does not import or recreate its scenes. See [progress and acceptance checklist](PROGRESS.md).

## Planning and emergency controls

Use Network → Estimate bandwidth to estimate PC-path and cellular upload requirements from enabled outputs and configured bitrate. This estimate includes nominal 160 kbps audio per feed and 30% suggested headroom; actual overhead and OBS bitrates vary. In Profiles, enable the optional Ctrl+Alt+Shift+F11 emergency stop shortcut before starting a session. It is registered only while streaming and may be unavailable if another application owns the combination.

## OBS studio controls

With OBS WebSocket enabled and the existing localhost port/password configured, expand OBS Studio and load controls. Select a program scene, explicitly switch it, or request a still preview. Select an audio-capable input, read its state, then mute/unmute or apply a volume multiplier. Read OBS performance on demand. Configure replay buffer in OBS first; refresh replay state before using Start, Stop or Save replay. Confirm saved clips in OBS's configured output directory. These controls use OBS's existing capture and encode pipeline; they do not implement a native compositor, continuous preview, native audio mixer or native replay buffer. No extra polling is started.

## Three streaming routes and profile migration

Network is the initial desktop workspace. Select Phone relay (phone publishes over cellular), Dedicated network (explicit Windows IPv4 adapter and ingest IPs), or Direct stream (system default, unprotected). Phone compatibility tunneling is under Manual pairing and compatibility; it is not a fourth primary mode. Select adapters explicitly; protected routing and fail-closed checks are unchanged. Pairing fields are collapsed by default and the summary reports whether fields are formatted correctly, not whether the phone has been authenticated yet. On Android, the QR scanner is the primary pairing action; expand Manual pairing to reveal/copy credentials.

Profiles → Import OBS profile reads basic.ini plus optional sibling service.json and streamEncoder.json from an exported OBS profile. It recognizes simple/advanced H.264 encoder settings, supported 30/60 fps and bitrate, and safe RTMP(S) application endpoints. OBS scene collections can still be inspected separately. Profiles → Import Meld session accepts JSON with an experimental explicit subset: top-level or session object, scenes/canvases, settings.video or video (fps), settings.stream or stream (bitrateKbps, encoder), and outputs array (server/serverUrl and orientation). Unknown structures fail without changing settings. This is not full Meld schema compatibility; actual exported files must be tested. A review dialog explains the plan before applying settings; new destinations are disabled, existing destination rows, keys, capture mode and routing remain unchanged. Only common credential-free ingest application paths (live, live2, app, rtmp, publish) are imported. Stream keys, tokens, browser URLs, source paths, plugins and scene contents are never imported. Export profile saves supported settings in Stream-sys32's own portable format. To preserve actual scenes, keep OBS or another compatible H.264/AAC RTMP encoder running and configure the local ingest (port 19350/19351); Meld-specific ingest must be tested in the real app. Native scene reconstruction is still pending.
