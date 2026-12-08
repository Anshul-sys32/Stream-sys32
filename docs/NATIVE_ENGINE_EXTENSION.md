# SYS32 Native Engine extension

Optional independently distributed Windows x64 module (ABI 1). The public Stream-sys32 repo does not contain the private engine source or binaries, credentials, or a downloader.

1. Obtain the trusted private release ZIP separately; verify the separate ZIP SHA-256 file against the downloaded package.
2. Desktop → Settings → Experimental → Native engine extension → Import and install extension. The importer checks the root-only manifest, DLL SHA-256, package limits, Windows x64 PE header and supported version. It never extracts arbitrary paths or loads the DLL during import. Manifest hashes detect corruption, not publisher identity. Native DLLs execute with the app's permissions: install only a package you trust.
3. Enable the extension for the next session; choose GPU selected-app capture and approve the target app in Display & apps. Session preflight securely loads the selected local DLL and checks its ABI and GPU availability. Opt-in resets when the app restarts.
4. Capture uses GPU WGC resize and I420 readback (1.5 bytes/pixel instead of 4). The existing foreground identity checks are retained; unapproved/stale frames use a limited-range black privacy slate. No fallback to desktop capture. FFmpeg still handles composition, audio mixing, encoding and transport. This is not a full native replacement for FFmpeg.
5. Compare CPU use, GPU use, game 1% lows and actual captured/encoded FPS to the built-in GPU path. Disable or uninstall the extension from the same page when idle.

The ZIP is validated and stored under the current user's LocalApplicationData; no elevation or PATH changes. The loaded DLL is not redistributed with the public desktop build. Physical hardware testing is necessary.

## GPU audio (v0.1.1)

Import the v0.1.1 private ZIP, enable native GPU capture, and enable GPU audio processing. Selected-app PCM is captured through the existing approved WASAPI source at 44.1 kHz. Microphone/device acquisition uses the existing DirectShow/FFmpeg CPU PCM capture adapter at 48 kHz. The GPU receives 20 ms blocks, linearly resamples selected-app audio, applies independent gains, mixes stereo and clamps peaks; 48 kHz PCM returns to the downstream AAC encoder. The native mixer uses fresh one-block mailboxes, inserts silence for unavailable input, and discards stale data. No long input queues or automatic CPU fallback. PTT and selected-app approval are rechecked before forwarding mixed output. Compare GPU dispatch/readback times in logs (20 ms block period), audible continuity and A/V sync on hardware; WARP tests alone cannot establish latency or audio quality. Linear block resampling and mailbox timing are experimental, not a production-grade clock-drift solution.

## Experimental native development (0.1.2)

Settings → Experimental → Native engine extension accepts ABI 1 v0.1.2 while retaining older supported packages. Test native codecs runs an explicit synthetic AAC encode and reports the NVIDIA driver's maximum API; it does not open a video encoder, microphone or stream. Native WASAPI acquisition is an additional opt-in alongside native GPU audio processing. Active capture endpoints must match the selected name uniquely or an exact endpoint ID; there is no default-device fallback. Selected-app audio still uses process loopback. Push to talk is explicitly unsupported with the WASAPI option until privacy validation; normal PTT remains unchanged. WASAPI feeds the experimental GPU mixer; FFmpeg still handles downstream encoding and other paths. Both choices reset on app restart.

StudioCore includes a monotonic media clock, sample-count timestamp conversion, bounded AVC/AAC decode-time interleaving and tests. They are building blocks, not an active native streaming pipeline. Producers still need clock-drift correction, cancellation, encoder integration and physical validation.

Remaining gates: native NVENC hardware session on D3D11 resources, zero-copy composition, shared-clock live integration, native RTMP(S) with bound sockets and TLS validation, native preview/recording, multi-orientation, AMD/Intel, workload adaptation and finally removal of FFmpeg runtime dependencies. Keep each feature explicitly experimental and preserve the normal path until end-to-end parity is tested.
