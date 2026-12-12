# GW2Citadel Complete Edition Design

## Goal

Create GW2Citadel Complete Edition as a reversible update that corrects combat identity labels, separates NPCs and WvW siege, identifies actors attacking the local player, displays provider-supplied NPC health, adds a low-resource top-down map for the current zone, and safely maintains supported arcDPS providers.

The patch must remain informational. It must not read undocumented game memory, inspect packets, automate input, reveal hidden actors, or estimate values that are not supplied by an approved data source.

## Scope

The patch includes:

- hostile, friendly, NPC, pet/summon, and siege classification;
- friendly party, squad, and guild names when provided by arcDPS or another supported provider;
- an `Attacking You` indicator derived from incoming damage events;
- NPC and siege health fields when arcDPS supplies health state changes;
- a current-zone top-down map driven by Mumble Link and official Guild Wars 2 map data;
- a reversible patcher with backup, checksum validation, and restore support.
- a user-approved add-on update manager for arcDPS, the bridge, healing, boons, and other explicitly supported providers.

The patch does not claim to expose another actor's selected target. It does not manufacture NPC health or coordinates.

## Complete Edition Update Manager

Complete Edition checks for supported updates automatically but never silently replaces game DLLs. It presents the detected current version, trusted available version, source project, and verification status. Installation begins only after the user presses `Install Updates` and Guild Wars 2 is closed.

Update rules:

- locate Guild Wars 2 from the running `Gw2-64.exe` process, the last validated saved path, Windows installation records, launcher shortcuts, and known default install folders;
- validate a discovered folder by its resolved path and expected Guild Wars 2 executable before using it;
- select one unambiguous valid installation automatically, prompt when multiple valid installations exist, and provide a folder picker when none is detected;
- avoid broad recursive scanning of entire drives;
- use an allowlisted HTTPS source owned by the official add-on publisher;
- never accept a download URL, release asset, or checksum from user-editable content, redirects to unapproved hosts, Discord messages, or repository issue text;
- pin each provider to an explicit source definition maintained in signed/reviewed GW2Citadel source;
- require a publisher checksum when one is available and always require a GW2Citadel release-manifest checksum for bundled compatibility patches;
- download into a staging directory and verify file type, x64 architecture where applicable, expected exports, size limits, and SHA-256 before installation;
- refuse to update while Guild Wars 2 or an affected provider is running;
- create a timestamped backup of every replaced file;
- install atomically and verify the installed hash;
- restore the complete previous provider set if any update step fails;
- retain a user-visible update history and restore action;
- allow automatic update checks to be disabled, while keeping manual `Check for Updates` available.

The updater may report an update as `Manual installation required` when a publisher does not provide a stable machine-verifiable download path. It must never weaken validation to force full automation.

## Data Sources and Trust Boundaries

### arcDPS bridge events

Use documented combat and agent information for:

- actor IDs and instance IDs;
- character or NPC names;
- professions and elite specializations;
- team relationships;
- damage direction and amount;
- master-instance ownership for pets and summons;
- max-health and health-percentage state changes when present;
- WvW siege identification from the actor name and supported agent metadata.

An incoming damaging event from actor A to the local player sets A's `Attacking You` state. This means the actor damaged the player recently; it does not mean the actor is still selecting the player.

### Mumble Link

Use Mumble Link for:

- current map ID;
- local character world position;
- local character facing direction;
- map changes.

Mumble Link supplies only the local player's reliable live position. Party or squad markers are shown only if a supported provider explicitly supplies legitimate coordinates.

### Official Guild Wars 2 API and map tiles

Use official public endpoints for continent floors, map boundaries, waypoints, vistas, points of interest, hearts, hero challenges, sectors, and other public map metadata. Active events are shown only where the official API supplies current data. Map resources are cached locally with bounded storage and expiration.

## Identity Classification

Normalize unusable names before adding or updating rows. The values `Area`, `0`, empty text, and whitespace are placeholders rather than player names.

Classification order:

1. Local player: retain the supplied character name; otherwise display `Player`.
2. Friendly player: retain the supplied character name. If unavailable, display `Ally`.
3. Hostile player: always display `Enemy`; do not reveal a name that the game/provider intentionally withholds.
4. Owned pet or summon: use its supplied name when available and classify it as `NPC Pet/Summon - <owner profession>`.
5. WvW siege: use the supplied siege name and classify it as `WvW Siege`.
6. Ordinary NPC: use the supplied NPC name; otherwise display `NPC/Creature`.

