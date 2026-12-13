# Valorant Tracker extension

Install the official data-only package from Settings → Extensions → Extension store. While the repository is private, download its JSON using your GitHub login, then use Manual integration. The app verifies the package SHA-256. Then open Installed extensions → Valorant Tracker. Show in live controls adds a shortcut in More controls. Preferences and manual stats persist under %LOCALAPPDATA%/Stream-sys32/extensions/valorant-tracker/settings.json. Uninstall clears tracker settings, not scene definitions.

## Scenes

In the scene editor, choose Add Valorant stats. Edit the prefilled text, font, position and size; repeat on each orientation as needed. Or insert individual placeholders in any text layer. Bind a dynamic image to valorant.rank_icon and map local rank images by ID (iron_1 through immortal_3, radiant, unranked; e.g. diamond_2). Images are user-supplied; the extension does not download arbitrary URLs. Native v0.1.4+ is required for live scene updates. FFmpeg does not update these bindings live.

## Official Tracker.gg widgets (v0.4.76+)

Install or upgrade the separately versioned [Valorant Tracker 1.1.0 package](https://github.com/Anshul-sys32/SYS32-Extensions/blob/main/packages/valorant-tracker-1.1.0.json) through Manual integration. The package supplies the provider links and viewport defaults, and is checksum-pinned by the host. Existing 1.0.0 installs retain stats, provider and shortcut preferences; import 1.1.0 to enable widget setup. Previously saved browser scenes remain unchanged. Legacy 1.0.0 packages remain accepted for manual stats; importing one does not downgrade an installed 1.1.0.

Use Search players on Tracker.gg or Create official overlay from the installed tracker settings. These open the normal default browser; no embedded login, credential access, DOM extraction or undocumented API requests. Only use the stats of a consenting player. Tracker's official stream overlay editor (https://tracker.gg/overlays) lets the user choose available widgets and copy the generated browser-source URL. Install Browser Source, open a custom scene and choose Add Tracker.gg overlay, paste the URL, choose viewport and refresh rate (default 1 FPS), and explicitly preview before streaming. Widget contents and refresh timing are controlled by Tracker. Availability of rank icon, RR and match-result options depends on the widget; they are not guaranteed individually or exported into native scene bindings. The existing manual/provider bindings remain available. Do not share tokenized overlay URLs. The dedicated URL check accepts Tracker overlay hosts and widget paths; if a valid official widget uses another URL form, use the generic trusted Browser Source only after checking the URL. No bypass of access restrictions or automated collection. Reference: https://trackernetwork.freshdesk.com/support/solutions/articles/19000152565-developer-apis-faqs .

## Data sources

Manual mode: enter your rank, RR (optional), wins, losses, latest completed-match K/D/A. Apply & save or increment a win/loss. Values persist and update active declared scene keys without restarting the capture. Win rate and K/D are calculated from entered values; no inferred MMR or RR. Wins/losses are user-maintained counters, not automatically reset at stream start.

Automatic provider mode: choose a local JSON file exported by a Riot-approved, opted-in statistics provider. The file is polled once per second during compatible native sessions with tracker bindings. The external producer must update the snapshot after completed matches (atomic replace recommended). The extension itself does not fetch Riot data or authenticate a Riot account. No production API credentials are bundled; no private client endpoints, memory inspection, opponent scouting or real-time match advantage. Riot policy: https://developer.riotgames.com/docs/valorant . Obtain approved production access and Riot Sign On before implementing direct account synchronization. Only broadcast your own opted-in data.

Example provider snapshot (illustrative, not real stats):
```json
{"schema":1,"values":{"valorant.rank":"Diamond 3","valorant.rank_icon":"diamond_3","valorant.rr":"64","valorant.wins":"3","valorant.losses":"1","valorant.winrate":"75.0%","valorant.kills":"21","valorant.deaths":"13","valorant.assists":"6","valorant.kd":"1.62","valorant.kda":"21/13/6"}}
```

All values must be strings. Provider supplies the full snapshot, including derived values if desired. Only listed tracker keys used by visible layers are accepted; missing values display as an em dash unless an independent external source provides them. Invalid files retain the last valid snapshot. Manual scene overrides have highest priority, tracker data is second, and general external JSON is third. Select provider or manual mode while idle; provider polling stops with the session. No network calls in this extension.

## Validation

Smoke coverage: rank identifier changes, win rate, K/D/A, invalid manual values, source isolation and manual override precedence. Windows live native testing, approved provider integration and rank image rendering still need validation. Not affiliated with Riot Games.
