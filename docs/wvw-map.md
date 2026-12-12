# World vs. World maps

GW2Citadel reads the active map from Guild Wars 2's Mumble Link. The map button cycles between **Local**, **Zone**, and **World**. Zone fits the active map, Local follows your character, and World fits the continent. Scrolling the wheel over the map returns to Local for manual zoom.

Objective locations come from ArenaNet's public WvW catalog. To see current owners without an account API key, click **Follow a WvW team**, find your matchup, and choose the team shown in your in-game WvW panel. Citadel remembers the public team ID and checks which match contains it after a reset. Hover over an objective to read its name and owner. In neutral mode, objective locations remain available and ownership is unknown.

The active map ID distinguishes the green, red and blue Seared Borderlands, even where their layouts look alike. The same lookup follows Alpine or Desert when those maps rotate in. Obsidian Sanctum is a separate zone. Its map does not inherit Eternal Battlegrounds objectives.

**Zone** loads terrain for the map Guild Wars 2 reports, including Eternal Battlegrounds, the two Alpine home maps, Red Desert Borderlands and the three Seared beta home maps. The app places objectives and your character on that terrain. When an overview is unavailable for the active map, the published sector outlines provide a fallback. **Local** follows your character. ArenaNet's terrain tiles can lag behind the in-game artwork.

Map and floor data refresh every ten minutes while the app runs. Public match ownership refreshes every 20 seconds. A change in the game's active map clears the old map's markers. Citadel uses the reported map ID to follow rotations, including a beta ending or returning.
