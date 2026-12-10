# Desktop settings navigation

- Profiles now contains only the existing profile/migration actions and guide. Keybindings is an independent Settings card, and developer/support links remain in About & updates.
- The sidebar Tools shortcut is removed; Capture engine and diagnostics remains under Settings → Video & audio.
- The experimental raw phone hardware encoding UI and its launch selection are removed. Older saved phone-encoder fields are ignored; normal Phone Relay, Dedicated Network and Direct Stream remain available. Legacy raw-test implementation/protocol code is retained, but is not selectable from desktop setup.
- Settings → Extensions → Installed extensions lists installed packages; Video Enhancement opens its own editor. Live sidebar Settings uses the same category ordering and extension hierarchy, with unsafe installation/configuration actions locked.
- Show in live controls is a per-extension presentation preference in the existing extension settings.json. Missing property in older preferences defaults to false. It saves immediately without applying or enabling filters, survives app updates/restarts, and determines whether More controls contains Video Enhancement. Filter application preserves this preference. Uninstall removes the shortcut; reinstall defaults to hidden if no previous valid package exists.
- The separate Settings button inside live controls is removed; the sidebar Settings remains available. Back follows Extensions → Installed extensions → Video Enhancement in reverse; when opened from More controls, Back returns to More controls. Unsupported live engines still expose the optional shortcut if requested, but filter changes remain disabled with an explanation.

## Regression checks (not yet run)
1. Upgrade an installation with old preferences and an installed Video Enhancement package. Confirm existing filter values, enable state, and profile settings survive; new shortcut starts hidden. Enable/disable the shortcut while idle and live, restart, and verify the persisted value. Applying filters must not reset it.
2. Check installed-list empty, valid, and damaged package states; import, uninstall, and reimport. Live installation/uninstallation stays locked.
3. Navigate settings and Back in idle and active stream; enter the extension from both Settings and More controls; switch to monitor/logs/sidebar and revisit. Ensure the shared editor is restored and previous numeric tab navigation is unchanged.
4. Confirm keybindings remain editable according to existing live safety rules, About still contains links/update action, and no Settings tile appears inside live controls.
5. Confirm phone raw hardware encoding cannot be selected by a stale preference. Exercise normal Direct Stream, Phone Relay, Dedicated Network and encoded relay stress test. Verify no capture/publisher reconnect due to navigation or shortcut visibility changes.
