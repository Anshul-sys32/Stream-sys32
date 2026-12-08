# Streaming quality, network planning and troubleshooting

This guide describes independent destination bitrate behavior and practical starting settings. Platform guidelines may change; always verify your channel's supported ingest. No profile guarantees a particular game FPS or zero dropped frames.

## Choose a route using upload, not download

Test the router and phone cellular connection separately against the same test server where possible. Check upload throughput, idle and loaded latency, packet loss and stability at the time you actually stream. A short speed test is not proof of sustained ingest quality. Prefer Ethernet on the gaming PC; stop background uploads and repeat a representative 10–15 minute test.

| Example link | Download | Upload | Idle / upload-loaded ping | Recommendation |
| --- | ---: | ---: | --- | --- |
| Router | 77.81 Mbps | 46.96 Mbps | 16 / 13 ms | Direct stream over router; monitor shared game latency |
| Cellular | 173.74 Mbps | 1.10 Mbps | 50 / 367 ms | Not suitable for normal gaming streams |

Illustrative measured case; different speed-test servers were used, so treat latency comparison as approximate. Phone relay now supports explicit Cellular or Wi-Fi egress; choose Wi-Fi for a reliable router uplink. Shared router capacity is not independent. Dedicated network is useful with a genuinely separate streaming route.

## Recommended video settings

Open **Settings → Video & audio**. Choose Automatic or h264_nvenc (NVIDIA), h264_amf (AMD), h264_qsv (Intel); libx264 is CPU encoding. Enable preferred GPU capture/scaling. In Display & apps, select the corresponding 720p or 1080p output.

| Profile | Resolution | Output FPS | Video bitrate (kbps) |
| --- | --- | ---: | ---: |
| Low-overhead competitive gaming | 1280×720 | 30 | 3,000–4,500 |
| Shared multistream, smooth gameplay | 1280×720 | 60 | 4,500 |
| Shared multistream, higher resolution | 1920×1080 | 60 | 6,000 |
| YouTube-only smooth gameplay | 1280×720 | 60 | 8,000 |
| YouTube-only high quality | 1920×1080 | 60 | 17,000 |

Platform-specific reference targets for conventional H.264 live ingest:

| Platform | 720p60 | 1080p60 |
| --- | ---: | ---: |
| YouTube | 8,000 | 17,000 |
| Twitch | 4,500 | 6,000 |
| Kick | 5,000 (starting target) | 6,000–8,000 |

