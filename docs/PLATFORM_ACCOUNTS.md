# Twitch and Kick account imports

Open Twitch / Kick in the desktop studio. Imports use a browser authorization code flow with PKCE and state checks. Short-lived access tokens are retained in PC memory for chat and cleared on disconnect or application exit; no refresh token or developer client secret is persisted. Imported stream keys remain in memory unless explicitly saved using the existing vault.

## Twitch

Register a Public application at https://dev.twitch.tv/console/apps with the exact redirect URI `http://localhost:53681/`. Copy its Client ID into Stream-sys32 and choose Connect Twitch. Do not create or supply a client secret. The requested scopes are `channel:read:stream_key chat:read chat:edit`. The returned account is verified using Twitch's token validation endpoint before stream-key import.

## Kick

Use your own developer application from https://kick.com/settings/developer. Register `http://localhost:53682/` if the developer console permits it. Enter its client ID and client secret locally, then choose Connect Kick. The secret is cleared after the operation, never packaged or saved. Kick's documented token exchange requires a client secret, so a shared production client requires a secure backend; do not embed a production secret in a distributed desktop app. If your registration does not accept the local redirect, use manual RTMPS destination setup until a compatible authorization backend is available.

Scopes: `user:read channel:read streamkey:read chat:write (and events:subscribe only when official webhooks are enabled)`. The app imports the authenticated user's own channel, not another broadcaster's key.

## Multistream

Repeat authorization for each channel, switching browser accounts if necessary. Each imported row is disabled until reviewed and enabled. Reauthorizing the same provider/account refreshes its row. Disconnecting clears the imported in-memory key but does not revoke remote consent or delete a separately saved vault credential. Reauthorize after restarting or load a key explicitly saved in the vault. Chat requires fresh account authorization even when a saved key is used for streaming. See [Live monitor and comments](LIVE_MONITOR.md) for Kick's optional webhook receiver.

Android relay: add the exact host displayed after import to Allowed publishing hosts. Twitch's global secure ingest is preconfigured in new installations, but Kick may return a channel-specific hostname. Do not use wildcard allowlists. Stop the relay before changing the allowlist, then restart and pair again. OAuth/API traffic is control-plane traffic from the PC; media routing is unchanged.

Validate with real developer applications, private/test broadcasts where available, both direct and protected relay paths, canceled/denied consent, duplicate account import, and invalid endpoint responses. Build CI does not prove real OAuth or broadcast compatibility.

## Official release configuration

Windows builds read public GitHub Actions repository variables `TWITCH_CLIENT_ID`, `KICK_CLIENT_ID` and optional `KICK_OAUTH_BACKEND_URL`. Stable releases require both client IDs and validate the packaged resource. No shared Kick client secret is included in any client artifact.

Register `http://localhost:53681/` for Twitch and `http://localhost:53682/` for Kick. The latter is also the official broker flow's redirect: the desktop receives the authorization code and exchanges it together with its PKCE verifier at the configured HTTPS Worker. The Worker supplies its server-side secret to the fixed Kick token endpoint, and returns only the short-lived access token. It never persists tokens or returns the secret. Do not register an HTTPS callback for this implementation.

Deploy the Worker from main using the **Deploy Kick OAuth and chat worker** Actions workflow. Configure `CLOUDFLARE_API_TOKEN` and `KICK_CLIENT_SECRET` as repository secrets, and `CLOUDFLARE_ACCOUNT_ID` and `KICK_CLIENT_ID` as repository variables. After deploying, set `KICK_OAUTH_BACKEND_URL` to the HTTPS origin of that Worker (no /callback or /oauth/token suffix). Rebuild the desktop client. Apply Cloudflare rate limiting to /oauth/token before public operation. Kick's incoming chat receiver remains separately configured per the live monitor guide. Without a deployed broker origin the release supports only custom Kick developer app authorization, not official one-click Kick login.

Kick comments support experimental direct reading (explicit authorization/opt-in) or official webhooks (disabled by default). See [Live monitor](LIVE_MONITOR.md).
