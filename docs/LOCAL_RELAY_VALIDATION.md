# Local native relay validation

This harness runs on your Windows PC in an unlocked interactive session. It uses built-in Windows UI Automation and ADB; it does not require an external AI agent or FlaUI package. It never performs pairing or manipulates account credentials.

## Preparation

1. Install matching Windows and Android v0.4.46 builds and the authorized native extension v0.2.0. Enable the full native pipeline and persistent native diagnostics in Settings → Experimental.
2. Authorize USB debugging with exactly one Android device. Launch Stream-sys32, start its relay and pair the desktop using the normal trusted UI. Confirm distinct adapters, approve a test application with non-sensitive synthetic content, select 1080p60 / 4500 kbps, and leave camera off.
3. Navigate to Go Live, enable **Phone relay stress test (no publishing)**, and verify the summary begins LOCAL STRESS TEST. Do not use a public broadcast. Keep the approved capture application running. Do not operate the studio concurrently with the harness.
4. From the repository root in PowerShell, run. After starting, manually accept the native local-test confirmation and focus the approved test application within its startup window. The harness never approves generic dialogs:

```powershell
powershell.exe -NoProfile -File .\tools\Test-LocalRelay.ps1
powershell.exe -NoProfile -File .\tools\Test-LocalRelay.ps1 -Run -Seconds 60
```

Optional `-LaunchAndroid` opens only the known app activity, not relay configuration. Optional `-ReportPath` writes the aggregate JSON to a chosen location. The default is a timestamped file under `%LOCALAPPDATA%\Stream-sys32\diagnostics`. The harness requires the exact visible stress checkbox, local-only summary and start button name; it never selects a destination or clicks normal Start streaming. It attempts Stop stress test in cleanup and does not kill processes or clear application data. If cleanup cannot confirm a stop, stop manually immediately. UI Automation access or app changes can block a test; failure to read a control is not permission to bypass the guard.

## Results

- `preflight`: no stream started; check stressReady, Android version and relayServiceListed.
- `pass`: desktop observed native readiness, first audio/video, positive timing samples and clean shutdown for the requested window, with matching phone discard counters; **not** a guarantee of decoded media quality, target FPS or performance.
- `fail`: recorded native failure or unexpected publishing event.
- `inconclusive`: missing readiness, incomplete logs, blocked UI or shutdown not confirmed. Check the app before retrying.

Reports contain fixed event identifiers, numeric diagnostics and a bounded event timeline (no raw logcat, UI dump, screenshots, pairing material or account data). Report exit code is nonzero for a non-passing requested run. The user must keep the Windows desktop unlocked; device pairing and initial settings are manual. Android ADB service presence is a preflight hint, not proof of a working relay. A protected foreground capture may need user focus after the Start action.

## Acceptance sequence

| Phase | Evidence |
|---|---|
| 60 s baseline | Desktop JSON report, Android local encoded relay end counters |
| Privacy | Alt+Tab to an unapproved window, return; confirm slate and fresh-frame resume |
| Controls | Test mute/PTT, preview, break and ending screens, manual bitrate |
| Dual-format | Two local feeds, confirm both group indices and phone receipt |
| Endurance | Repeat with `-Seconds 1800`; compare FPS, CPU, GPU, thermal and shutdown |
| Recording | Separate local recording test, inspect audio/video; not automated by this harness |

Use a manual test application with no private information. Keep raw phone event logs local until reviewed and share only redacted diagnostics. Test results should be associated with the exact installed app and extension versions. No physical test is claimed by merely committing the harness.

## Implementation status

Initial local runner; UI automation start/stop and ADB preflight still require real Windows/Android validation. This does not automate pairing, all scene controls, focus switches, audio verification or internet broadcasts.

## v0.2.0 candidate
Test baseline first, then explicit selected monitor, one native camera layer, blur and removal using the verified model, GIF and optional completion-event encoding. Test two encoder groups, unplug/reconnect camera, monitor geometry changes and device shutdown. Camera is fixed for the session; stop to disable. Record numeric diagnostic reports and phone discard counters. Model inference is CPU; composition is GPU. One selected monitor, not an all-monitor mosaic; one in-flight NVENC frame, not a pipelined live ring.

