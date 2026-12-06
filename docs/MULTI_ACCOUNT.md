# Multi-account streaming

A platform is a provider, not a destination identity. Each authorized channel/account is independently selectable. Use stable provider-issued account/channel IDs, account-specific credential references, optional display aliases and per-account settings. Never store keys or tokens in the project or exports.

- Multiple accounts from one provider may participate in the same session subject to eligibility, terms and applicable agreements.
- MVP: one active output per account per session, except a linked YouTube custom dual-format pair; multi-event support remains separate. Reject duplicate account identities.
- Share encoding only for identical canvas, audio mix and encoding profile. Independent publisher connections, bounded queues, health and retry state per destination; a failure must not stall other destinations.
- Allow one-click start/stop of selected accounts and independent output control. Account groups, metadata, OAuth, secure vault, platform chat and real publisher lifecycle are planned, not implemented.
- Android relay sends one compatible feed per encoder group to the phone; phone publishes separately per account. Remote fan-out optionally saves cellular upload. No protected-interface fallback.
- Six 6 Mbps outputs consume 36 Mbps video-only aggregate upload; one compatible local feed consumes 6 Mbps. Plan overhead, audio, and bandwidth headroom.
- Use only authorized accounts with live access. Never use alternate accounts to circumvent live restrictions. YouTube references: https://support.google.com/youtube/answer/2907883 and https://support.google.com/youtube/answer/2474026. Verify other providers and account-specific agreements before enabling publishing.

Current implementation: account metadata and account-to-destination validation/planning. No live authentication, credentials vault, publisher, UI or platform policy enforcement yet. See [YouTube dual format](YOUTUBE_DUAL_FORMAT.md).
