# Experimental phone video encoding

Settings → Experimental → Offload H.264 video encoding to Android (off by default).
Independent quality: 720p/1080p, 15–60 integer FPS (presets or custom), 500–25000 kbps (presets or custom). Defaults 720p30, 4500 kbps. Settings apply to the next test; normal streaming settings are unaffected. Selected GPU window capture matches the experimental output FPS; compatible window capture remains capped at 30.

Phase 1 is a video-only local relay stress test, not internet publishing. It uses a single horizontal test feed independently of destination overrides. Disable recording, audio, microphone, camera, break/ending screens and custom layout. Existing normal streaming remains unchanged.

The PC captures the selected desktop or approved window and converts/resizes to raw I420 via FFmpeg. No PC H.264 encode occurs. Existing selected adapter and pinned TLS carry fixed-size frames. Android selects a hardware AVC MediaCodec encoder with the requested size, rate and bitrate, fills YUV planes, and supplies the optional existing phone hardware preview before discarding encoded output. Android 10+ and compatible hardware required. No software or PC fallback.

Raw local bandwidth before overhead: 720p30 332 Mbps; 720p60 664 Mbps; 1080p30 746 Mbps; 1080p60 1493 Mbps. Bitrate changes the encoded target, not the raw link requirement. Hotspot band or negotiated PHY rate is not sustained application throughput. Slow links backpressure the source and may hurt game performance. Compare gameplay FPS, 1% lows, PC CPU/GPU use, phone temperature, raw receive rate and actual encoder output FPS with the normal NVENC stress test. Phone preview is optional. Desktop encoded preview is unavailable in raw mode. No platform publishing, audio encoding, scenes, or recording in this experiment.

Device tests required: hardware encoder configuration and YUV plane correctness, sustained 720p30, increasing resolution/FPS, preview, stop/disconnect/restart, privacy slate on focus switch, and thermal behavior. CI cannot verify these device-specific properties.
