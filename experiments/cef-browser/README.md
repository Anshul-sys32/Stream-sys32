# SYS32 CEF browser prototype — phase 1

This experimental, separate Windows x64 application validates the sandboxed CEF off-screen rendering architecture before any integration with the stable streaming host. It does not replace Browser Source yet. The stable Playwright implementation, Native Engine, audio, camera and scene files remain unchanged.

## Build and run

The independent **Experimental CEF browser probe** GitHub Actions workflow downloads the exact CEF version from the official CEF distribution, checks its upstream checksum, builds the native client DLL using the CEF sandbox bootstrap, renders a built-in transparent fixture and validates raw BGRA pixel color and alpha. On success the workflow publishes a standalone experimental prerelease `cef-runtime-v0.2.0`, separate from the stable desktop version and automatic updates. Download `SYS32-CEF-Runtime-windows-x64.zip` from that prerelease (or the workflow artifact), verify its supplied SHA-256, extract it, and run in PowerShell 7:

    .\Run-CEFProbe.ps1

The script passes an explicit unique local workspace to the CEF process (the Windows bootstrap changes its working directory). It verifies the status and frame before reporting success, then prints a diagnostic folder and preview.bmp. A successful fixture must contain opaque red at (10,10), fully transparent pixels at (100,100), and a 320 × 180 premultiplied BGRA frame. The BMP preview is composited over neutral gray, while the raw bytes retain alpha. The Tracker probe observes paints for at least 15 seconds after load, rejects transparent/uniform frames, and reports pixel statistics, counts of blocked requests and resource/console failures, and blocked host names (never full URLs or console text). Nonblank pixels still require manual visual verification of the intended widget. The visible-content heuristic rejects the previously observed 859 visible but zero nonblack pixels. It cannot prove the overlay contains correct statistics.

For a separate, explicit provider test, use:

    .\Run-CEFProbe.ps1 -Tracker

Enter your own official Tracker.gg streaming overlay URL, not its editor URL. The test makes one navigation, respects the server response, and does not retry HTTP 401/403/429 or bypass verification. It never sends the URL to CI, logs, or the process command line. It stores the URL briefly in a unique local temp folder and removes the URL and temporary profile on normal launcher completion. The probe only supports the exact top-level streaming widget, HTTPS resources on tracker.gg and trackercdn.com (including their subdomains), the exact fonts.gstatic.com host, and data resources. These reviewed dependencies are defined in the immutable ProviderPolicy profile in provider_policy.h, separate from the renderer. Other hosts including static.cloudflareinsights.com, redirects to other top-level pages, nonstandard HTTPS ports, credential-bearing URLs, and non-GET/HEAD requests are blocked. The compile-time policy tests cover malicious suffix matches, third-party analytics, credentials, ports, navigation and blank-frame regression. Allowed and blocked host counts are printed for diagnosis. As a result a successful response may not mean the full widget is rendered. The probe does not have interactive sign-in or verification. Do not use arbitrary or untrusted sites. The resource policy is deliberately narrow and not a complete network firewall.

The prototype has no normal browser profile access, downloads, popups, media permissions, remote debugging port or disabled sandbox. It uses CEF's own Windows bootstrap and fails if sandbox info is unavailable. All BGRA frame data is copied during the paint callback. The process uses a bounded time and closes the browser before CEF shutdown on the normal path. CI uses only the local fixture, not a real account or widget URL.

## Live integration

The optional runtime is installed from desktop Browser Source settings, separately from the core installer. It supports the original standalone fixture/Tracker tests and a bounded continuous BGRA mailbox with explicit parent-process lifetime, atomic frame replacement, deduplication, a heartbeat and graceful stop. Viewport and refresh rate follow the saved scene (up to 1920x1080 area, 1–5 FPS). Each source uses a temporary isolated profile and clears it on shutdown. No persistent sign-in or shared GPU textures yet. The CI fixture also tests an 800x200 live viewport, heartbeat and stop. Automatic mode selects CEF for official Tracker widgets; other overlays keep the legacy renderer. No fallback on provider denial.

## Next gates

1. Verify the independent artifact builds, renders transparency, and closes without lingering processes.
2. Manually test the provider with its approved official overlay. A provider denial is not a reason to spoof user agents or defeat bot protection.
3. Add a versioned extension transport for bounded latest-frame BGRA, persistent isolated storage and user interaction, preserving the current browser mode as a fallback for launch failures.
4. Implement CEF accelerated paint shared-texture copy into SYS32-owned Direct3D textures, adapter selection, synchronization, alpha blending and software fallback. Verify handle lifetime and cross-adapter behavior.
5. Validate native capture, compositor, privacy slate, release packaging, unload and NVIDIA/AMD/Intel hardware before enabling in stable builds.

## References and licensing

Original SYS32 integration using the CEF public API and the upstream CEF CMake SDK: https://github.com/chromiumembedded/cef and https://cef-builds.spotifycdn.com/. OBS Browser Source (https://github.com/obsproject/obs-browser) is an architectural reference only; no OBS GPL code is incorporated. The artifact includes the CEF license; bundled Chromium and third-party notices must be retained and reviewed before stable distribution.