Sources: [YouTube live encoder settings](https://support.google.com/youtube/answer/2853702), [Twitch broadcasting guidelines](https://help.twitch.tv/s/article/broadcasting-guidelines), [Kick encoder requirements](https://help.kick.com/en/articles/14994318-obs-or-streamlabs-not-connecting-to-kick). Kick's 8,000 kbps is a ceiling, not a target for every channel. Shared 4,500/6,000 targets reduce encoder load; alternatively set independent destination overrides to match the platform.

The app sets H.264 video target/max rate and a two-second rate-control buffer, GOP size of two seconds, AAC stereo 160 kbps at 48 kHz. It does not expose independent NVENC P1–P7, look-ahead, multipass or strict CBR controls; do not assume a provider-specific encoder preset or guaranteed strict CBR. Check actual provider acceptance. Enhanced Broadcasting and independent per-platform encoding are not implied by ordinary multistream.

720p vertical is 720×1280, 1080p vertical is 1080×1920. Each orientation is a separate encode. Video quality offers FPS presets (15, 24, 25, 30, 45, 50, 60) or custom integer 15–60. Default, per-destination and live bitrate controls offer presets or custom 500–25000 kbps; per-destination Use default inherits the shared bitrate. Selected-app GPU capture supports up to 60 source FPS via Settings → Experimental → Selected-app source FPS limit; compatible capture stays capped at 30. Repeated frames do not improve motion. Higher settings require actual encoder and platform acceptance; live bitrate changes still reconnect publishers.

## Calculate upload before going live

Every enabled publishing row/account counts once. The default bitrate is inherited unless overridden on the destination card. Identical orientation and bitrate share an encoded group; up to four groups including recording.

```text
Per destination Mbps = (video kbps + 160 audio kbps) / 1000
Total publishing payload = sum of each enabled destination payload
Suggested minimum measured upload = total publishing payload × 1.30
```

The 30% planning headroom is the app's estimate, not a guarantee; allow more for variable networks, other traffic and platform-specific guidance. Direct/Dedicated upload carries every destination. Phone relay sends one encoded feed per distinct orientation/bitrate group across the local link, then the phone's selected uplink carries every destination; compatibility tunnel carries aggregate traffic. Local recording is not a remote destination.

| Example | Publishing payload | With 30% headroom |
| --- | ---: | ---: |
| YouTube 720p60, 8,000 kbps | 8.16 Mbps | 10.61 Mbps |
| YouTube 1080p60, 17,000 kbps | 17.16 Mbps | 22.31 Mbps |
| 3 destinations at 4,500 kbps | 13.98 Mbps | 18.17 Mbps |
| 3 destinations at 6,000 kbps | 18.48 Mbps | 24.02 Mbps |
| 3 destinations at 8,000 kbps | 24.48 Mbps | 31.82 Mbps (not Twitch's normal recommended rate) |

With the example 46.96 Mbps router, three 6 Mbps outputs leave about 22.94 Mbps above the planning budget; one YouTube-only 17 Mbps stream leaves about 24.65 Mbps. This is bandwidth headroom, not encoder headroom. A separate 17+6+8 Mbps per-platform configuration uses 31.48 Mbps payload and 40.92 Mbps with 30% headroom; it requires three simultaneous encoder groups and may be too demanding for a laptop. Do not use 17,000 kbps for Twitch/Kick. Use the built-in Bandwidth estimate page and confirm real ingest before increasing rates.

## Competitive gaming tuning (including GTX 1650 laptops)

1. Measure game FPS, 1% lows/frame times, GPU 3D/Video Encode, CPU, temperatures and ping without streaming. In Task Manager choose the appropriate GPU engine graph rather than relying only on aggregate GPU usage.
2. Start at 720p30, 3,000–4,500 kbps, Automatic or compatible NVENC, one horizontal destination, no camera, no custom layout, no break/ending overlays, preview off. Test capture engine and a local recording.
3. Use preferred GPU capture/scaling. For selected-app privacy, use GPU window capture if available; it still requires a readback and some CPU work. Do not broaden capture scope merely to gain FPS.
4. Test the same gameplay with one real destination for 10–15 minutes. Cap game FPS to a sustainable value that leaves rendering headroom. Confirm stream smoothness, provider ingest and microphone.
5. Change one variable at a time: 60 FPS for a supported display source, then resolution or bitrate, then extra destinations or scene effects. Higher bitrate mainly changes network demand; higher resolution, FPS, capture and composition can increase compute load. Phone relay offloads distribution, not all PC capture or encoding.
6. If FPS drops sharply, return to 720p30, disable preview and expensive scenes, check encoder and capture pipeline, and compare a local recording against a live test. Lowering bitrate alone is unlikely to fix severe rendering contention.

## Troubleshooting

| Symptom | Action |
| --- | --- |
| NVENC API mismatch / driver too old | Update to a compatible GPU driver if supported, or try the app's verified older FFmpeg compatibility build via Capture engine and diagnostics. Use Automatic and test again. Do not install an untrusted binary or assume GPU encoding is active. |
| FFmpeg capture exit -22 / preflight failure | Open capture diagnostics, verify executable and driver, try a single display or supported approved window and simple 720p30 output. Use the redacted error details. Do not assume a specific cause from the exit code alone. |
| Game FPS or frame-time spikes | Compare local recording vs network stream, GPU engine utilization and temperatures. Reduce resolution/FPS, preview and complex scenes. Keep hardware encoding if compatible. |
| Black/privacy screen in selected-app mode | Confirm approved executable and foreground identity, try borderless mode and run GPU preflight. Use explicit compatibility capture if needed; never bypass protected content. |
| No microphone on stream | Select the exact USB microphone in Audio & camera; verify Windows microphone permissions, Start with microphone muted and PTT. Use live mic toggle (Ctrl+Alt+M default); test actual local recording and provider playback. In PTT mode rearm and press/hold again. |
| No game audio | Select separate system/game audio input or check selected-app audio support (Windows build 20348+). On older Windows builds use a suitable display-mode audio device; do not assume process audio is supported. |
| Dropped network frames / high ping | Reduce the affected destination bitrate, shared default, or destination count, use Ethernet, pause other uploads and check sustained upload plus loaded latency. Distinguish game FPS issues from network drops. |
| Phone TLS handshake / EOF | Update both apps, restart relay, scan a fresh QR or manually pair. Check hotspot IPv4, private firewall and correct adapters, date/time and certificate pin. Never disable TLS/pinning or share token. Copy sanitized diagnostic stage. |
| YouTube not actually live | Confirm the correct enabled prepared/bound stream, wait for local ingest and check provider status. Managed events publish only after confirmed ingest; manually retry in YouTube control room if needed. Avoid competing encoders and duplicate events. |
| Live bitrate unavailable | Recording, phone camera effects, pending YouTube publication or unconfirmed gain/control operation can block it. Change before starting next session. A confirmed live change reconnects capture and publishers briefly. |
| Missing viewer count or comments | Connect authorized accounts, select the broadcast/chat room and verify provider permissions. Viewer counts are polled about every 30 seconds while a room exists and can be unavailable; Kick incoming chat requires a configured authorized transport. |
| Stream not ended after stopping | Check provider dashboard; complete the broadcast there if necessary. Ending screen alone does not stop stream or audio. |

For help include app versions, Windows build, GPU/driver, FFmpeg version, selected capture pipeline, route, resolution/FPS/bitrate, destination count and sanitized diagnostics. Never include stream keys, OAuth tokens, client secrets or pairing credentials.

See [Getting started](GETTING_STARTED.md), [encoder compatibility](ENCODER_COMPATIBILITY.md), [GPU capture](GPU_CAPTURE.md), [relay TLS](RELAY_TLS_HOTFIX.md), [live monitor](LIVE_MONITOR.md) and [live extensions](LIVE_STUDIO_EXTENSIONS.md).

## Independent live bitrate controls

In Destinations, enter a bitrate override per enabled account, or leave blank to inherit the default. Open Monitoring & Controls → Adjust bitrate, select a destination (or All destinations), enter 500–25,000 kbps and confirm. All destinations clears the current session's overrides; individual changes preserve the other rates. Changes are session-local and all publishers reconnect; not seamless. The new encoder group plan is tested after stopping capture; if it fails, the session stops rather than changing route or silently lowering quality. Recording and phone camera effects block live changes. Shared-rate automatic adaptation is disabled when overrides are active. The setup profile remains unchanged by live adjustments. Use identical rates to reduce concurrent encoder count.
