# SYS32 CEF renderer

This original CEF public API integration uses the pinned sandboxed CEF SDK and the same native client DLL for editor previews, live overlays and standalone diagnostics. OBS Browser Source is an architectural reference for ordinary web request handling and disk-backed storage, not a source of copied implementation code.

See docs/BROWSER_SOURCE.md for setup, compatibility policies, storage and controls. Use the current desktop cef-client/Run-CEFProbe.ps1 after installing or reusing the optional SDK. No new full SDK download is needed for a client-only update. Tests use a local transparent fixture and a localhost web server, never provider credentials or a private widget URL. A successful frame is not proof of correct provider statistics.
