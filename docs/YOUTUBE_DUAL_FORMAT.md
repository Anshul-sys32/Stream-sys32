# YouTube dual format

Reference: [YouTube live streaming help](https://support.google.com/youtube/answer/2474026).

## Open Vertical Canvas during a session

1. Start the intended horizontal stream from Stream-sys32.
2. Open **Monitoring & Controls → YouTube control room**. Select the relevant broadcast if multiple events are available.
3. Click **Enable vertical stream in YouTube Studio**. The default browser opens the selected managed event's Live Control Room (or the general Live Control Room when there is no unambiguous broadcast ID). Sign in to the correct YouTube channel if necessary.
4. In Studio, locate the vertical preview and its mode selector. Select **Vertical canvas** when offered, and configure the layout. Verify both previews and actual broadcast status in Studio. Availability depends on YouTube's account and event capabilities; enable dual format before publishing if required. Studio supports editing an existing vertical canvas during a live stream.
5. Return to Stream-sys32. The shortcut never stops or restarts capture, changes bitrate, changes the broadcast, starts another encoder or sends credentials. It works with any streaming route, including manual RTMP destinations.

The button opens a web page, not a toggle. The public API does not expose Canvas mode or verify its state. The app does not automate Studio, inspect browser sessions, store browser cookies or claim vertical streaming is enabled. The event-specific link is a convenience; if YouTube changes its URL or shows a different channel, use Studio's Manage tab to locate the intended event.

## Format and bandwidth

- Horizontal only: one 16:9 feed; turn off vertical in Studio if desired.
- Vertical only: one 9:16 feed.
- Vertical canvas (automatic dual): one horizontal encoder feed; YouTube creates the portrait layout without a second local encode or upload.
- Encoder (custom dual): two distinct RTMP(S) keys for the same Studio event, each with the correct orientation. Configure these manually in Studio and custom destinations before starting; the app does not automatically create linked dual events or dynamically start a second encoder mid-session.

Official linked dual format shares a chat and watch URL. Discovery and viewer counts are provider-dependent. Separate managed horizontal and vertical broadcasts are not equivalent to a single linked event.

Stream-sys32 uses one configured bitrate per feed; the phone relay sends one local feed per active orientation and remuxes to destinations without transcoding. Custom dual adds another encode and publishing connection. For example, at 6,000 kbps video and 160 kbps audio per feed, Canvas requires 6.16 Mbps payload; custom dual requires 12.32 Mbps. Allow additional headroom. See [streaming guide](STREAMING_GUIDE.md).

The Studio shortcut and URL validation are implemented; actual browser login, provider availability and physical streaming behavior need user testing.
