# Android in-app updates

Settings → About Stream-sys32 → Check for updates → Download update → Download complete → Update & restart.

The Android app uses the public GitHub stable-release API, APK and SHA256SUMS.txt from the existing signed release pipeline. HTTPS redirects are restricted to official GitHub release hosts. Downloads are bounded, cancellable and stored under app-private files/updates. The updater verifies the expected byte size, SHA-256, application ID, version name/code and exact installed signing certificate. The OS also enforces APK signature compatibility and user consent. This is a sideloaded app flow, not a Play Store in-app update.

On first installation through Stream-sys32, Android may require Settings → Install unknown apps → Allow from this source. Return to the app and confirm Update & restart. The permission is per-app; the updater cannot grant it itself. Android's PackageInstaller session presents the system confirmation UI. A mutable, explicit PendingIntent is used for session status callbacks on API 31+. No root, silent installation or external storage access is requested.

Do not update while the phone relay is starting, running or shutting down. While an update is being prepared or an installation is pending, relay start is blocked. App-private update metadata survives process replacement. After confirmed replacement the receiver deletes the staged APK and clears its update state. It attempts to reopen the main activity, but modern Android background-activity restrictions or OEM behavior may prevent it. The completion notification opens Stream-sys32 directly; if notifications are disabled, open the app from the system installer or launcher. The relay is never restarted automatically. Existing uplink preference, manual address, publishing hosts and selected address are retained. Pairing secrets remain session-specific.

If installation is cancelled or fails, the verified APK is retained for retry or explicit Discard. An interrupted pending session can be cancelled from Check for updates. A new signing key or debug-signed install cannot upgrade to the release key; never silently uninstall to bypass the mismatch.

## Validation (not executed yet)

- Check for updates when current, offline, prerelease or with a newer valid stable version.
- Download, cancel, retry, and reject checksum mismatch, invalid APK, wrong package, wrong version and wrong signing certificate.
- On API 26, 29, 33, 35 and newer physical devices: deny/allow unknown-source permission, cancel system confirmation, install matching-signed higher version, verify settings/data and APK cleanup.
- Rotate or background during download; return during confirmation, deny notifications, verify fallback launch and pending-session cancellation.
- Attempt update while relay running or starting; attempt relay start during install. Verify active connections never get interrupted by the updater.
- Validate the next release using the original Android signing key; test two consecutive increasing signed APK versions. No fake public release solely to test.
- First updater-enabled version must be installed manually from the older browser-only release. Windows updater integration is tracked separately.
