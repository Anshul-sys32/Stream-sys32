# Audio Mixer extension

Open Settings → Extensions → Installed extensions → Audio Mixer. Enable **Show in live controls** to expose the same editor in Monitoring & Controls → More controls. The mixer is not installed by default. Install it from the official SYS32-Extensions store or via Manual integration of its verified JSON package. Previously explicitly installed extension settings are retained.

Game/system and microphone each have independent -30 to +20 dB gain controls. Apply & save confirms live changes before saving; idle edits save for the next session. Reset to 0 dB also saves. The application restores saved gains at session startup; explicit mute, push-to-talk and Windows playback volume are unaffected. Live changes do not restart capture. The existing native GPU audio or FFmpeg mixer remains responsible for processing and limiting.

Settings: `%LOCALAPPDATA%/Stream-sys32/extensions/audio-mixer/settings.json`. Writes are atomic and validated. The show-in-live-controls preference saves independently of the gains. Failed live gain commands leave the stored value unchanged. If disk persistence fails after a confirmed live change, the UI reports the applied value as unsaved so it can be retried.

Uninstall extension is available on the individual Audio Mixer page while idle, with confirmation. It clears the saved gains to unity and hides the shortcut, persisting an uninstall marker so upgrades do not reinstall the extension. Basic microphone mute remains available. Reinstall restores default mixer settings. Video Enhancement also has a confirmed uninstall action on its individual page.

CI smoke coverage: isolated temp-directory persistence, validation, uninstall and reinstall. Manual Windows checks: live FFmpeg/native gain acknowledgement, apply and reset, restart/next-session restoration, independent shortcut visibility, live Back navigation, uninstall/reinstall, and no microphone unmute or streaming interruption. Physical-device verification is pending.
