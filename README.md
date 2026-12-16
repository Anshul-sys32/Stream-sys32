<p align="center"><img src="assets/stream-sys32-logo.png" alt="Stream-sys32 official logo" width="192"></p>

# Stream-sys32

**Game first. Stream everywhere.**

Experimental native Windows and Android streaming toolkit for competitive gamers. Capture gameplay independently, encode H.264/AAC, and publish to multiple accounts on YouTube, Twitch and Kick. OBS and Meld are optional offline profile-import sources, not runtime dependencies.

[Download releases](https://github.com/Anshul-sys32/Stream-sys32/releases) · [Builds and tests](https://github.com/Anshul-sys32/Stream-sys32/actions) · [Proprietary license](LICENSE)

## Quick start

1. Extract the Windows release ZIP. Install the .NET 8 Desktop Runtime and a compatible FFmpeg build if needed. Install the matching Android release only if using Phone relay. See [installation and pairing](docs/GETTING_STARTED.md).
2. Open **Settings → Accounts & login** and connect the desired channels. YouTube supports preparing or including existing broadcasts; Twitch and Kick support account imports or advanced manual RTMPS destinations.
3. In **Settings → Video & audio**, choose Automatic or a supported hardware H.264 encoder, enable preferred GPU capture/scaling, and set bitrate and FPS. Test the capture engine.
4. Return to **Studio** and choose **Connection**.

   | Mode | Use when |
   | --- | --- |
   | Direct stream | One reliable internet connection, such as a fiber router; gaming and streaming share the system route. |
   | Phone relay | Phone Cellular or Wi-Fi upload is reliable; select its uplink on Android. Windows requires distinct local gaming and relay adapters. |
   | Dedicated network | A separate Windows network adapter and uplink can carry streaming traffic. |

5. In **Display & apps**, choose 720p or 1080p and the display or approved apps. In **Audio & camera**, select a separate microphone and game audio; confirm mute/PTT state. Camera is optional.
6. In **Destinations**, enable only intended channels and orientations. In **Scenes**, configure layouts, break/ending images and an optional prepared YouTube broadcast thumbnail.
7. Select **Review stream** to check the summary and bandwidth estimate. First test a local MKV recording (all publishing destinations disabled), then a private/unlisted or authorized test broadcast.
8. Start streaming. Confirm provider ingest, actual audio/video and game performance. Use **Stream health** for diagnostics, **More controls** for bitrate and **Chat** for comments. **Share stream link** copies viewer URLs for identified active destinations. The YouTube control room includes an **Enable vertical stream in YouTube Studio** browser shortcut for manual [Vertical Canvas configuration](docs/YOUTUBE_DUAL_FORMAT.md). Stop the session and confirm the platform has ended the broadcast.

## Recommended starting quality

| Goal | Resolution | FPS | Video bitrate |
| --- | --- | ---: | ---: |
| Competitive gaming / low overhead | 720p | 30 | 3,000–4,500 kbps |
| Smooth YouTube gameplay | 720p | 60 | 8,000 kbps |
| High quality YouTube only | 1080p | 60 | 17,000 kbps |
| YouTube + Twitch + Kick (shared rate) | 720p60 or 1080p60 | 60 | 4,500 or 6,000 kbps respectively |

These are starting targets, not measured performance guarantees. Each destination can override the default bitrate; equal orientation and bitrate share an encode (up to four distinct groups including recording). Live rate changes reconnect all publishers after confirmation. GPU selected-app capture supports a configurable source target up to 60 FPS; compatible capture remains capped at 30 FPS. A higher output rate can repeat source frames. Prefer 720p30 if gameplay frame times suffer. Check platform requirements and sustained upload capacity before increasing quality.

**Example:** a stable 47 Mbps router can comfortably budget three 6 Mbps destinations (about 24 Mbps including the app's 30% headroom). A 1.1 Mbps cellular upload is unsuitable for these gaming profiles, regardless of download speed. Use Direct stream over the router, or select Wi-Fi in the Android relay if its uplink is the router. Shared internet capacity is not isolated.

[Full streaming quality, bandwidth calculations and troubleshooting guide](docs/STREAMING_GUIDE.md)

## Appearance

Studio violet is the default purple/navy theme on Windows and Android. The [Windows workspace](docs/HIERARCHICAL_WORKFLOW.md) opens on the canvas with a toolbar that changes during live sessions. Studio crimson is an additional optional theme. Windows also offers the original Studio teal, Daylight, Midnight blue and Warm graphite under Settings → Appearance & themes. See [Studio appearance](docs/STUDIO_APPEARANCE.md).

## Documentation

| Guide | Contents |
| --- | --- |
| [Getting started](docs/GETTING_STARTED.md) | Installation, route selection, setup, recording, first broadcast |
| [Streaming guide](docs/STREAMING_GUIDE.md) | Bitrate, multistream bandwidth, performance tuning, troubleshooting |
| [YouTube workflow](docs/YOUTUBE_STANDALONE.md) / [existing broadcasts](docs/RELAY_INTEROP_BINDING.md) | Prepare, bind and publish after ingest |
| [Platform accounts](docs/PLATFORM_ACCOUNTS.md) / [multi-account](docs/MULTI_ACCOUNT.md) | OAuth, account setup, custom destinations |
| [GPU capture](docs/GPU_CAPTURE.md) / [GPU window capture](docs/GPU_WINDOW_CAPTURE.md) / [encoder compatibility](docs/ENCODER_COMPATIBILITY.md) | Hardware capture, scaling and compatibility |
| [Microphone](docs/MICROPHONE_CONTROLS.md) / [PTT](docs/PUSH_TO_TALK.md) / [audio mixer](docs/LIVE_AUDIO_MIXER.md) / [selected-app audio](docs/SELECTED_APP_AUDIO.md) | Audio routing and controls |
| [Layout editor](docs/LAYOUT_EDITOR.md) / [live extensions](docs/LIVE_STUDIO_EXTENSIONS.md) / [monitor and comments](docs/LIVE_MONITOR.md) | Scenes, thumbnails, live bitrate, viewer counts |
| [Relay TLS](docs/RELAY_TLS_HOTFIX.md) / [recovery](docs/STREAM_RECOVERY.md) | Pairing and reconnect behavior |
| [Architecture](docs/ARCHITECTURE.md) / [progress](docs/PROGRESS.md) / [releasing](docs/RELEASING.md) | Implementation status, development and releases |

## Development

- Windows desktop: [src/Desktop/](src/Desktop/), .NET 8 SDK.
- Android Studio project: [android/](android/), JDK 17 and Android SDK 35.
- See [build and testing instructions](docs/GETTING_STARTED.md) and the [release pipeline](docs/RELEASING.md).

Stream-sys32 is experimental. CI validates builds and selected behavior, not real-device GPU performance, platform authorization, physical relay interoperability or guaranteed stream stability. Protected routes stop rather than silently falling back. Never share stream keys, OAuth credentials or relay pairing details.

## Support the developer

[☕ Buy me a coffee](https://support.anshulchauhan405405.workers.dev/) — optional support for Anshul Chauhan's independent development work. The contribution page is currently in test mode; real payments are not yet enabled.

Optional experimental GPU-first engine (NVIDIA NVENC) reduces redundant processing and adds capture CPU diagnostics. See [GPU capture](docs/GPU_CAPTURE.md). An imported private native extension (v0.2.0) supports experimental end-to-end selected-window GPU composition and direct NVENC texture encoding, native audio/muxing/publishing, with limited GIF support and opt-in in-place adaptive bitrate in v0.4.44. The v0.2.0 candidate adds explicit monitor selection, native Media Foundation camera and GPU mask composition, plus an opt-in completion-event NVENC mode (live publishing enabled in v0.4.46). Physical hardware validation is still required. FFmpeg remains a permanent supported alternative for AMD, Intel, NVIDIA and CPU users; no automatic mid-stream fallback.

Test performance without going live: select standard Phone relay, pair Android, then enable Phone relay stress test at Go live. The phone receives and discards media locally. See [getting started](docs/GETTING_STARTED.md) and the [local native relay validation harness](docs/LOCAL_RELAY_VALIDATION.md).

Optional **Settings → Extensions** includes a store, manual JSON integration and installed Video Enhancement settings. v1.0.0 requires native engine v0.2.1 for GPU high-quality cubic scaling and bounded sharpening/color correction; settings take effect at the next stream. Private catalog downloads require manual browser access until public. FFmpeg remains unchanged.

**Scenes → Scene editor & library** saves named static image compositions with drag/resize/crop/layer ordering. Native users can switch saved scenes live; FFmpeg users can assign saved scenes to break/ending. Optional short PCM WAV sound plays on confirmed user scene changes, locally or in the native outgoing audio mix. No automatic privacy-slate sound.

Custom scene and layout text layers accept bounded live data templates; native sessions may use manual updates or explicitly selected local JSON from future extensions. Native custom scenes also support bounded GIF playback. FFmpeg text is static at startup. See [custom scenes](docs/CUSTOM_SCENES.md).

## License

Stream-sys32 is proprietary software owned by Anshul Chauhan (Fameless). Copyright © 2026 Anshul Chauhan. All rights reserved. See the [Proprietary Software License](LICENSE). Existing third-party licenses and previously granted license rights remain unaffected. Official releases may be used for personal and professional streaming, including monetized content. Public repository access does not grant unrestricted source-code reuse; applicable GitHub terms and existing license rights still apply.
