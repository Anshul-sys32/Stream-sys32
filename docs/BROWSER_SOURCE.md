# Browser Source — CEF only

From desktop v0.4.90, CEF is the only browser-source renderer. The existing optional Chromium Embedded Framework SDK is kept in AppData, independently of the desktop installer. No Playwright, separate Chromium headless shell, default-browser detection, Edge, Brave or WebView2 runtime is needed to render sources. The browser source extension JSON and saved scenes remain compatible. Browser sources are visual-only; browser audio and interactive login are not supported.

## Setup and policies

Install Browser Source, then open Settings → Extensions → Installed extensions → Browser Source. Reuse / update saved CEF applies the current small client DLL to a verified saved SDK offline. A first installation downloads the pinned SDK once. The desktop package contains only the renderer client and checksums. The existing updater and installer ownership manifests remove obsolete legacy browser files while preserving user data and CEF.

- **Compatibility** (default, including migrated old browser preferences): allows ordinary GET/HEAD and standard web fetch methods for trusted HTTPS dependencies, including third-party services. Explicit localhost/127.0.0.1/IPv6 loopback HTTP or HTTPS overlays are limited to their own local origin for local requests. Remote URLs cannot directly target literal local addresses or other IP-literal hosts, local DNS suffixes, file URLs or credential-bearing URLs. Top-level navigation stays on the configured origin; Tracker widget navigation remains pinned to the supplied URL. CEF retains normal TLS, CORS, mixed-content and local-network checks. This is not a comprehensive network firewall; use only trusted URLs.
- **Restricted**: Tracker uses its reviewed provider allowlist and scoped methods; other sources are same-origin and GET/HEAD only. Both policies deny popups, downloads, media permissions and permission prompts. No provider-denial bypass or automatic engine switching.

The selected policy applies to the next preview or stream. Existing saved browser URLs are not rewritten. Previously accepted public literal-IP URLs require a trusted DNS hostname. The 1–5 FPS, 1920x1080 area and four-source limits remain unchanged.

## Storage and testing

Dedicated disk-backed CEF profiles live under %LOCALAPPDATA%/Stream-sys32/extensions/browser-source/cef-profiles. Each source URL, viewport, FPS and policy has an independent hashed profile key; preview and live rendering use the same key. No personal browser profile is imported. Concurrent access to the same profile is blocked. The HTTP disk cache is requested at 64 MiB per profile; site storage is separate. Clear overlay browser storage (idle only) removes saved CEF cookies, website storage and cache, not scenes or the SDK. Reload all browser sources restarts active renderers without restarting the stream.

The scene editor's Preview browser button and live stream share the same CEF client and readiness logic. The current desktop cef-client/Run-CEFProbe.ps1 uses the installed client DLL, verifies its hash, accepts -Tracker or -Overlay, -Mode Compatibility/Restricted, -Width, -Height and -Fps, and can use -FreshProfile to compare isolated storage. It requires PowerShell 7.4+. The normal desktop does not require PowerShell. For identical Tracker settings, e.g. run -Tracker -Width 800 -Height 200 -Fps 1. Preview output can contain private widget data; do not share it publicly.

Tracker loading-text suppression is a heuristic, not proof that the actual statistics are correct. Generic sources may intentionally render transparent or canvas-only frames. Verify actual widget content in the editor/phone preview. Failed providers are transparent and can be reloaded explicitly.

CI verifies native BGRA color/alpha, live delivery and shutdown, a localhost POST compatibility fixture and localStorage across restarts, offline migration using the actual previous SDK, and installer removal of obsolete browser files with AppData preservation. CPU BGRA transport remains in use; GPU shared-texture rendering is future work.

## SDK distribution repair

The permanent optional dependency release is now cef-sdk-158.0.6-windows-x64. The SDK ZIP contains no renderer DLL. Every SDK file must match the manifest shipped with the desktop client. CI builds against the pinned upstream archive and passes tested client and SDK artifacts directly to packaging; old experimental releases are no longer build inputs. A new SDK release is created only if missing, otherwise the SDK manifest must match. Existing v0.2.x/v0.3.0 caches retain offline migration support. Do not delete the permanent SDK release during release cleanup.

## v0.4.91: provider cooldown

Compatibility remains default; existing disk-backed profiles and SDK are reused. First-party HTTP 429 responses (including Tracker API subresources) are handled by the shared CEF client. Retry-After seconds or HTTP-date is converted to an absolute UTC deadline; missing/invalid headers use a conservative five-minute fallback. The longest observed deadline is persisted outside browser storage in cef-cooldowns. Tracker subdomains share one deadline across modes, URLs, profiles, preview, live stream and standalone tests. Other providers are scoped to their configured host (port for loopback). Unrelated third-party rate limits remain diagnostic. Affected overlays become transparent; no automatic retries, bypass, or new CEF initialization during the cooldown. Reload explicitly after expiration. Clearing browser storage does not clear cooldowns. CI exercises a non-Tracker animated web overlay and a real localhost subresource 429, including restart and mode/profile changes without further requests.
