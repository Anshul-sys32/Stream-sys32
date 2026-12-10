# Valorant Tracker extension

Install the official data-only package from Settings → Extensions → Extension store. While the repository is private, download its JSON using your GitHub login, then use Manual integration. The app verifies the package SHA-256. Then open Installed extensions → Valorant Tracker. Show in live controls adds a shortcut in More controls. Preferences and manual stats persist under %LOCALAPPDATA%/Stream-sys32/extensions/valorant-tracker/settings.json. Uninstall clears tracker settings, not scene definitions.

## Scenes

In the scene editor, choose Add Valorant stats. Edit the prefilled text, font, position and size; repeat on each orientation as needed. Or insert individual placeholders in any text layer. Bind a dynamic image to valorant.rank_icon and map local rank images by ID (iron_1 through immortal_3, radiant, unranked; e.g. diamond_2). Images are user-supplied; the extension does not download arbitrary URLs. Native v0.1.4+ is required for live scene updates. FFmpeg does not update these bindings live.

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
