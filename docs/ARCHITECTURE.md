# Stream-sys32 architecture

Status: design, not a released streaming application.

## Product modes

| Mode | Game path | Stream path | Publisher |
|---|---|---|---|
| Direct | OS default | selected/default | PC |
| Dual-network | Ethernet | Wi-Fi/mobile hotspot or USB tether | PC |
| Android relay | Ethernet | local Wi-Fi/USB to phone, cellular uplink | Phone |
| External capture (later) | Ethernet | phone cellular | Phone with compatible UVC capture |

Encode H.264/AAC once on the PC, preferably using NVENC, AMF or QSV, and fan out compressed packets instead of starting a separate encoder for every destination. For Android relay, send a single compressed feed to the phone and remux/publish without re-encoding when compatible. Raw wireless video is not the default.

## Components

- Windows native desktop: C#/.NET UI and session coordinator; OBS-compatible ingest initially, then standalone capture via Windows Graphics Capture/DXGI and WASAPI, hardware encoders; no game injection.
- Android native: Kotlin/Compose, foreground relay service, authenticated pairing, explicit cellular network selection, independent destination workers.
- Media engine: FFmpeg/libavformat or equivalent with controllable socket I/O; encrypted SRT or authenticated encrypted local transport, RTMPS publishing where supported.
- Optional user-hosted fan-out: one upstream to an external relay for constrained cellular upload; never mandatory.
- Shared session protocol: versioned capabilities, session IDs, explicit consent, bounded queues, independent destination health and keyframe-aware recovery.

## Competitive mode invariants

1. Never modify default routes or game settings silently. Verify Ethernet is the default game path for both IP families; guide the user if not.
2. Bind streaming data sockets to the chosen interface (Windows IP_UNICAST_IF/IPV6_UNICAST_IF plus source address, Android Network socket factory/bindSocket and network-specific DNS). Test both address families separately. Disable unsupported families rather than allowing fallback.
3. On link failure, stop or degrade stream; never fail over onto the protected gaming interface without explicit user consent.
4. Use finite per-destination buffers, disconnect stalled publishers, resume at a keyframe, and keep capture non-blocking. No retry storms.
5. Monitor actual adapter bytes, queue depth, send rate, packet loss where observable, capture/encode lag, GPU load and frame-time impact. Game telemetry must be passive or opt-in; ICMP probes are only proxies for game RTT.
6. No claim of guaranteed zero ping spikes or FPS loss. Shared hardware, unrelated network traffic and ISP/mobile congestion remain possible.

## Milestones

- [ ] M1: Windows adapter inventory, interface-specific TCP/UDP/DNS, fail-closed route tests, local OBS ingest and one RTMPS publisher.
- [ ] M2: Encode-once independent multistream fan-out, reconnects, bounded buffering and platform-compatible profiles.
- [ ] M3: Kotlin companion, local encrypted pairing, cellular-bound publishing, Wi-Fi/USB relay, lifecycle and thermal/battery tests.
- [ ] M4: Standalone hardware capture, audio mixer, overlays, native desktop controls and Android remote monitoring.
- [ ] M5: Adaptive performance controller, optional self-hosted relay, real-device integration and gaming A/B benchmarks, packaging.

## Bandwidth planning

At 6 Mbps video per output, three direct destinations use about 18 Mbps upstream (before audio and overhead). Phone relay still needs the same cellular aggregate but only one 6 Mbps PC-to-phone feed. External fan-out can reduce mobile uplink to one feed. Allow headroom for protocol overhead and rate variation.

## Security and validation

Keep stream keys in Windows credential storage/Android Keystore-backed encrypted storage; redact logs, use RTMPS certificate verification, authenticated and encrypted LAN pairing, explicit user start/stop and no open proxy. Review platform simulcast rules, Android foreground-service restrictions, and dependency licensing before release. Test link loss, dual-stack routing, stalled targets, phone screen-off, carrier tethering restrictions, battery/heat, and baseline vs streaming game frame times and ping percentiles. No silent cross-interface fallback.

## References

- https://learn.microsoft.com/en-us/windows/win32/winsock/ipproto-ip-socket-options
- https://developer.android.com/reference/android/net/ConnectivityManager
- https://ffmpeg.org/ffmpeg-protocols.html
- https://obsproject.com/kb/hardware-encoding
