# Studio UX and OBS migration

Goal: OBS familiarity, advanced features on demand, competitive network isolation by default. Meld is a functional reference, not a UI to copy. Official references: https://meldstudio.co/docs/sessions/ and https://meldstudio.co/docs/outputs/stream-settings/.

## Workspace
- Quick Stream: choose game/window, microphone, destinations, network and quality preset; one Go Live action after preflight.
- Studio: one consistent workspace with scenes, sources, preview, mixer and controls; dockable/resizable panels, familiar labels and shortcuts.
- Advanced: disclose per-output canvases, encoder graph, audio matrix, custom filters and network controls only when requested. Same persisted project across modes; no duplicate setup.
- Settings: category list -> detail with back navigation, searchable settings, useful defaults; hide advanced settings, not essential errors.
- Android: compact dashboard, stream status, start/stop, mute, scenes, chat and network/thermal health; no full scene editor required for relay MVP.

## Switching without risk
- OBS companion mode first: ingest OBS output locally, fan out or send to Android; do not require users to abandon their existing OBS scenes.
- Read-only OBS scene collection import later; map supported source types and transforms, preserve shared source identity, report unsupported plugins/filters and missing assets before applying. Never modify original OBS files or silently import stream secrets.
- Import/export versioned profiles; secrets excluded. Offer rollback and preview before applying changes.
- Never present sample telemetry as live data. Show clear recovery steps for network/encoder failures.

## Feature order
P0: reusable sources, scene/layer model, shared compatible output planning, native controls, audio meter/mute, direct and relay publishing, no silent protected-network fallback.
P1: multi-canvas, audio buses, OBS migration, recording/replay, encoder view, multi-chat, hotkeys.
P2: GPU filters and transitions, optional remote controls/virtual camera. Defer AI effects and complex plugin marketplace.

## Acceptance
A first-time user can go from opening the application to a validated stream without visiting advanced settings. An OBS user can retain their existing setup through companion mode. Switching workspace level does not change scene or network settings. A disconnected stream network must not route via Ethernet unless explicitly authorized. UI rendering/preview can be throttled independently of the stream. Distinct layouts/encoding settings may require separate encoders; never claim encode-once for incompatible outputs.

## Implemented quick-stream redesign

The Connection shortcut opens Phone relay, Dedicated network and Direct stream cards. Compatibility is a nested phone option rather than a fourth route. The selected route is shown in the session footer; adapter controls, manual credentials and per-output remote IP appear only where applicable. Capture quality, FFmpeg path, credential vault, camera setup, OBS studio and event log are progressively disclosed. Android presents a relay dashboard with QR-first pairing and contextual start/stop. Profiles exposes reviewed OBS and experimental Meld migration; only supported settings are applied. Native scene portability remains separate from using the original external encoder. Hardware UI review is still required.

## Desktop workspace

See [Windows Studio navigation](HIERARCHICAL_WORKFLOW.md) for the current toolbar, menus, source inspector and live controls. The side panels start at 270 and 300 DIPs. Studio saves their widths, right panel visibility and guide preferences separately from credentials and scene data.

The idle canvas edits structure. Program preview displays actual outgoing frames during a session. The optional Audio Mixer exposes gain and mute controls when installed. The right panel can display authorized YouTube and Kick messages grouped by room. Independent comment windows handle sending. Local stress tests leave platform chat disconnected.

Measured native FPS, skipped frames and GPU status depend on the active capture pipeline. The bitrate and upload estimates describe configured output. Confirm actual playback at the destination.
