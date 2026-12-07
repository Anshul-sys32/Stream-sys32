# Relay handshake and YouTube ingest (v0.4.2)

All five PC-to-phone paths use a shared adapter-bound, pinned connection helper. TLS 1.2 first, fresh TLS 1.3 attempt only on negotiation failure, session resumption disabled, actual presented certificate rechecked after authentication. Wrong pin is terminal. TCP failure is distinguished from TLS failure; no insecure fallback. Pairing and fanout surface protocol, whether a certificate matched, exception class and native error code without credentials. The specific physical-device failure is unconfirmed; these changes address potential TLS compatibility and misleading diagnostics.

Start streaming starts capture and publishing to enabled ingest destinations. Go live on YouTube is separate and only enabled during a local session; checks the selected broadcast's bound stream against session destinations and waits for provider-confirmed active ingest before transition. It never automatically makes a different broadcast live. User confirmation still required; platform auto-start behavior is controlled by YouTube. No actual external broadcast started in this development session.

Manual verification: restart phone relay, re-pair with fresh credentials, run Test connection, start local stream, monitor fanout, then choose Go live on YouTube. Physical Windows/Android cross-device TLS still needs verification.