Team classification must update previously accumulated combat, healing, and boon rows when the local team becomes known after earlier agent events.

## Statistics Tables

### Combat

Columns:

- Player
- Profession
- Target
- Attacking You
- Damage
- DPS

Friendly names are preserved. Hostile players are displayed as `Enemy`. NPC and siege targets use their valid provider-supplied names.

### Healing and Boons

Healing and boon recipients use the same identity resolver as combat. This prevents contradictory labels between tabs and allows named friendly recipients to remain visible.

### NPCs and Siege

Columns:

- Name
- Target
- Type
- Maximum HP
- Current HP
- HP Lost
- HP %
- Damage Taken

Health is updated only from supported max-health and health-percentage events. If either value required for a calculation is unavailable, the affected field displays `Unknown`. Values are never inferred from damage totals because barriers, healing, invulnerability, and overkill make that inaccurate.

Siege uses the same health model but appears in its own tab. An actor classified as siege must not also appear in the ordinary NPC table.

## Attacking You State

The parser records the local player's agent and instance IDs. When a hostile or NPC source causes positive incoming damage to that agent, its `Attacking You` value becomes `Yes` and stores the latest event time. The indicator returns to `No` after five seconds without another qualifying incoming hit or when the encounter resets.

Healing, boon, state-change, activation, and zero-damage events do not set this state.

## Current Zone Map

The map is a separate `MAP` view available from the main navigation area.

Features:

- open at a compact default size of 420 by 420 pixels;
- remain movable and resizable from a 280 by 280 compact minimum to a 700 by 700 expanded maximum;
- prioritize the map surface, with controls collapsed into a narrow edge or bottom strip;
- automatically load the current map from the Mumble Link map ID;
- detect whether the current map is PvE, PvP, or WvW and display that mode clearly;
- display the exact current PvE open-world map, city, lobby, or supported instance map;
- display the current PvP lobby or arena map when official map tiles and bounds are available;
- display the current WvW borderland, Edge of the Mists map, or Eternal Battlegrounds rather than a fixed WvW overview;
- discover future PvE, PvP, WvW, city, lobby, and instance maps from live official metadata instead of relying on a fixed list of map IDs;
- render official top-down map tiles and public map metadata;
- show the local player with a facing-direction marker;
- pan, zoom, center on player, and filter marker categories;
- show official waypoints, vistas, points of interest, hearts, hero challenges, and sector labels;
- show active event markers only when provided by an official endpoint;
- show NPC or party markers only when a supported provider supplies valid coordinates;
- switch safely between PvE, PvP, and WvW maps;
- render WvW territory boundaries and objective ownership colors when official WvW data supplies them;
- render WvW camps, towers, keeps, castles, ruins, and supported siege markers with compact scalable icons;
- keep objective labels and icons legible as the window is reduced in size;
- show Tyrian game time, the current Dawn, Day, Dusk, or Night phase, cycle progress, and time remaining until the next phase in the bottom status strip;
- stop position refresh while Guild Wars 2 is closed or Mumble Link is stale.

The Tyrian clock is calculated locally from the published game cycle and does not display the computer's local time. The position overlay should update smoothly but no faster than necessary. Map metadata and tiles use local caching. Network refresh and rendering pause when the map window is hidden.

Map mode changes are driven by the live Mumble Link map ID and official map metadata. Map discovery and mode detection are capability-based, so newly released maps work without a client update when ArenaNet exposes the required map, floor, tile, and mode metadata. WvW maps are identified through official WvW content or objective associations. PvP maps use their official mode and map metadata. Other maps use their published type, bounds, continent, and floor information. Known map IDs may be cached for performance but cannot be the sole source of classification or support. WvW territory boundaries and objective ownership overlays appear only on WvW maps. PvE hearts, hero challenges, and exploration markers appear only where applicable. PvP uses only public tiles and metadata; if any map has no supported public tile set, the view shows its official map name and a clear `Map image unavailable` state instead of displaying an unrelated map.

## Components

### ActorIdentityResolver

Owns agent registration, team resolution, placeholder normalization, friendly-name preservation, hostile anonymization, pet ownership, and actor type.

### CombatStateTracker

Owns accumulated damage, healing, boons, incoming attack state, target relationships derived from combat events, encounter time, and reset behavior.

### HealthStateTracker

Owns provider-supplied maximum health and health percentage per NPC or siege agent. It produces optional maximum, current, lost, and percentage values for rows.

