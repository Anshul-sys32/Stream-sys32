# Live monitor and comments

## Desktop
- Select the gaming display in Capture → Display to capture. The primary monitor is the default when enumeration succeeds. All displays is still available. Move comment windows to a noncaptured monitor and verify the actual outgoing preview before going live; display layout and DPI changes may affect GDI capture.
- Live monitor → Show preview starts an isolated decoder on the first outgoing FLV feed (landscape preferred when both layouts exist). Preview is 480×270 maximum at two frames per second, not a separate stream or proof of platform ingest. Hide preview when not needed. The new Android hardware preview does not request this decoder; desktop preview remains independently opt-in. Older Android clients can still request the legacy JPEG preview. Preview uses CPU decoding and JPEG rendering, so it is not free. Keep preview off the captured screen to avoid recursive capture.
- Show comments opens an account menu. Each choice opens its own standard Windows window; drag it to any monitor, snap, minimize, maximize, or resize it. Open several at once. Each has its own account-specific composer. Native chat messages are plain text and in-memory only.
- YouTube requires a connected account and selected broadcast with an accessible live chat. Twitch requires reconnecting with chat:read and chat:edit. Kick requires reconnecting with chat:write; events:subscribe is requested only when official webhooks are enabled. Account tokens stay in PC memory and are not sent to Android. Chat is control-plane traffic from the PC, separate from the protected media routing; it can use the default internet route.
- YouTube polling respects the API interval; Twitch uses authenticated TLS IRC. Twitch submission is not a guaranteed delivery acknowledgement. The UI enforces a per-room two-second send interval and 200-character limit.

## Share stream link

On the Windows live dashboard, open More controls → Share stream link. Copy or open an individual viewer URL, or use Copy all links. YouTube uses the matched event's watch URL (public/unlisted only); Twitch and Kick use their authorized channel login/slug. Only destinations included in the running session are considered. Unlisted links can be shared with anyone, and current visibility/live status should be verified in the provider dashboard. Unidentified manual RTMP destinations, private/unknown YouTube events and missing channel slugs are omitted rather than guessing from ingest credentials. No stream keys, OAuth tokens or ingest URLs are copied. The feature does not modify publishing or check playback. Android controls are unchanged.

## YouTube vertical stream

Monitoring & Controls → YouTube control room → Enable vertical stream in YouTube Studio opens the appropriate Live Control Room in the system browser, with a general Studio fallback for manual streams or ambiguous selection. Choose Vertical canvas manually when available. No capture restart, API mutation, second encode or mode verification occurs. See [dual format](YOUTUBE_DUAL_FORMAT.md).

## Android
Start relay and pair with the desktop. During an Android publishing session, open Overview → Live studio → Preview and scene controls or Show comments. The preview is opt-in independently of the desktop preview. Standard Android fanout and local discard sessions tap the already-received H.264 FLV feed and use a hardware MediaCodec decoder (Android 10+, compatible device required). The first active feed is selected; other feeds remain isolated. Preview is video-only, bounded, and resynchronizes at a keyframe after overflow. No extra PC encode or decode is requested. Compatibility tunnel has no local FLV tap. Rendered FPS is local decoder output, not proof of platform ingest. Hardware, aspect ratio, latency and sustained 60fps need device validation. Break and full-screen camera commands are explicit desired states, executed by the PC; the next snapshot reflects the authoritative state. Select an account on the comments page and send using that account's desktop authorization. Leaving the page or backgrounding the activity disables phone preview/chat demand. Android does not need independent platform login. Direct PC publishing does not connect the phone controls.

SS32/LIVE/1 uses the existing paired TLS certificate fingerprint, token, private adapter, bounded JSON messages and one active control connection. Old relays do not support it. Control reconnects independently of media; it does not replay unsent chat messages. A preview failure cannot stop the streaming session. Both apps must be updated together.

## Kick incoming comments

