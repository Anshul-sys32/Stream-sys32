# Windows installer

Download **Stream-sys32-Setup-x64.exe** from the official stable release. Verify its SHA-256 against SHA256SUMS.txt. This is a native x64 Windows 10/11 per-user installation; no administrator elevation, service or global PATH change is required. The installer is not Authenticode-signed yet; check the release origin and checksum before running it. Code signing needs a trusted Windows signing certificate or signing service, not the Android keystore.

## Storage layout

- %LOCALAPPDATA%\Programs\Stream-sys32\payload — application binaries, self-contained .NET runtime, native window-capture DLL, browser support driver and update manifests. Do not use this folder to store recordings or personal files.
- %LOCALAPPDATA%\Programs\Stream-sys32 — setup-owned uninstaller, separate from the replaceable payload.
- %LOCALAPPDATA%\Stream-sys32 — existing settings, shortcuts, profiles, layouts, scene assets, downloaded models, extensions, native engine packages, compatibility engines and update recovery workspace. The installer and uninstaller never delete this directory.

A Start menu shortcut is created and a desktop shortcut is optional. Installed Apps provides the uninstall entry. The installer uses a fixed writable directory so the in-app updater does not require elevation. Setup and uninstall refuse to replace files while the app or staged updater is running. A newer installed assembly cannot be downgraded by an old installer.

The self-contained Windows ZIP remains available for portable users, and has exactly the same application payload as Setup. Switching from a portable copy requires closing it before running Setup; AppData is reused, but the old portable folder is not moved or deleted. Avoid running multiple copies simultaneously.

## Dependencies

The .NET 8 Desktop Runtime is bundled with both Windows distributions. On launch from Setup, if FFmpeg is absent and the configuration uses automatic engine selection rather than a pinned custom path or native full mode, the app offers its existing checksum-verified compatibility download. This is an older pinned build and is installed only with explicit approval; current installed engines are preferred. GPU encoder probing remains in the app; there is no automatic driver installation. Native engine packages and Browser Source remain optional. Browser Source has a bundled Chromium runtime and automatic compatibility mode for supported installed default browsers; Edge is not required. No private engine package or optional extension is automatically installed.

## Updates and uninstall

Continue using Settings → About & updates → Check for updates. The existing updater verifies the release ZIP and version, backs up application-owned files, replaces the payload in place, restarts the app and attempts rollback on failure. No repeated Setup downloads are necessary. Windows Installed Apps version metadata is refreshed on successful startup. The installer and uninstaller remain outside the ZIP and survive in-app updates. The uninstall inventory is itself updater-managed, so files added by later releases can be removed even if the original Inno Setup uninstall log did not include them. Cleanup validates relative paths, skips redirected paths, and does not recursively delete unknown files. Manual repair with an equal or newer Setup is supported; outdated Setup is rejected. An old or corrupt inventory may leave residual binaries rather than guessing at ownership.

Uninstall preserves AppData, recordings outside the payload, and unrecognized files. Reinstalling restores the same preferences. To reset settings intentionally, back up AppData and remove it manually only after closing the app.

## CI and validation

The build and release workflows publish a self-contained win-x64 payload, generate a bounded updater file manifest and an uninstall inventory, create the existing update ZIP and compile the installer with Inno Setup 6. The release pipeline includes both packages, Android APK and SHA256SUMS.txt. It does not publish until Windows, Android and existing smoke tests pass.

The Windows installer smoke test runs on a disposable runner: silent install, compare every file to the update ZIP, launch a non-UI package verification command, check Installed Apps and shortcut registration, simulate an updater-owned new file, uninstall, and verify preservation of AppData and unowned files. For real-world validation, test a fresh Windows 10/11 x64 account, upgrade from a previous installer release through the in-app updater, confirm shortcut and Installed Apps version, test rollback, decline/accept FFmpeg setup, uninstall and reinstall, and verify saved models, extensions and scenes. Installer CI is not a substitute for those physical-machine tests.
