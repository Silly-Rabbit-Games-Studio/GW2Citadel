# World vs. World maps

GW2Citadel reads the active map from Guild Wars 2's Mumble Link. The map button cycles between **Local**, **Zone**, and **World**. Zone fits the active map, Local follows your character, and World fits the continent. Scrolling the wheel over the map returns to Local for manual zoom.

Objective locations come from ArenaNet's public WvW catalog. To see current owners without an account API key, click **Follow a WvW team**, find your matchup, and choose the team shown in your in-game WvW panel. Citadel remembers the public team ID and checks which match contains it after a reset. Hover over an objective to read its name and owner. In neutral mode, objective locations remain available and ownership is unknown.

The active map ID distinguishes the green, red and blue Seared Borderlands, even where their layouts look alike. The same lookup follows Alpine or Desert when those maps rotate in. Obsidian Sanctum is a separate zone. Its map does not inherit Eternal Battlegrounds objectives.

Map and floor data refresh while the app runs. **Zone** uses the active map's published sector layout when available, so older terrain art cannot obscure a new rotation. **Local** displays the terrain tiles ArenaNet serves, which can lag behind the in-game artwork. When those tiles are missing, Citadel can draw published sector outlines. A missing terrain or objective status means ArenaNet has not supplied the corresponding data or the service is unreachable.
