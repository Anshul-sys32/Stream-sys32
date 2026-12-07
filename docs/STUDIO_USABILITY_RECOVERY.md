# Studio usability and PC publishing recovery

- Setup is a task flow, not a settings tree: route → inputs → destinations → scenes → review → monitor. Actual device and format choices are visible on one level. Settings retains hierarchical navigation and Back.
- New sessions start without an unconfigured sample destination. Connect channels in Settings; enable individual outputs and choose layout in the destination card. Custom RTMP and developer OAuth configuration remain available only through advanced settings.
- Teal indicates the primary action; muted text indicates guidance, amber warns about a shared route, and red marks stopping. Progress is text plus a bar; color is never the only indicator.
- Direct and dedicated PC publishers use the existing bounded keyframe recovery queue indefinitely, with capped retry delays and per-destination write/queue telemetry. Transport bytes do not prove platform ingest.
- Dedicated network resolves IPv4 through DNS servers configured on the explicitly bound adapter; automatic resolution is refreshed each retry. A public IPv4 override is optional. No default-route DNS fallback, unbound connection, or IPv6 fallback. Resolver supports ordinary UDP A/CNAME responses; DNS servers requiring TCP or encrypted DNS exclusively need a manual override.
- Official Kick login still requires a deployed secure authorization service; packaged credentials must be configured for each provider.
- Validate on Windows: run build/smoke tests, connect multiple accounts, disconnect/reconnect network for >3 minutes, confirm per-destination recovery, and capture packets on gaming adapter to verify isolation. Verify phone relay and camera/scenes remain functional. No device-level tests were run in the editing environment.
