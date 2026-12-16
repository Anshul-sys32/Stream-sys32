# Getting started with Stream-sys32

Studio opens on the canvas. Choose **Connection** and follow **Display & apps → Audio & camera → Destinations → Scenes → Review stream**. Use **Back** for one step or **Studio** to return to the canvas. See [Windows Studio navigation](HIERARCHICAL_WORKFLOW.md).

## 1. Install and prepare

1. Download matching Windows and Android packages from [Releases](https://github.com/Anshul-sys32/Stream-sys32/releases). Android is optional for direct or dedicated streaming.
2. Extract the Windows ZIP completely. Install the .NET 8 Desktop Runtime if prompted.
3. Install a trusted Windows FFmpeg build, for example `winget install --id Gyan.FFmpeg --exact`, then reopen the app. FFmpeg is not bundled. You may select an exact executable under Settings → Video & audio → Capture engine and diagnostics, or place it beside Desktop.exe or in ffmpeg/bin.
4. Choose Automatic or a supported H.264 hardware encoder and run Test capture engine. Automatic probes compatibility; explicit CPU fallback requires confirmation. See [encoder compatibility](ENCODER_COMPATIBILITY.md).
5. Connect accounts under Settings → Accounts & login. See [platform accounts](PLATFORM_ACCOUNTS.md) for Twitch/Kick and the YouTube section below.

## 2. Choose your network

Measure sustained upload and loaded latency on the actual intended uplink. See [streaming guide](STREAMING_GUIDE.md) for quality and bandwidth.

### Direct stream

Connect the PC to a reliable router (Ethernet preferred). Select Direct stream and proceed to inputs. Media uses the system default route, shared with games. Confirm actual routing and game latency; this is not a protected mode.

### Phone relay

Select Cellular or Wi-Fi as the phone’s publishing uplink. Use a separate PC gaming and relay adapter for protected routing; both uplinks can still share an ISP/router.

1. Android → Overview → Change publishing uplink (or Setup → Phone connection). Select Cellular or Wi-Fi. For Cellular, enable mobile data and use a reachable hotspot or LAN. For Wi-Fi, connect the phone to a validated internet-connected Wi-Fi network and the PC relay adapter to a LAN that can reach the phone. Keep gaming on another distinct adapter.
2. Choose the phone’s reachable private IPv4 address, configure exact allowed publishing hosts, and start relay. The selection is remembered; stop relay before changing it.
3. On Windows select Phone relay, the PC's phone-reachable streaming adapter and the gaming adapter.
4. Click Pair with phone QR, scan from Android and approve the PC address. QR return connection uses TCP 9444 with certificate-pinned TLS and a random challenge. Allow firewall access only as needed on the trusted private network.
5. If QR fails, manually transfer the three-line pairing payload privately, then click Pair / verify phone. Manual pairing needs outbound TCP 9443 from PC to phone. The connection test authenticates the certificate and token; selected uplink readiness is reported separately.
6. Continue only when the relay and route preflight pass. Stop/restart invalidates the token and certificate fingerprint; pair again. Update both apps together.

The relay binds DNS and publishing sockets to the selected validated network, without automatic fallback. Wi-Fi may share the gaming router, so isolation of internet capacity is not guaranteed. If the selected uplink is lost, it waits for that transport to return. To switch, stop the desktop stream and phone relay, select the other uplink, restart and pair again. Some phones cannot maintain hotspot and Wi-Fi client connections simultaneously. Compatibility tunnel is an advanced phone option. See [TLS troubleshooting](RELAY_TLS_HOTFIX.md) and [interop](RELAY_INTEROP_BINDING.md).

### Dedicated network

Select Dedicated network, then distinct Windows gaming and streaming adapters with the intended separate uplinks. Destination IPv4 addresses are resolved through the selected streaming adapter; manual public IPv4 override is advanced only. Check the selected routes before starting. Two adapters on the same shared internet connection do not create independent internet capacity. Protected modes check sample IPv4/IPv6 default routes and stop rather than falling back. Verify actual game routing separately; full protected IPv6 is not promised.

## 3. Set video and audio inputs

1. Under Settings → Video & audio set 720p or 1080p, 30 or 60 FPS, video bitrate in kbps (500–25,000), and encoder. The competitive gaming profile selects 720p30, Automatic encoder and preferred GPU capture; it leaves bitrate, scenes and routes unchanged.
2. In Display & apps choose a single gaming display or approved executable(s). Prefer GPU capture/scaling and GPU selected-app capture where supported. Approved-app capture uses a privacy slate for unavailable/unapproved windows; exclusive fullscreen may require borderless mode. Selected-app source capture is limited to up to 30 FPS. See [GPU window capture](GPU_WINDOW_CAPTURE.md).
3. In Audio & camera click Detect devices and select the exact microphone. Game/system audio requires a separate suitable input in display mode; selected-app audio uses Windows process loopback on build 20348 or later. No input means silence. Avoid a mixed audio device containing your microphone if independent mute is needed.
4. Start with microphone muted is unchecked by default in current source; verify the actual checkbox and summary in your build. Enable PTT only if wanted (F8 default, configurable in Settings → Shortcuts). PTT starts silent and needs a new hold after readiness. Camera is optional; leave it off for the first performance test.
5. Test a local recording and review picture, game sound, microphone and privacy behavior before publishing.

## 4. Configure destinations

- **YouTube:** Destinations → Prepare a YouTube broadcast; enter title, description, visibility, audience and orientation, then Prepare & include broadcast. Use unlisted/private for initial testing. Or choose Use existing broadcast, refresh, select an event and Include broadcast. Active competing ingest is rejected; completed events are read-only. See [standalone workflow](YOUTUBE_STANDALONE.md).
- **Twitch / Kick:** authorize accounts in Settings → Accounts & login → Twitch / Kick, then enable the desired imported rows in Destinations. Use a provider-approved test method when available; do not assume these platforms have YouTube-style unlisted broadcasts.
- **Manual:** Settings → Advanced & developer tools → Custom RTMP destinations. Enter the provider's RTMP(S) application URL and key separately. Prefer RTMPS; plain RTMP requires explicit consent. Keep keys private. Optional Windows Credential Manager storage is explicit and keys are never exported.
- Choose horizontal or vertical for each destination. Current managed YouTube integration supports independent events, not linked dual-format single events. Use the official dashboard for unsupported linked-format workflows; see [dual format](YOUTUBE_DUAL_FORMAT.md).
- Each destination can override the default video bitrate (500–25,000 kbps); leave blank to inherit. Identical orientation and bitrate share an encoder group. A maximum of four distinct groups including recording is supported. Phone relay requires the exact ingest hostname in its allowlist. Estimate bandwidth before starting.

## 5. Configure scenes and thumbnails

In Scenes, use the default layout initially. Optional custom horizontal/vertical layouts, camera, images/GIFs and break/ending screens add composition work. Layout changes apply on the next session. For a prepared, enabled YouTube broadcast, choose a valid JPEG/PNG up to 2 MB under Stream thumbnail, choose the broadcast, then Upload thumbnail. Check the result in YouTube Studio. Other platforms can use their dashboards.

Break and ending screens leave audio live; neither ends the broadcast. Mute separately if needed. Verify actual outgoing video before relying on any scene for privacy.

## 6. Test, publish and monitor

1. For a local test, disable all publishing destinations and select Recording with a new absolute .mkv path. Start capture, play a representative game, stop and inspect the recording.
2. Enable the intended test destinations and check **Review stream** for the summary, microphone state, orientation and bandwidth estimate. Start streaming.
3. For managed YouTube events, local capture starts first; the app requests publication only after the exact bound ingest is active. Verify provider live status. Manual RTMPS destinations may require publishing from the platform dashboard.
4. In Live studio, use Destinations → Share stream link to copy the viewer URLs of identified active destinations. Check recovery/ingest health, audio and gameplay FPS/frame times. Preview is opt-in and adds decode work; keep it off when not needed. Confirm actual playback at the provider.
5. Use microphone toggle (Ctrl+Alt+M by default), PTT, live mixer and scene controls as needed. Comments and viewer counts require supported authorized accounts; counts may be unavailable.
6. Adjust individual destination bitrate or all destinations under More controls → Live bitrate, with confirmation: capture and all publishers reconnect; recording and phone camera processing block this control. It is not a seamless quality switch.
7. Show the ending screen if desired, mute as needed and press Stop stream. Managed YouTube stop attempts to complete the selected managed broadcasts; verify provider status. Do not assume local stop ends every manual broadcast.

## Portable profiles

Profiles → Import OBS profile reads basic.ini and optional sibling service.json/streamEncoder.json. Meld import supports an experimental JSON subset; actual exports still need testing. Both map supported H.264 encoders, bitrate, 30/60 FPS, layout and safe RTMP(S) application URLs into native capture settings. Imported outputs stay disabled until reviewed. Keys, tokens, device paths, plugins, scenes, layers and unsupported effects are not imported. No external studio is launched or required. Original files remain unchanged.

## YouTube account sign-in and source builds

Official Windows releases can contain a registered OAuth client. Settings → Accounts & login → YouTube → Sign in with Google opens the default browser. If a source build needs custom credentials, enable YouTube Data API v3 in Google Cloud, configure Auth Platform branding/audience and test users as needed, create a Desktop app OAuth client and download its JSON locally. Use custom OAuth client under account setup; never commit the JSON or share credentials. Browser OAuth uses loopback redirect, state and PKCE. Managed broadcast actions require suitable Google authorization; review consent. Tokens remain session-only. Disconnect does not revoke Google consent or delete separately saved vault keys; manage access at https://myaccount.google.com/connections. Channel eligibility and OAuth verification remain provider-dependent.

## Build and testing

- Android: open android/ in Android Studio with JDK 17, SDK 35 and Gradle 8.9; run `./gradlew :app:assembleDebug` (Windows: `gradlew.bat :app:assembleDebug`).
- Windows: install .NET 8 SDK and FFmpeg; run `dotnet run --project src/Desktop/Desktop.csproj` from repository root. Native GPU window capture may need `tools/Build-WindowCapture.ps1` and MSVC/Windows SDK C++/WinRT headers; see [GPU window capture](GPU_WINDOW_CAPTURE.md).
- See [Releasing](RELEASING.md) and GitHub Actions for official build steps.

Test on physical devices: capture, audio, recording, ingest, hotspot pairing, relay restart, route loss, sustained upload, frame times, recovery and privacy. CI does not prove hardware performance or real platform compatibility. See [progress](PROGRESS.md) and [streaming guide](STREAMING_GUIDE.md).

For a controlled performance test, enable the experimental GPU-first engine in Settings → Workspace & shortcuts → Experimental. Start with 720p30, one destination, NVIDIA NVENC, preview/camera/custom/break/ending scenes off. Compare the same gameplay with the option off and on; record capture FFmpeg CPU, game frame times and encoder usage (e.g. NVIDIA Task Manager Video Encode). See [GPU capture](GPU_CAPTURE.md) for limitations.

## Local phone-relay stress test

Update both clients. Start Android relay and pair PC as usual; choose standard Phone relay. Configure capture, encoder, scenes and optional destination rates. At Go live select Phone relay stress test (no publishing) and Start stress test. No connected account or key is needed. With no enabled destinations the default horizontal bitrate is used; otherwise unique orientation/rate pairs are tested. Audio/video use the usual encoder, recovery queue and pinned TLS link. Android drains bytes into a bounded buffer and discards them, reporting received kbps and MiB separately from internet upload. No outbound RTMP or automatic provider API. Optional explicitly selected local recording is supported; compatible live bitrate changes and opt-in adaptive bitrate use only PC queue and phone receipt metrics, not WAN capacity. Recording and adaptive restart restrictions still apply. A validated phone uplink is not required, but a reachable local address and distinct protected PC adapters are still required. This measures capture/encoding/local relay workload, not remote ingest or WAN throughput. Stop stress test to end; uncheck the option for normal streaming. Old Android versions reject the new protocol rather than publishing.
