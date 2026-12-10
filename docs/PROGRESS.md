# Implementation progress and validation handoff

The current MVP is native Windows WPF + Kotlin Android, not browser-based. Do not describe the remaining studio design as implemented.

| Feature | Status |
|---|---|
| Android Gradle project and official wrapper | Implemented |
| Android dashboard and Windows studio redesign | Implemented; three visible route cards, compatibility advanced, grouped QR and manual fallback, collapsible OBS controls and logs; real-device visual checks outstanding |
| Desktop clipboard pairing import | Implemented; strict three-line validation, no persistence or logging |
| Android relay configuration validation | Implemented at both UI and service boundaries; regression tests added |
| Relay startup/listener failure status | Preserved after service shutdown |
| Windows native configuration UI and FFmpeg capture | Implemented; GDI capture, not GPU-native compositor |
| OBS companion and two local ingest ports | Implemented; OBS supplies its own scenes/encoder |
| Direct, dedicated IPv4 and Android paths | Implemented; route checks are sample-address checks |
| Phone-side single-feed H.264/AAC fan-out | Implemented; real providers/device validation outstanding |
| TLS pairing, exact host allowlist and cellular binding | Implemented; real Android hotspot/device validation outstanding |
| Independent output queues and failure isolation | Implemented |
| Phone-side bounded keyframe reconnect | Implemented; failure-injection testing outstanding |
| Multi-account and landscape/portrait | Implemented manually; official YouTube event setup stays in Studio |
| Recording | Horizontal MKV output implemented |
| Portable profiles and read-only OBS scene inspection | Implemented; no secrets included in profiles |
| OBS profile migration | Implemented for basic.ini and optional service/encoder JSON; review and disabled imported outputs; native scene migration pending |
| Meld session migration | Experimental explicit JSON subset; real export schema fixture and native scene migration pending |
| Foreground operation and thermal shutdown | Implemented; screen-off testing outstanding |
| CI and core smoke/media tests | Configured; check Actions for exact commit |
| Versioned Windows/Android release pipeline and manual update check | Implemented; first signed tag release and real update installation pending; see [release guide](RELEASING.md) |
| OBS program scenes and preview snapshot | Implemented; real OBS validation pending |
| Full GPU scene compositor, live preview and native overlays | Pending |
| OBS input mute/volume controls | Implemented; real OBS validation pending |
| WASAPI per-app audio, native mixer, multitrack recording | Pending |
| Stream-key vault | Implemented: optional per-user Windows Credential Manager; real Windows validation pending |
| OAuth, chat, analytics, stream management | Pending |
| Direct/compatibility reconnect | Implemented; bounded four retries and FLV keyframe bootstrap; live interruption testing pending |
| Adaptive bitrate | Pending; explicit bandwidth planner implemented (estimate, not adaptive control) |
| One-time QR pairing | Implemented; native Android scanner adapted from CamRelay, local pinned TLS return channel, strict challenge and peer IP validation; physical scan/firewall tests pending |
| IPv6-protected Windows routing, USB-specific discovery, mDNS | Pending |
| Emergency stop hotkey | Implemented; opt-in session-only Ctrl+Alt+Shift+F11; Windows validation pending |
| OBS replay buffer control and performance snapshot | Implemented; OBS configuration and live validation pending |
| Native replay/clipping, configurable global hotkeys, Stream Deck, remote controls | Pending |
| External capture Android encoding, optional remote fan-out | Pending |
| Installers, real-device and competitive gaming benchmarks | Pending |

## Acceptance test sequence

