# Stream-sys32 — standalone quick start

Stream-sys32 captures the Windows desktop, encodes H.264/AAC and publishes to your configured destinations. OBS and Meld are not required or used in the standalone workflow. Their compatible profile settings can be imported offline.

## Windows requirements

Extract the Windows release ZIP and install the .NET 8 Desktop Runtime if needed. Install a trusted FFmpeg Windows build (for example, `winget install --id Gyan.FFmpeg --exact`), then reopen Stream-sys32. The executable can also be selected by exact path in Capture → Capture engine and diagnostics, or placed beside Desktop.exe or in ffmpeg/bin. FFmpeg is not currently bundled in releases.

## 1. Network and pairing

Choose one of three routes: Phone relay (Android cellular publishing, one encoded feed per layout), Dedicated network (explicit separate Windows IPv4 interface and destination IPv4 addresses), or Direct stream (system default route, unprotected). Compatibility tunnel remains an advanced phone option. Protected modes require distinct gaming and streaming adapters and check sample IPv4/IPv6 default routes. They stop instead of falling back; verify actual game routes and performance independently.

For Phone relay, enable mobile data and hotspot on Android, connect Windows Wi-Fi to the hotspot and keep Ethernet for gaming. Select the phone hotspot IPv4 address in Android (not another Wi-Fi address) and start relay. On Windows select the PC Wi-Fi streaming adapter and Ethernet gaming adapter. Click Pair with phone QR, scan in Android and approve the PC address. The one-time request uses TCP 9444, certificate-pinned TLS and a random challenge; no phone secrets are encoded in the QR. Allow Windows Firewall access only for the trusted private network and only as needed. If the QR return connection fails, manual pairing needs only outbound TCP 9443 from the PC to the phone: copy or enter the three-line payload privately, then click Pair / verify phone. A successful connection test authenticates the phone's certificate and relay token; cellular readiness is reported separately. Restarting the relay changes the token. Do not share credentials. Update both applications together for the new check protocol.

## 2. Capture

Select an H.264 encoder (NVIDIA NVENC, AMD AMF, Intel QSV or explicit CPU x264), FPS and bitrate. Test capture engine runs a synthetic one-frame encode; Go Live repeats this preflight. No silent CPU fallback. Detect devices lists compatible DirectShow audio inputs; select a microphone or other available capture input, or manually enter its exact name. No input means silence. System audio requires an exposed capture device such as Stereo Mix; per-app audio/mixing is not implemented. GDI captures the desktop, not a game-only GPU source. Close private windows; protected content or exclusive fullscreen games may not capture. Test local recording first.

## 3. Destinations and broadcast

Create an unlisted test stream in the platform dashboard (YouTube Studio, Twitch, etc.). Configure title, thumbnail, visibility and event there. Enter the RTMP(S) application server and key in Destinations; choose horizontal or vertical. YouTube automatic dual uses one horizontal row, custom dual requires two distinct linked keys from Live Control Room. Each format needs its own encoding. Exact ingest hosts must be allowed on Android. Prefer RTMPS; plain RTMP requires explicit consent. The optional Windows Credential Manager saves keys only on explicit request and never exports them.

Click Go Live / Record; check Session activity and confirm actual video/audio in the platform preview, then publish there if required. A local capture session is not proof that the platform is live. To test without publishing, disable all destinations and choose Recording with a new absolute MKV path. The app has a First stream guide in the footer. Native BRB scenes, thumbnail uploading, scene/layer editor, GPU compositor, camera overlays and native audio mixer are not implemented. Never rely on a break screen to hide sensitive information until a tested native privacy-safe implementation exists.

## Portable profiles

Profiles → Import OBS profile reads basic.ini and optional sibling service.json/streamEncoder.json. Profiles → Import Meld session supports an experimental explicit JSON subset (actual exported files still need testing). Both map supported H.264 encoders, bitrate, 30/60 fps, layout and safe RTMP(S) application URLs into native desktop capture settings. Imported outputs are disabled until reviewed; keys, tokens, device paths, plugins, scenes, layers and unsupported effects are not imported. No external studio is launched or required. Native profile import normalizes older companion capture mode to desktop capture. Original files remain unchanged.

## Build and testing

Android: open android/ in Android Studio with JDK 17, SDK 35, Gradle 8.9; run `./gradlew :app:assembleDebug` or `gradlew.bat :app:assembleDebug`. Windows: `dotnet run --project src/Desktop/Desktop.csproj` with .NET 8 SDK and FFmpeg. Use the existing GitHub Actions builds for Windows and Android.

No zero-latency or zero-FPS-impact guarantee. Test actual Windows capture, microphone, local recording, platform ingest, hotspot pairing, relay restart, route loss, cellular upload and frame times on real devices. Native fanout uses bounded independent retries; inspect status after loss. Protected IPv6, native scene editing, replay, adaptive bitrate, platform API integrations and installer/engine bundling remain separate work. See PROGRESS.md.

Relay identity is now generated in memory for each start. Stop/restart invalidates both the previous token and fingerprint. Scan or paste fresh details; do not trust/install a relay certificate globally. If startup fails, the dashboard reports identity-creation or local-handshake stage and exception types.

## YouTube account sign-in (desktop)

Enable YouTube Data API v3 in a Google Cloud project, configure Google Auth Platform branding/audience, add your Google account as a test user if the app is in testing, and create a Desktop app OAuth client. Download the client JSON locally; never commit it or send it to support. Official Windows releases contain the registered desktop OAuth client: Destinations → YouTube account → Sign in with Google opens the default browser directly. Source builds without the embedded config ask for the JSON; Use custom OAuth client is also available under setup and privacy. The app uses loopback redirect, random state and PKCE S256, requesting only youtube.readonly. The connected channel and up to 200 existing compatible RTMPS streams are listed. Select a stream and Add selected stream; the row is disabled until you review its intended event, layout and enable it. Phone relay requires the exact ingest hostname in its allowlist. The app uses session-only access tokens (sign in again when expired); Disconnect clears retrieved keys in tracked destination rows and local authorization state, but does not revoke Google consent or erase explicitly saved Windows vault keys. Manage access at https://myaccount.google.com/connections. No token, client credential or stream key is exported. For now create/configure broadcasts, thumbnail and dual-format settings in YouTube Studio. No automatic start, stop, broadcast creation, metadata upload, chat or undocumented dual-format API calls. Google consent audience, test users, privacy policy and production verification remain managed by the project owner; real account authorization has not been tested.
