# GW2Citadel

Current test build: **0.2.0-preview.13**. This preview moves the WvW, events, and dailies information card beneath the map so it never covers tiles or markers. It resolves the active World Restructuring team from the account WvW assignment instead of using the legacy home world to choose a matchup. The legacy home world remains visible for community identity. It also shows WvW rank, assigned color, score, and objective ownership. Live player, commander, mentor, squad, and revealed-enemy markers remain privacy-safe: GW2Citadel mirrors only icons that Guild Wars 2 visibly renders in the calibrated map area and does not infer hidden positions from the API.

> **Map preview notice:** The native map and visible-marker features are still being actively developed and calibrated. Some squad, commander, mentor, team, or revealed-enemy icons may be missing or approximate depending on Guild Wars 2 UI scale, resolution, map mode, and whether the game itself currently displays the icon. Please report reproducible examples; do not rely on this preview as a complete tactical map.
GW2Citadel is a lightweight Windows companion overlay for Guild Wars 2. It combines combat, healing, boons, navigation, maps, guides, and account tools in a compact interface designed to stay out of the game's way.

GW2Citadel is an independent community project. It does not automate gameplay, control your character, or bypass Guild Wars 2 protections.

## Download

Download the newest version from the [GW2Citadel Releases page](https://github.com/gameforgecollective/GW2Citadel/releases/latest).

**Current version: v0.1.54.2 - Exit Crash Hotfix**

Download: `GW2Citadel-v0.1.54.2-Exit-Crash-Hotfix.zip`

### Exit-crash fixer

If Guild Wars 2 crashes while closing and `arcdps_lastcrash.log` identifies `arcdps_bridge.dll`, close the game and run:

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File .\GW2Citadel-ExitCrash-Fixer.ps1
```

The fixer verifies the patched DLL with SHA-256 and creates a timestamped backup before installation. To undo it, add `-Restore` to the command. The patch is for `arcdps_bridge` v1.0.4 and does not change the bridge protocol.

## Visible Marker Mirror preview

`v0.2.0-preview.10` is a local Windows testing build, not a final release. Its optional **VISIBLE GW2 MARKERS** control mirrors only friendly marker icons that are visibly present inside the Guild Wars 2 minimap crop. Supported types are commander tags, party/squad dots, mentor tags, and squad map markers. Preview 10 keeps capture bound to the verified Guild Wars 2 process while the user operates GW2Citadel controls; unrelated foreground applications still pause capture. It also reads the documented Mumble identity `commander` flag and shows the local player's active Commander marker without relying on screen recognition.

- The feature is off until you opt in. **Show All Commander Tags** only affects public commander tags that Guild Wars 2 visibly rendered; turning it off removes them after the two-frame confirmation window.
- The Balanced default samples the minimap at 5 FPS. Low and Smooth are optional capture-rate choices. North-up and rotating minimaps use approximate screen-to-map alignment, so icons are labeled **VISIBLE / APPROXIMATE** rather than presented as exact positions.
- Capture and marker presentation pause or clear on minimize, game exit, map change, stale frames, low confidence, or an invalid minimap crop. Private or enemy locations that are not visibly rendered cannot be produced by this feature.
- Normal operation stores no screenshot or gameplay frame. The one-frame diagnostic requires a separate confirmation, saves only the cropped minimap to the destination shown in the prompt, and never captures chat, an account name, an API key, or the rest of the screen.
- Frames, recognized positions, API keys, account information, and provider data stay on the PC. GW2Citadel does not upload marker-mirror data.

Screen capture and overlays may be affected by future ArenaNet policy or client changes. This independent preview is not endorsed by ArenaNet; stop using the feature if ArenaNet guidance disallows it.

### Typed statistics and Real Time preview

Preview 10 routes supported ArcDPS bridge and Healing Stats messages through one typed encounter model. Combat, healing, boons, NPCs, and WvW siege therefore share the same encounter clock and reset. **COLUMN DETAIL** has three persistent positions: **ESSENTIAL**, **STANDARD**, and **DETAILED**. The statistics window can be minimized, dragged, and resized. Statistics column headers use solid black lettering on a light header background for readability.

The sixth **REAL TIME** tab shows bounded local diagnostics for connection, parsing, agent, damage, healing, boon, reset, and context records. It keeps at most 500 rows and can be cleared independently with **CLEAR REAL TIME FEED**; **RESET ENCOUNTER** clears the five encounter tables without silently erasing the diagnostic history. No Nexus binary is bundled or required. Only events exposed by the installed bridge/provider can be displayed, and live in-game accuracy still requires manual testing.

### Preview updater and self-repair

The preview manifest is fixed to `https://github.com/gameforgecollective/GW2Citadel` over standard HTTPS port 443. GW2Citadel starts its updater with the WPF application, checks immediately, and anchors later check start times to an exact 20-minute cadence. A single-flight gate skips an overlapping tick, and the coordinator stops with GW2Citadel. It may download a newer ZIP into private local staging only when the version is newer and its signed-manifest SHA-256 matches. A network, signature, manifest, or hash failure leaves the current installation unchanged.

Before trusting any URL, version, or artifact hash, the updater verifies the manifest's detached ECDSA P-256/SHA-256 signature against the preview public certificate bundled with GW2Citadel and its pinned certificate hash. The private release key is not included. This authenticates manifests produced by the preview publisher; it is separate from Windows Authenticode, and the preview executable itself remains unsigned.

Installation is never hot-swapped. The Guild Wars 2 launcher, Guild Wars 2, and GW2Citadel must all be closed first. When GW2Citadel closes, a separate helper may install an already verified pending plan only after that closed-process gate passes. The plan carries a detached-signature-verified manifest snapshot; package/provider hashes, versions, component names, target scopes, and relative paths are reauthorized from that snapshot before replacement. Downgrades, injected entries, path traversal, and reparse-point/junction escapes are rejected. One outer recovery journal snapshots every application and provider target before either inner installer starts. Any package, provider, validation, or final state-write failure restores both groups and leaves the signed pending plan available for retry; only a fully successful combined transaction removes it. Cache repair changes only disposable marker-cache schema data. `Gw2-64.exe`, `.dat` files, and ArenaNet package files are read-only; only the official Guild Wars 2 launcher patches game files.

The arcDPS watcher reads deltaConnected's official `.version` and MD5 metadata but MD5 only detects change—it never authorizes installation. A downloaded DLL is not executed during verification. After a successful official DLL download and SHA-256 observation, the version, MD5, SHA-256, and status are written atomically to private updater state. Unchanged compatibility-pending metadata therefore does not redownload the DLL every 20 minutes; failed or partial observations never advance state. Identical already-verified staging is reused only after all eight staged hashes revalidate. A stageable compatibility entry must match all eight manifest-defined SHA-256 values: arcDPS, the retained bridge, healing provider, boon provider, Extras provider, Citadel client, recognition data, and marker-cache schema. This preview intentionally ships with no invented provider hashes, so new arcDPS/provider builds display **arcDPS update found - compatibility pending** until an approved eight-component entry exists.

Run a read-only bridge and configuration check with:

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File .\GW2Citadel-Self-Repair.ps1 -CheckOnly -GamePath "C:\Guild Wars 2"
```

The updater runs automatically with GW2Citadel. Run bridge repair only after all three applications above are closed. Repair preserves the known v1.0.4 shutdown-fix hash and creates timestamped bridge/configuration backups; `-Restore` restores the newest backups even when the currently installed bridge is already healthy.

To disable the marker mirror, turn **VISIBLE GW2 MARKERS** off. To remove the preview, close both applications, delete the extracted GW2Citadel preview folder, and delete `%LOCALAPPDATA%\GW2Citadel\Updater` plus `%LOCALAPPDATA%\GW2Citadel\marker-cache` if you also want staged packages, backups, and disposable caches removed. Do not delete Guild Wars 2 or ArenaNet files. Use self-repair `-Restore` first if you installed the optional bridge repair and want the previous bridge back.

## Interface

The compact combat and player table opens automatically. Use **MORE** to access:

- Combat, DPS, healing, and boons
- NPC and WvW siege statistics
- Navigation, Tyria maps, and WvW maps
- Guild Wars 2 API tools and GW2Efficiency
- Elite Insights
- Community websites, guild resources, builds, and guides
- Add-on checks, encounter resets, timers, a three-level column-detail slider, and a bounded Real Time diagnostics tab

The v0.1.54.2 hotfix adds a verified, reversible fix for the `arcdps_bridge.dll` shutdown crash. No statistics, websites, guild resources, or other tools were removed.

## Main features

- Compact movable in-game overlay
- Always-on-top and behind-game controls
- Guild Wars 2 process detection
- Mumble Link map and character-position support
- Combat, damage, DPS, healing, and boon tables
- Player, profession, NPC, pet, summon, and siege identification
- Shared encounter timer with automatic reset
- WvW and PvP support
- Tyria and WvW map tools
- Guild Wars 2 API integration
- Optional Discord webhook battle reports
- Built-in lightweight browser for community resources
- Reduced background CPU and memory activity

## Installation

1. Download the package named on the Releases page (the stable hotfix is `GW2Citadel-v0.1.54.2-Exit-Crash-Hotfix.zip`).
2. Extract the complete ZIP into a normal folder.
3. Keep all included files and folders together.
4. Run `GW2Citadel.exe`.
5. Start Guild Wars 2.

Guild Wars 2 and GW2Citadel should use the same administrator permission level when Mumble Link cannot be accessed.

## Antivirus-friendly package

The stable core package does not bundle third-party game add-on DLLs or executables. It contains no command scripts, debug symbols, logs, browser cache, or automatic binary installer. A SHA-256 manifest is included.

GW2Citadel remains an unsigned community application, so reputation-based warnings are still possible. The preview feed's detached signature does not replace Windows Authenticode. Only download it from this official repository and verify the checksum published with the release.

## Optional add-ons

Install optional providers manually from their official projects:

- [arcDPS](https://www.deltaconnected.com/arcdps/x64)
- [arcDPS Healing Stats](https://github.com/Krappa322/arcdps_healing_stats)
- [GW2 ArcDPS Boon Table](https://github.com/knoxfighter/GW2-ArcDPS-Boon-Table)
- [arcdps_bridge](https://github.com/knobin/arcdps_bridge)
- [axibridge](https://github.com/darkharasho/axibridge)
- [GW2-SCT](https://github.com/jake-greygoose/GW2-SCT)

GW2Citadel can display information supplied by compatible providers, but it cannot create data that a provider does not expose.

## Community resources

**MORE → TOOLS AND GUIDES** provides access to:

- [Guild Wars 2 Wiki](https://wiki.guildwars2.com/wiki/Main_Page)
- [GW2Efficiency](https://gw2efficiency.com/)
- [GW2Mists](https://gw2mists.com/en)
- [GuildJen Builds](https://guildjen.com/gw2-builds/)
- [Snow Crows](https://snowcrows.com/)
- [Hardstuck](https://hardstuck.gg/)
- [That Shaman World Map](https://thatshaman.com/tools/worldmap/)
- [GW2 Elite Insights Parser](https://github.com/baaron4/GW2-Elite-Insights-Parser)

These independent resources are owned by their respective creators and are not affiliated with GW2Citadel.

## Guild Wars 2 API

Public information works without a key. Private account, character, build, inventory, and equipment information requires an ArenaNet API key with the appropriate permissions. Create one through the official [Guild Wars 2 account website](https://account.arena.net/applications).

Never publish an API key or Discord webhook URL.

## Troubleshooting

### Guild Wars 2 is not detected

- Make sure Guild Wars 2 is running.
- Match the administrator permission level of both programs.
- Restart GW2Citadel after reaching character selection.

### Mumble Link is unavailable

- Enable the game's Mumble Link option.
- Match the administrator permission level of Guild Wars 2.
- Restart both applications.

### Combat tables are empty

- Confirm arcDPS is loaded.
- Confirm the required bridge or provider is installed.
- Check the provider's log for loading errors.
- Enter combat after opening GW2Citadel.

## Safety

GW2Citadel does not automate combat or movement, send gameplay input, modify Guild Wars 2, read undocumented game memory, alter network traffic, or bypass game protections.

Players remain responsible for following the [Guild Wars 2 User Agreement](https://www.guildwars2.com/en/legal/guild-wars-2-user-agreement/) and ArenaNet policies.

## Development

GW2Citadel is built for Windows using .NET 9 and WPF.

```powershell
dotnet build .\src\GW2Citadel\GW2Citadel.csproj
dotnet run --project .\src\GW2Citadel\GW2Citadel.csproj
```

Local settings are stored at `%LOCALAPPDATA%\GW2Citadel\settings.json`.

## Reporting problems

Use the repository's [Issues page](https://github.com/gameforgecollective/GW2Citadel/issues). Include the GW2Citadel version, Windows version, game mode, installed providers, reproduction steps, and a screenshot with API keys and webhook URLs hidden.

## Credits and licenses

GW2Citadel is not affiliated with or endorsed by ArenaNet or NCSOFT. Guild Wars 2 and related names and artwork belong to their respective owners. Third-party components remain subject to their original licenses; see `THIRD_PARTY_NOTICES.md`.


Credits and licenses

GW2Citadel is an independent community project and is not affiliated with or endorsed by ArenaNet or NCSOFT.

Guild Wars 2, ArenaNet, and their associated names and artwork are trademarks or registered trademarks of their respective owners.

Third-party components remain subject to their original licenses. See THIRD_PARTY_NOTICES.md for attribution and licensing details.
