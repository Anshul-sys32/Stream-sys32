# Windows updater verification

## Automated smoke coverage

The StudioCore smoke suite exercises exact checksum parsing, wrong checksums, bounded ZIP extraction, required package manifest, duplicate/case-conflicting paths, traversal, symlinks and unexpected files. Tagged release packaging generates the manifest from the published Windows output and includes the existing release checksum list.

## Required Windows end-to-end checks (not yet executed)

Use two disposable extracted Windows x64 packages containing the updater and increasing versions. Do not publish a fake stable release just to test it.

| Case | Expected result |
|---|---|
| Latest version / offline / no stable release | Appropriate check status; original installation untouched |
| New stable release | Version and size displayed; download needs user action |
| Cancel, disconnect, truncated response, incorrect checksum, malformed ZIP | Retry offered; original executable and AppData intact |
| Verified download, user closes dialog | Temporary update files removed; current version remains |
| Install while idle | Separate installer waits for parent, backs up files, replaces package files, restarts in same directory |
| Streaming, encoder probe, phone pairing or OAuth operation | Update blocked |
| Unknown installation files and existing AppData | Preserved; obsolete manifest-owned binaries removed |
| Same-version, prerelease, downgrade or wrong assembly version | Not installed |
| Another app instance, locked DLL, read-only folder | Fail safely; previous app retained or restored |
| New app crashes before rendering / no startup acknowledgement | Stop failed process, restore old package files, restart old version |
| Successful startup | Delete the per-update workspace including backup and ZIP |
| Interrupted install / disk failure during rollback | Backup and flushed recovery journal retained; manual recovery may be required |
| AppData from preferences PR | Scene media, preferences, hotkeys and vault data still available after upgrade |

Verify the Windows release manifest matches the real packaged files and CI smoke/build results before merging. The SHA256SUMS file is not an independent digital signature. No auto-update is offered to old versions that only know how to open the GitHub release page.