### SiegeClassifier

Owns the supported WvW siege-name catalog and prevents siege actors from being duplicated in the NPC collection.

### CurrentZoneMapService

Combines Mumble Link map state, coordinate conversion, official map metadata, tile caching, event refresh, and marker filtering. It exposes display-ready state without coupling network requests to the WPF window.

### Patch Installer

Closes or refuses to run while GW2Citadel is active, validates the target version, creates a timestamped backup, validates patch hashes, installs atomically, verifies the result, and supports restoration. It never downloads executable code from an editable or user-supplied URL.

### AddonUpdateManager

Checks allowlisted publisher sources, compares trusted versions, stages and validates downloads, coordinates backups and atomic installation, records results, and rolls back the complete provider transaction on failure. Provider-specific discovery is isolated behind `IAddonUpdateSource` so one provider cannot alter another provider's trust rules.

### GameInstallationLocator

Finds and validates Guild Wars 2 installations without changing them. Detection precedence is: running `Gw2-64.exe`, last validated saved path, Windows installation records, launcher shortcuts, and known default folders. One valid result is selected automatically. Multiple results require a user choice, and no result opens a folder picker with validation. The locator does not recursively search entire drives.

## Error Handling

- Invalid or incomplete agent data is ignored without crashing the event loop.
- Placeholder names are normalized through one shared resolver.
- Missing health data displays `Unknown`.
- Missing or stale Mumble Link pauses live positioning and shows a clear status.
- API and tile failures retain cached data and show a non-blocking offline status.
- Unsupported map coordinate transforms hide the player marker instead of placing it incorrectly.
- The patcher stops before changing files if GW2Citadel is running, the expected original version is absent, or any checksum fails.
- Add-on updates stop before changing files if Guild Wars 2 is running, a source redirects outside its allowlist, validation is incomplete, or the installed provider cannot be backed up.
- An invalid or ambiguous Guild Wars 2 location prevents installation until a valid folder is selected.
- A failed multi-provider update restores every provider changed by that update transaction.

## Testing

Automated tests must cover:

- `Area`, `0`, blank, and whitespace hostile names becoming `Enemy`;
- friendly names remaining unchanged;
- friendly fallback becoming `Ally` only when no name is supplied;
- hostile names being anonymized in PvP and WvW;
- party, squad, and guild recipients sharing the same identity across combat, healing, and boons;
- pets and summons resolving to their owner profession;
- ordinary NPCs and WvW siege appearing in only their correct table;
- incoming hostile damage setting `Attacking You` and timeout/reset clearing it;
- outgoing damage not setting `Attacking You`;
- maximum-health and health-percentage events producing correct maximum, current, lost, and percentage values;
- absent health data producing `Unknown`;
- map ID changes loading the correct zone;
- PvE, PvP, and WvW map IDs selecting the correct current map and mode-specific marker layers;
- unknown future PvE, PvP, WvW, city, lobby, and instance map IDs being classified and displayed from official metadata without a client update;
- an unknown future WvW map being recognized when official metadata supplies WvW objectives;
- unsupported PvP or instance map tiles producing `Map image unavailable` without substituting another map;
- coordinate conversion and player-facing marker behavior;
- compact, default, and expanded map sizes preserving readable controls and markers;
- WvW objective boundaries and ownership colors matching supplied official data;
- Tyrian time and phase transitions, including the time remaining until the next phase;
- stale Mumble Link and API failures degrading safely;
- patch install, checksum verification, backup, and restoration.
- official-source allowlisting and redirect rejection for every supported add-on;
- game-location discovery precedence, invalid-folder rejection, duplicate-result normalization, multiple-installation selection, and saved-path revalidation;
- update checks producing `Update available`, `Up to date`, `Manual installation required`, and validation-error states;
- staged DLL architecture/export/hash validation;
- install refusal while Guild Wars 2 is running;
- successful multi-provider update and complete rollback after an injected mid-transaction failure;

Final validation includes a packaged Windows build and manual in-game checks in PvE, PvP, and WvW. Provider limitations must be stated in release notes.

## Release Outcome

Publish the update as **GW2Citadel Complete Edition v0.2.0** with:

- the updated client package;
- a standalone reversible patcher;
- SHA-256 checksums;
- release notes describing supported and unavailable data;
- source-level patch details and third-party notices where required.
- an add-on update-source manifest and user-facing update/restore instructions.
