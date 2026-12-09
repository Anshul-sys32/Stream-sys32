# Settings during streaming

Open **Monitoring & Controls → Settings** (or the Settings sidebar entry). Appearance and keyboard shortcuts reuse their normal editors. Back returns to Settings, then live studio. The setup configuration remains disabled. Stop remains available on the live footer.

Ordinary scene, microphone-toggle and emergency-stop bindings can be changed, cleared or enabled during an active session. A Windows registration is acquired before the previous one is removed; conflicts keep the existing binding. Shortcut capture suppresses studio shortcut dispatch, and held keys must be released before they trigger actions again. Changes are persisted to the existing shortcuts JSON. An unavailable action can be configured for a future session.

Push-to-talk hold key and Restore defaults remain locked while streaming: PTT input is read from the session's startup audio configuration. This avoids silently changing the displayed key while the audio engine still reads the old key. Account, capture, recording, routing, profile, extension and experimental configuration remain locked.

## Source audit

All routes converge on MainWindow.StartClick's StreamingSession construction and RegisterSessionHotkey, including direct (Default), dedicated (Interface), phone fanout (AndroidFanout) and phone compatibility tunnel (Android). The settings navigation changes only the monitor's selected content. It does not unlock Config, replace the session, change preview flags, or call capture stop/start, encoder setup, phone control cancellation or platform operations. Existing foreground app privacy behavior is unchanged: opening Settings over a selected-app capture can show the privacy slate. Do not expose sensitive desktop content when capturing an entire display.

## Required Windows/device verification (not yet executed)

Repeat for Direct Stream, Dedicated Network, Phone Relay and the compatibility tunnel, using a private/unlisted test destination:

- Start with microphone, preview and applicable scene actions enabled. Record capture identity/uptime, outgoing frame/audio counters and publisher connection status.
- Open Settings from live controls and sidebar, navigate appearance and shortcuts, use Back twice. Confirm the session, route, connection, preview preference, mic state and counters remain intact. Repeat while monitoring logs.
- Rebind and clear a supported scene, microphone-toggle and layout shortcut; confirm old keys stop triggering and new keys trigger exactly once. Test observed keyboard/mouse and registered modified keyboard combinations.
- Attempt an in-app conflict and a Windows-reserved shortcut; confirm the prior binding survives. Cancel capture; check that pressing or releasing a key in the editor does not fire a studio action.
- Enable/disable emergency stop, and test the emergency key only in a disposable session. Verify stop remains available in Settings.
- Confirm PTT hold key, Restore defaults and session configuration are locked. Theme and successful shortcut changes persist across restart.
- Stop normally while Settings is open, return to setup and verify the original editors are restored. Test loss/recovery and explicit bitrate restart to verify bindings remain registered correctly.
- On phone routes, verify phone TLS/relay connection, phone preview and uplink remain active. On dedicated network verify traffic stays on the configured adapter. No route fallback is introduced.

This is a source-level review and test plan, not evidence of a successful live broadcast or measured latency.