Official webhooks are **off by default**. The direct reader is selected when webhooks are off, but must be explicitly enabled each launch under Twitch / Kick → Incoming Kick comments → Enable experimental direct chat. Only enable it with Kick's authorization: it uses an undocumented public Pusher connection, which may change or be restricted under Kick's terms. It reads the connected account's channel slug using the ordinary public lookup, or a manually configured, authorized numeric chatroom ID for that imported account. Denied or rate-limited access stops the reader; no browser impersonation, cookies, proxies, or challenge bypasses are used. Direct mode does not send OAuth credentials to the chat socket. No Cloudflare Worker is required for reading via this mode; official one-click account login is a separate concern. Chat remains in memory and is relayed to Android through the existing authenticated control channel.

### Official webhook mode (future)
Enable **Enable official webhooks** only once the Worker is configured. Reconnect the Kick account for events:subscribe, configure the reader, then explicitly subscribe. Switching modes closes the existing comment rooms; reopen them. The app never subscribes or polls the Worker while webhooks are disabled. Previously created provider-side subscriptions must be revoked separately in Kick.

Kick's official incoming-chat mechanism requires a public webhook. Sending uses its official user chat endpoint regardless of whether a receiver is deployed. The optional self-hosted Worker is in services/kick-chat-worker; no hosted service is provisioned automatically.

1. Set ALLOWED_CHANNELS in wrangler.toml to your comma-separated numeric Kick broadcaster user IDs. Use a separate worker for your own accounts only.
2. From that directory run `npx wrangler deploy` and `npx wrangler secret put CHAT_READER_TOKEN` (generate a strong random secret, minimum 32 characters).
3. Set the worker HTTPS URL + /webhook in Kick developer settings and enable webhooks.
4. On the desktop Twitch / Kick page, authorize the Kick account, select it in Imported accounts, expand Incoming Kick comments, enter the worker HTTPS origin (without /webhook) and reader token, then click Subscribe selected Kick account. If already subscribed, use the existing subscription. Reopen comments after changing reader configuration.
5. Open the desktop or Android Kick comments screen. Incoming events must be delivered to the configured worker; verify with a test chat message.

The worker validates Kick's RSA signature over the exact event ID, timestamp and raw body using the official public key endpoint; restricts broadcaster IDs; retains at most 100 messages per channel with a one-hour retention window; exposes messages only to the reader secret; and does not receive platform OAuth tokens, stream keys or preview frames. Webhook deployment, registration and live provider authorization need real-account testing. The worker is not a multi-tenant managed backend. Revoke subscriptions from Kick when no longer needed.

## Validation
Test preview enabled/disabled during streaming and Android page transitions; desktop and phone scene changes in both directions; duplicate/repeated commands; control disconnect/reconnect while publishing; both orientations; secondary monitor with mixed DPI; multiple account chat windows; rate limits, expired OAuth and canceled sends; real Kick signature verification and subscription delivery. Do not use a public broadcast for initial verification.

## Icon-first dashboard navigation

The nine large live tiles provide Capture, Bitrate, Destinations, Microphone, Break screen, Camera, Share stream link, Stream health and Ending screen. Capture opens the preview page (including comments); Destinations brings the real destination list into view. More controls opens audio levels, network telemetry, YouTube control room (when applicable), and event log. Use Back to return to the live dashboard. Existing session stop controls stay in the footer. Unavailable scene actions are visible but disabled.

The desktop workspace overview now keeps the preview visible on the main page (still opt-in) alongside the destinations and icon controls. Capture focuses the preview; Destinations focuses the destination list. Upload estimates sum configured video and audio rates per output, with 30% planning headroom, and show planned encoder groups including recording. Estimates are not actual measured network throughput or hardware utilization. The sidebar exposes live overview/logs while configuration pages are locked during capture. More controls and existing detail pages retain Back navigation.

### Active-session comment discovery (v0.4.47)
The desktop comment button resolves authorized YouTube events from current managed bindings and matching ingest streams, rather than requiring a selection in the control-room dropdown. On explicit click it attempts a bounded metadata refresh; if multiple events match, choose the correct one. Matching Twitch/Kick accounts are included. Manual RTMP keys do not authorize chat, and expired OAuth still requires reconnection. Local discard sessions deliberately have no comments. Existing Android snapshots use the same account resolver; no credentials are sent to Android.