1. Build both projects from the same commit; verify CI test results.
2. Run phone relay and desktop with OBS locally; publish to one authorized unlisted RTMPS destination, confirm actual stream playback.
3. Add a second account with matching settings, then horizontal and vertical feeds configured in YouTube Studio. Verify the PC sends one feed per layout in Android fan-out mode.
4. Disconnect cellular, Wi-Fi, and individual provider connections separately; verify no gaming-route fallback, only affected publisher stops/retries, and other outputs continue.
5. Run screen-off and thermal tests; ensure explicit stop releases sockets, foreground service and wake lock.
6. Benchmark the game with no stream, OBS direct, Stream-sys32 dual-network, Android single-feed, and dual-format. Use identical game settings and comparable match/server conditions. Use `tools/Measure-GameNetwork.ps1` for optional ICMP baseline comparison; use game telemetry for actual RTT/loss and frame times.
7. Verify no key/token leakage in app logs, profile files and artifacts. The compatibility/direct FFmpeg process arguments still expose keys locally; use phone fan-out on shared systems only if the paired phone is trusted.

Resume from these concrete gaps rather than assuming a production release.

## Testing ownership and handoff — 2026-12-06

- Owner: actual Windows UI, OBS integration, hardware capture, route isolation and competitive-game measurements. Use the [first-stream guide](GETTING_STARTED.md) and record commit SHA, Windows build, GPU, adapter choices and the test outcome. Do not share stream keys or pairing tokens in reports.
- Software validation: GitHub Actions Windows and Android builds and automated smoke/unit/media tests. Baseline commit `3ab97b20da8bbf68203459ab3051ca035dadc405` passed [run 47638826769](https://github.com/Anshul-sys32/Stream-sys32/actions/runs/47638826769). Check the latest commit's run before using its artifacts.
- Android real-device validation: hotspot binding, screen-off, cellular loss, thermal shutdown and visual layout remain unverified by CI.
- Newly added regression cases: private IPv4 and exact hostname allowlist, LF/CRLF pairing payload, malformed fingerprint/token, public or noncanonical address, incorrect port and oversized payload.
- Remaining feature roadmap above is not complete. Hardware-dependent work must be evaluated using the acceptance sequence; no guaranteed zero latency or packet loss claims.

## Autonomous development iteration — 2026-12-06

- Baseline after release/update work: both CI jobs passed at `fdf56ef26e05ccfdae4215c6bdbec7d5cfa70dd1` ([run 47639777405](https://github.com/Anshul-sys32/Stream-sys32/actions/runs/47639777405)).
- Direct and Android compatibility publishers now retry independently on transport/process failure with 1/2/4/8-second backoff. Each attempt uses the same route and restarts with FLV header, current metadata and codec configs, and next H.264 keyframe. Bounded queue overflow still isolates the stalled output; never silently drop bytes or switch adapters. Synthetic framing, malformed input and retry-policy tests passed in [run 47640311744](https://github.com/Anshul-sys32/Stream-sys32/actions/runs/47640311744). Real FFmpeg restart/ingest interruption and multi-output fault injection remain unverified.
- Bandwidth planning in Network calculates per-layout and aggregate publishing load with 30% planning headroom; it is not a speed test or live bitrate adaptation. OBS must match the configured bitrate.
- Profiles offers an optional session-only emergency stop shortcut; Windows registration and behavior in games require real testing.
- Destinations offers explicit Windows Credential Manager Save/Load/Forget. Credentials are keyed by account label and ingest server. Profiles remain credential-free. Direct/compatibility FFmpeg publishing still exposes keys to local process arguments; the vault does not remove this limitation.
- Remaining priorities: live fault injection; adaptive rate control; discovery; protected IPv6; GPU compositor/preview; WASAPI mixer; replay/clip; OAuth and platform integrations; external capture; installers and signed release validation. No production or zero-impact claim.

- OBS companion now supports explicit program-scene switching, a bounded on-demand JPEG program snapshot, per-input mute and volume, OBS replay-buffer start/stop/save, and CPU/render/output statistics. All use the existing localhost WebSocket connection, no added encoder or continuous polling. Replay requires OBS's configured buffer; the save request is not proof of a completed file. Native compositor, native mixer, adaptive rate control and native replay remain distinct unfinished features.
- Reconnect/bandwidth/hotkey CI passed ([run 47640458685](https://github.com/Anshul-sys32/Stream-sys32/actions/runs/47640458685)); credential-vault revision CI passed ([run 47640639842](https://github.com/Anshul-sys32/Stream-sys32/actions/runs/47640639842)); initial OBS scene/audio/preview revision CI passed ([run 47640790764](https://github.com/Anshul-sys32/Stream-sys32/actions/runs/47640790764)). Check latest Actions for replay/statistics revision and subsequent changes.

## QR pairing iteration

- Android scans a Stream-sys32-specific QR displayed by the PC, using the Camera2/ZXing scanner adapted from CamRelay. The PC binds a temporary listener to the selected private IPv4 streaming adapter for at most 90 seconds. The QR encodes the PC address, ephemeral TLS certificate fingerprint and random challenge. After user approval, the phone binds its outgoing socket to its configured relay IPv4 address, pins the PC certificate, and transfers the existing relay address, certificate fingerprint and token through TLS. The desktop requires the one-time challenge and matches the claimed relay IP to the actual peer address, then closes the listener on success. No credentials are exported or logged, and the normal relay TLS pin/token checks remain unchanged. The manual paste fallback is retained.
- Android QR request and desktop response parser tests cover malformed payloads, wrong protocol, public IP, invalid ports, wrong challenge and mismatched socket peer. Physical camera orientation, Windows Firewall, Android hotspot connectivity, and successful pairing on a real PC/phone must still be tested. No automatic discovery or route changes are performed.

## UI and migration iteration

- First desktop page now exposes three streaming routes as radio cards with explicit protection labels; internal route indices and compatibility tunnel remain unchanged. Connection fields are contextual; QR pairing is primary and secrets are collapsed. Destination vault/remote IP, OBS connection/camera/studio, logs and advanced output controls are progressively disclosed. Android emphasizes relay status, QR pairing and a single contextual start/stop action. No changes to route binding or encoder behavior.
- OBS migration reads local exports without modification, maps supported quality settings and clean ingest endpoints, displays a confirmation summary and appends disabled output rows. Meld's exported JSON is supported only for an explicit experimental subset; no verified actual export sample yet. Neither migrates scenes, layers, effects or account credentials. Portable native profiles still exclude secrets; no automatic activation.
- Windows UI and migration smoke tests passed [run 47648620920](https://github.com/Anshul-sys32/Stream-sys32/actions/runs/47648620920) (Windows job). Check latest CI for Android and final UI revisions. Real Windows/Android visual checks, OBS/Meld import workflows and native compositor remain outstanding.

## Standalone-first revision

- Standalone GDI desktop capture is now the only exposed capture path. Legacy OBS WebSocket controls and external RTMP capture runtime are removed; original implementation remains in Git history. OBS/Meld are offline import sources only; both migration plans target native desktop capture. Native profiles normalize legacy external capture mode on import.
- Added FFmpeg executable discovery, one-frame encoder preflight, DirectShow audio device detection and explicit first-stream guide. FFmpeg is still a separately installed engine; no OBS/Meld installation required. Native scene compositor, BRB screen, thumbnail/API editing, audio mixing and game-only capture are pending.
- Added SS32/CHECK/1 to authenticate a running phone relay without starting publishing, dedicated manual Pair / verify phone, distinct cellular status and stage-specific QR diagnostics. PC QR listener is TCP 9444 on selected private adapter, manual verification uses outbound TCP 9443. Real hotspot/firewall and Android key handling must still be tested on hardware; original failure root cause has not been confirmed.

## QR certificate compatibility fix

The Windows QR listener now uses a temporary user-scoped PFX import instead of handing an ephemeral RSA certificate directly to Schannel (Windows TLS). The random identity, 90-second challenge window, TLS encryption and exact certificate pin remain. No root certificate is installed and no persistent-key flag is used. Added a live loopback TLS handshake test and wrong-pin rejection to StudioCore.Smoke. The original device error was consistent with the documented Schannel limitation; actual hotspot retest remains necessary.

## Phone TLS compatibility iteration

The PC-to-phone relay handshake is separate from PC QR listener TLS. The Android relay now uses a versioned P-256 ECDSA AndroidKeyStore key and an on-device loopback pinned TLS 1.2 self-test before advertising credentials. All Windows relay operations share actual-IP TLS 1.2 options and retain exact certificate pinning. The old RSA key is not deleted; upgrading changes the relay fingerprint, so users must restart and re-pair. Diagnostics distinguish fingerprint mismatch from handshake failure, with safe exception type/HResult and phone-side status. The change addresses possible provider/signature negotiation issues, not a confirmed device root cause. Hardware/AndroidKeyStore and cross-device handshake verification remain necessary.

## Session-only relay certificate revision

Replaced the AndroidKeyStore-specific key manager with a fresh in-memory RSA identity, Bouncy Castle X.509 certificate construction, and the platform's standard KeyManagerFactory/SSLContext. No provider is globally installed, no certificate is added to the trust store, and no private key is written to disk. Each start creates a new fingerprint and token; users must pair again after restarting. The mandatory pinned TLS 1.2 self-test remains; startup failures distinguish identity creation and local handshake with exception class names only. Added real JVM TLS handshake and wrong-pin rejection tests. Android hardware and Windows-to-phone interoperability still need device testing.

Release publication now requires Android API 35 emulator instrumentation tests using the production RelayIdentity implementation, in addition to host JVM tests and the Windows smoke tests. Actual device verification is still outstanding.

## YouTube OAuth iteration

Read-only Google desktop OAuth authorization in the default browser, PKCE S256 and random state, ephemeral loopback callback, fixed Google endpoints, session-only tokens, channel identity and existing compatible RTMPS stream selection. Keys populate disabled destination rows, never automatically publish. Disconnect clears retrieved keys from tracked rows; Google consent revocation and explicitly saved keys are managed separately. No modifications to relay, pairing or capture. Developer-provided Desktop OAuth JSON and Google Cloud API/consent setup required; live OAuth and API tests with an authorized account pending. Native broadcast creation, thumbnails, direct dual-format control and multi-account token persistence remain future work.

## Official OAuth distribution

Official Windows releases embed only the installed desktop OAuth client ID and client secret from GOOGLE_OAUTH_CLIENT_JSON on the release runner; ordinary CI and source builds remain secret-free. Sign in with Google uses the packaged client directly, and custom client selection stays available under advanced setup. Resource presence and configuration equality are verified without printing credentials. Desktop OAuth credentials are inherently extractable from distributed binaries. Production consent verification and live Google account test remain outstanding.

## Official branding

The approved navy-and-teal relay/play/broadcast logo is now the project wordmark. Small app icons use the cropped symbol with a light mint backing for legibility, including the Windows application resource and Android adaptive/themed launcher. README uses the full logo. Google consent branding remains configured separately in Google Cloud.

## Native engine milestone iteration — 2026-12-09

FFmpeg remains a supported permanent option for AMD/Intel/NVIDIA and CPU users; native engine remains private, imported and experimental. Native frame pacing now schedules actual start-to-start intervals, skips missed slots without bursts, and logs timing even when output stalls. Opt-in native in-place adaptive bitrate is limited to a single shared phone publishing group with complete fresh reports; manual requests disable it for the session. Local relay harness is built-in UI Automation/ADB; initial pairing and start confirmation remain manual. Physical validation, asynchronous multi-buffer NVENC, camera, GPU background effects, GIFs, display/multi-monitor and engine promotion are separate gates. No silent engine fallback.

Native GIF iteration: managed WIC decoding and bounded per-group frame cache, one opaque full-canvas GIF up to 640×480, 120 frames and 32 MiB decoded, 10 FPS maximum overlay updates, GPU composition through existing v0.1.4 layer API. Optimized subrectangles/transparency remain unsupported; invalid assets are rejected before session startup. Physical WIC and GPU validation still required. Frames update only with fresh approved WGC content, no changes to privacy slate or FFmpeg.

## Combined native candidate v0.2.0 / desktop v0.4.44
Experimental imported engine only. Adds selected-monitor WGC (explicit identity, topology guard), Media Foundation camera with exact unique name, one camera owner and bounded latest-frame cache, GPU mask compositing/blur, reusable GIF layer bitmaps, optional single-flight NVENC completion events limited to local tests. CPU inference and camera BGRA copy remain. No full multi-monitor mosaic, multi-flight live NVENC or stable promotion yet. Test all features together with new bounded numeric events and 4 MiB log rotation. FFmpeg remains independent and supported.

Cross-device evidence added: Android discard begin/end numeric logcat events, desktop configuration/source/camera timing/failure events and bounded test timeline with phone frame and termination counters. Physical testing is still required; no target FPS or decoded-image guarantee.

## Physical local-relay test follow-up
Phone received 2542 AVC frames, 2109 AAC frames, 27 IDRs, 11908450 bytes in 49158 ms; ended EOF. Desktop native audio clock measured +11591.7072 samples before worker 3 failed. Bounded native-only recovery fills positive transient gaps up to 750 ms with silence, discards the delayed block, and drops ahead-of-clock blocks. Longer discontinuities still stop the session; no timestamp regression or FFmpeg fallback. GPU mixer processing over 60 ms is muted and logged. Capture slate diagnostics now distinguish stale approved source from lost approval without weakening 180 ms freshness. Regression tests cover the observed sample error. Physical retest required.

## v0.4.46 live trial
Remove only the local-relay restriction on optional native v0.2.0 NVENC completion events. Keep experimental opt-in, explicit start consent, destination validation, privacy/freshness checks, bounded audio recovery, and no automatic fallback. The Android raw encoder and automated discard harness retain their local-only guards. No private engine rebuild is needed. User reports smooth local tests; real platform interoperability is not yet verified.

## v0.4.47 extensions and comments
Private SYS32-Extensions catalog initialized; first data-only video enhancement package, SHA-256-pinned store download and bounded manual import. Engine v0.2.1 adds optional GPU filter host. UI adjusts before next stream; no arbitrary code execution or dynamic shader imports. YouTube comments resolve actual running ingest/broadcast bindings and refresh metadata without changing publishing; multiple matches are explicit choices. Expired authorization/manual RTMP are explained. No provider hardware validation yet.

## Custom scenes and scene cue
Reused the layout editor in image-only static scene mode with persistent named compositions, independent horizontal/vertical canvases and bounded four-scene library. Native live selection reuses existing break-layer GPU slot and forces IDR on scene change; ending restores previous custom scene. FFmpeg can assign a custom scene to existing break/ending slots (landscape composition fitted to output). Added validated short PCM WAV cue, local notification on both engines or outgoing native mixer insertion after capture privacy checks. No new native DLL required. Hardware and UI validation pending.

Follow-up: break and ending both restore the previous custom scene; persist custom settings and cue controls. Added CPU-only tests for the short WAV parser, gain/ramp, saturating mix, exact cursor, and rejected invalid sample rate. Native transition sound is a bounded CPU mix after GPU audio (not an extra GPU dispatch).
## v0.4.49 scene layer extension contract
Added text style/template layers, GIF support in custom scenes, a session-scoped allowlisted JSON input and manual overrides, isolated STA raster worker with cached assets, and numeric scene/update diagnostics. Gameplay text updates independent GPU layers; custom animated scenes use bounded CPU composition and upload, not a new native GPU compositor. FFmpeg text and assigned break/ending scenes remain static snapshots. No actual tracker provider or executable plugin loader. Hardware validation pending.

## v0.4.50 dynamic image providers
Bound image assets by ID, manual mapping or explicitly imported sibling-file manifest, bounded validation/staging/cache, fallback/transparent rendering, live GPU layer upload on selection change. Text and image keys share the same atomic snapshot. Fix the v0.4.49 duplicate local variable build failure. Native engine unchanged; FFmpeg static fallback only. No actual rank provider yet.

## Configurable scene hotkeys
Removed Ctrl/Alt requirement, added individual keys, mouse buttons and modifier combinations, per-scene persistent ID mappings plus ending/return shortcuts. Existing default chords and emergency stop remain; non-consuming single/mouse observation only during sessions. Conflict validation and press-gate tests. No native engine change.
