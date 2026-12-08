# SYS32 Native Engine extension

Optional independently distributed Windows x64 module (ABI 1). The public Stream-sys32 repo does not contain the private engine source or binaries, credentials, or a downloader.

1. Obtain the trusted private release ZIP separately; verify the separate ZIP SHA-256 file against the downloaded package.
2. Desktop → Settings → Experimental → Native engine extension → Import and install extension. The importer checks the root-only manifest, DLL SHA-256, package limits, Windows x64 PE header and supported version. It never extracts arbitrary paths or loads the DLL during import. Manifest hashes detect corruption, not publisher identity. Native DLLs execute with the app's permissions: install only a package you trust.
3. Enable the extension for the next session; choose GPU selected-app capture and approve the target app in Display & apps. Session preflight securely loads the selected local DLL and checks its ABI and GPU availability. Opt-in resets when the app restarts.
4. Capture uses GPU WGC resize and I420 readback (1.5 bytes/pixel instead of 4). The existing foreground identity checks are retained; unapproved/stale frames use a limited-range black privacy slate. No fallback to desktop capture. FFmpeg still handles composition, audio mixing, encoding and transport. This is not a full native replacement for FFmpeg.
5. Compare CPU use, GPU use, game 1% lows and actual captured/encoded FPS to the built-in GPU path. Disable or uninstall the extension from the same page when idle.

The ZIP is validated and stored under the current user's LocalApplicationData; no elevation or PATH changes. The loaded DLL is not redistributed with the public desktop build. Physical hardware testing is necessary.
