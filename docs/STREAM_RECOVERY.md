# Stream recovery and health

## Default media protection

- Each desktop publishing attempt has its own 4 MiB / 1,024-entry queue, and each Android fanout destination has its own 8 MiB / 1,024-tag queue. Queued media older than 2.5 seconds causes a discontinuity and fresh publishing connection, rather than replaying an old backlog. Socket, encoder and platform buffers are additional; this is a queue-age limit, not a guaranteed end-to-end latency.
- Reconnection discards buffered media, resets timestamps and waits for a fresh video keyframe plus cached AVC/AAC configuration. A stalled output never blocks distribution to another output. Recording retains its independent queue and does not restart on network failure. Disk failure is still possible.
- Android uses a watchdog for blocked publishing writes (approximately 3.5 seconds), bounded connection/handshake attempts, nonblocking media ingestion and a separate periodic telemetry worker. RTMP inbound control memory is bounded. There is a global 16-publisher admission limit on the phone.
- Selected Cellular/Wi-Fi uplink loss closes publishing sockets, not local media/control sockets. Publishers retry on the selected validated transport only, without fallback. Temporary PC-to-phone loss creates a fresh pinned TLS session on the original selected adapter, with capped exponential retry delay (1, 2, 4, 8, 16, then 30 seconds). The Android compatibility tunnel also has bounded write watchdogs and retries. Explicit RTMP publish rejection stops that fanout publisher; verify its key and permissions before restarting. Transient reconnects continue until stopped.
- No automatic fallback to gaming Ethernet or a different adapter. Loss of the streaming adapter alone does not stop capture; the exact original address/interface must return. An unsafe gaming default route still stops the session. Restarting the relay may generate a new pairing identity, which requires re-pairing. Experimental phone camera offload remains fail-closed if its processing link fails (no raw camera disclosure).
- Update both clients together for SS32/FANOUT/2. The updated Android relay accepts older FANOUT/1 clients, but the new desktop requires FANOUT/2 for its heartbeat and health telemetry.

## Health panel

Desktop: Live monitor → Stream recovery and health. Android: Overview → Live studio. Fanout metrics include per-target socket write bitrate, queue bytes and age, discarded media tags, retry count and age of a peer RTMP acknowledgement if the peer sends one. PC-link queue counters are per connection attempt. Counters are not rendered-frame counts. Stale telemetry and no reported upload progress are shown explicitly.

A successful socket write or RTMP peer ACK does not prove provider ingest, transcoding or viewer playback. Optional Capture → Check authorized platform health uses read-only metadata requests over the PC default network roughly once per minute, without sending media. Only destinations matched to authorized imported keys/servers are checked. YouTube reports actual ingest status and health via liveStreams status. Twitch and Kick report channel live/not-live, not per-frame ingest; those statuses may lag. The app does not automatically restart based solely on API status. Manual RTMP destinations have transport-level telemetry only.

## Adaptive bitrate

The conservative quality advisor requires sustained congestion across all selected destinations (not one failed destination), with some observed upload progress. It does not probe dead connections. Suggestions can be applied after stopping the current session.

Capture → Experimental adaptive bitrate → Allow controlled bitrate restarts is **off by default**. This is eligible only for phone fanout sessions without local recording, camera or break scenes. The existing FFmpeg CLI encoders cannot be universally reconfigured in place: a rate change restarts capture and briefly interrupts all outputs, which may cause the provider to end a broadcast. It never silently restarts a protected camera scene or recording. At least 60 seconds between capture generations, five sustained congestion samples before a reduction, at least 90 healthy samples before a gradual increase, original bitrate as ceiling and 500 kbps floor. Stop button, emergency hotkey, unsafe route or changed monitor prevent automatic restart. No extra encoder is launched for rate control.

## Validation

CI includes deterministic queue-age/byte/tag limits, isolated overflow, fresh-keyframe bootstrapping, strict telemetry parsing, shared-congestion policy and gradual restoration tests. A host-side FFmpeg integration test injects two failed connection attempts into one of two local RTMP destinations while the other continues, verifies successful recovery without reconnecting the healthy receiver and checks the recovered first video frame is a keyframe.

Still validate with a private/unlisted test broadcast on physical devices: throttle cellular uplink below aggregate bitrate, toggle cellular, disconnect and reconnect the PC streaming adapter with the same address, block one ingest, stop while reconnecting, test long outages, check recording integrity, confirm network adapter counters and gaming ping, and verify provider health and adaptive restart behavior on each encoder. Synthetic tests cannot establish real-device behavior or zero gameplay latency impact.
