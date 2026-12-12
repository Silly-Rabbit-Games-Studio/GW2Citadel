# GW2Citadel

<p align="center">
  <img src="assets/gw2citadel-logo.png" alt="GW2Citadel logo" width="320">
</p>

GW2Citadel is a lightweight Windows companion overlay for Guild Wars 2. It combines combat, healing, boons, navigation, maps, guides, and account tools in a compact interface designed to stay out of the game's way.

GW2Citadel is an independent community project. It does not automate gameplay, control your character, or bypass Guild Wars 2 protections.

## Download GW2Citadel 0.2.9.6 for Windows

**[Download GW2Citadel 0.2.9.6 for Windows x64](https://github.com/Silly-Rabbit-Games-Studio/GW2Citadel/releases/download/v0.2.9.6/GW2Citadel-0.2.9.6-win-x64.zip)** · [Release notes](https://github.com/Silly-Rabbit-Games-Studio/GW2Citadel/releases/tag/v0.2.9.6)

Existing users need this ZIP once to enable automatic companion updates. The loose executable in the repository root is an older build.

The built-in **Combat Meter** counts damage dealt and taken, critical hits, and self-healing from your visible English combat chat. It also shows observed DPS and your largest strike. Mumble Link supplies the fight timer. The meter works with arcDPS uninstalled. Automated tests cover sample combat messages. Accuracy during an actual fight still needs in-game verification. [Combat Meter setup](https://github.com/Silly-Rabbit-Games-Studio/GW2Citadel/blob/v0.2.9.6/docs/personal-meter.md).

In WvW, **Zone** fits the active map. Calibrated terrain from the Guild Wars 2 Wiki covers Seared Borderlands. GW2 Elite Insights supplies artwork for classic WvW maps and Edge of the Mists. Where available, Citadel draws ArenaNet’s sector boundaries and objectives over the terrain. Choose **Follow a WvW team** to see objective owners and the borderland’s home-team name without an account API key. Citadel checks the selected match every 20 seconds and refreshes map metadata and objective locations every ten minutes. Rotations appear once ArenaNet publishes the data. [WvW map controls](https://github.com/Silly-Rabbit-Games-Studio/GW2Citadel/blob/v0.2.9.6/docs/wvw-map.md).

### Legacy exit-crash fixer

If Guild Wars 2 crashes while closing and `arcdps_lastcrash.log` identifies `arcdps_bridge.dll`, close the game and run:

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File .\GW2Citadel-ExitCrash-Fixer.ps1
```

The fixer verifies the patched DLL with SHA-256 and creates a timestamped backup before installation. To undo it, add `-Restore` to the command. The patch is for `arcdps_bridge` v1.0.4 and does not change the bridge protocol.

## Interface

Statistics opens on the **COMBAT METER** tab. The **MORE** menu includes the following tools.

- Combat, DPS, healing, and boons
- NPC and WvW siege statistics
- Navigation, Tyria maps, and WvW maps
- Guild Wars 2 API tools and GW2Efficiency
- Elite Insights
- Community websites, guild resources, builds, and guides
- Add-on checks, encounter resets, timers, and detailed columns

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

1. Install the Microsoft .NET 9 Desktop Runtime for Windows x64. Enable Windows English text recognition to use the Combat Meter.
2. Close older copies of Citadel, extract the entire ZIP into a writable folder, and run `GW2Citadel.exe` from that folder. Check that the overlay shows **0.2.9.6**.
3. In Guild Wars 2, open a dedicated English combat chat tab and enable incoming and outgoing damage and healing. Open **MORE → COMBAT METER → Choose chat area** in Citadel, then drag around several complete message lines in the game. Confirm the selection and return to the game.
4. Strike a target or heal yourself below full health. The first recognized new hit or self-heal displays immediately. Later totals refresh every 30 seconds and when you switch back to Citadel. Lines that scroll away too quickly or are hard to read can be missed.

### Future app updates

Citadel checks the studio's latest Windows release at startup and every ten minutes while the companion is open. **MORE → APP UPDATES → Check now** runs a check immediately. Citadel downloads a newer ZIP in the background and verifies its size and SHA-256 against GitHub's release metadata.

When the update is ready, choose **Restart to update**. Guild Wars 2 can stay open. After the update, launch **GW2Citadel** from the Windows Start menu to open the updated copy. Opening an older extracted executable starts that version.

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

### The Combat Meter is empty

Choose the combat chat area, keep the game in focus, and generate a new hit or self-heal after the reader starts. The first screen of chat establishes a baseline. Use **Start reading** to resume a saved area. The [Combat Meter guide](https://github.com/Silly-Rabbit-Games-Studio/GW2Citadel/blob/v0.2.9.6/docs/personal-meter.md) explains the controls and how observed DPS is calculated.

The **ARC DAMAGE** and other optional squad views require a compatible provider. Check the provider log if those views stay empty.

## Safety

GW2Citadel does not automate combat or movement, send gameplay input, modify Guild Wars 2, read undocumented game memory, alter network traffic, or bypass game protections.

Players remain responsible for following the [Guild Wars 2 User Agreement](https://www.guildwars2.com/en/legal/guild-wars-2-user-agreement/) and ArenaNet policies.

## Development

GW2Citadel is built for Windows using .NET 9 and WPF.

```powershell
dotnet build .\src\GW2Citadel\GW2Citadel.csproj
dotnet run --project .\src\GW2Citadel\GW2Citadel.csproj
```

Source for this release is available at the [v0.2.9.6 tag](https://github.com/Silly-Rabbit-Games-Studio/GW2Citadel/tree/v0.2.9.6).

Local settings are stored at `%LOCALAPPDATA%\GW2Citadel\settings.json`.

## Reporting problems

Use the repository's [Issues page](https://github.com/Silly-Rabbit-Games-Studio/GW2Citadel/issues). Include the GW2Citadel version, Windows version, game mode, installed providers, reproduction steps, and a screenshot with API keys and webhook URLs hidden.

## Credits and licenses

GW2Citadel is not affiliated with or endorsed by ArenaNet or NCSOFT. Guild Wars 2 and related names and artwork belong to their respective owners. Third-party components remain subject to their original licenses; see `THIRD_PARTY_NOTICES.md`.


Credits and licenses

GW2Citadel is an independent community project and is not affiliated with or endorsed by ArenaNet or NCSOFT.

Guild Wars 2, ArenaNet, and their associated names and artwork are trademarks or registered trademarks of their respective owners.

Third-party components remain subject to their original licenses. See THIRD_PARTY_NOTICES.md for attribution and licensing details.