The v0.4.44 Android relay writes fixed SS32Native logcat events with local discard IDs, stop reasons (0 EOF, 1 media timeout, 2 partial EOF, 3 TLS close, 4 socket close, 5 invalid media, 6 relay stopped, 7 unknown) and frame/byte counters. The harness collects only matching numeric records after the phone's own clock marker, plus the bounded desktop event timeline. No raw logcat, paths or credentials are included. A passing relay test requires phone video/AAC/keyframe counters for every observed group; missing counters are inconclusive. Do not run parallel local sessions during this test.

## Audio recovery retest (v0.4.45)
Repeat the 1080p60 local relay baseline with the same native v0.2.0 extension. Run a 60-second test, then a 5-minute test before a longer endurance test. Inspect native.audio.recovery (gap in samples, inserted silence samples, dropped-input flag, received/submitted/pending frames), native.audio.mixer.stall (elapsed ms), native.capture.slate (group, approved flag, native return code, age ms, fresh flag, repeat flag) and phone frame counts. Short recoveries can mute briefly; repeated or prolonged gaps are failures to investigate even if the session stays alive. A discontinuity beyond 750 ms still stops the native session. No claim of GPU stall elimination or relaxed capture privacy.

## Live publishing trial (v0.4.46)
The optional v0.2.0 NVENC completion-event path may now be used with existing publishing routes. For a live trial, select one destination first, turn off Phone relay stress test, explicitly confirm the start dialog, and monitor platform ingest and native diagnostic events. Prefer an unlisted/private stream where supported. Stop manually if playback freezes, audio repeatedly recovers or ingestion fails. The local test harness deliberately remains restricted to discard-only tests. Phone raw encoding remains local-only; there is no automatic engine fallback. Do not share stream keys or pairing secrets.

## Expanded local stress mode (v0.4.62)
Optional PC-local recording, manual compatible encoder rate changes and opt-in LAN-only adaptation are available without internet publishing. Use existing capture approval, scene, audio, camera and preview controls. Tests may exercise two native encoder groups; existing hardware/group/recording constraints remain. The phone still discards all media; no stream keys or real publishing targets enter this route. For automated harness runs leave local recording off unless explicitly testing it. LAN rate advice is not WAN or ingest capacity.


## Full-pipeline local test

Go Live → Phone relay stress test → Test encoder feeds: match enabled destinations, horizontal only, vertical only, or horizontal + vertical. Explicit test formats use the main bitrate and ignore destination credentials and per-destination overrides. Match mode reuses only orientation and rate; identical groups share encoders. Select approved capture/display, game audio, microphone/PTT, camera, scenes, scene cues, installed effects and extensions, browser overlays and recording in the ordinary setup pages. The test uses the same production capture, preflight, scene compositor, audio mixer, encoder and relay queues. Existing native engine version, camera, GIF, browser, recording and encoder group limits remain; unsupported configurations are rejected rather than silently falling back.

On Android, open Monitoring → Preview and scene controls. A local-test session exposes the selected received feed, hardware H.264 preview, actual video/AAC packet rates, ending and custom-scene switches, native bitrate requests, remote test stop and opt-in audio monitoring. Switch received feed to inspect each active encoder stream (feed order is connection order, not a guaranteed orientation). Listen to received audio explicitly decodes AAC into local AudioTrack playback; use headphones to prevent feedback. Audio is muted by default, stops on page exit, disconnect or backgrounding, and is independently bounded/best effort, not frame-synchronized A/V playback. Receipt counts alone do not verify decoded quality. Remote mic controls may mute or disable PTT only; unmute/arm and hold the PTT key locally. Live mixer, enhancement, data and browser controls remain available on the desktop where supported. Native camera overlay is supported; native full-screen camera switching remains subject to the existing engine limitation.

The paired TLS discard transport never receives a real platform ingest host or stream key. No platform chat, provider control, WAN ingest or auto-publication is exercised. Explicitly enabled browser overlays/data sources may still make their own network requests. Local recording is optional, off unless selected. Normal privacy gates remain intact. No automatic microphone activation. The GPU audio logs distinguish PTT/mute state, game queue health, quiet blocks and contention. This is diagnostic coverage, not a fix to native GPU readback contention.

Regression tests cover local feed selection without platform configuration and the production group planner. Windows/Android CI and manual paired-device checks are required. Test 1080p60, PTT held/released, both audio sources, scene transitions, browser overlays, camera, enhancement, separate feeds, rate changes, headset listening, preview off/on, network disconnect/reconnect and phone stop. Compare phone receipt counters, native video/audio timing and optional recorded output. Verify no platform upload occurs.
