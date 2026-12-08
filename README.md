# GW2Citadel
GW2Citadel is a lightweight Windows companion overlay for Guild Wars 2. It combines combat, healing, boons, navigation, maps, guides, and account tools in a compact interface designed to stay out of the game's way.

GW2Citadel is an independent community project. It does not automate gameplay, control your character, or bypass Guild Wars 2 protections.

## Download GW2Citadel 0.2.9.5 for Windows

**[Download the Windows x64 ZIP](https://github.com/Silly-Rabbit-Games-Studio/GW2Citadel/raw/19b39b8a0dd9753358d74a490e038ded1f1c973e/downloads/GW2Citadel-0.2.9.5-personal-meter-win-x64.zip)** · [Prerelease notes](https://github.com/Silly-Rabbit-Games-Studio/GW2Citadel/releases/tag/v0.2.9.5) · [Personal meter setup](https://github.com/Silly-Rabbit-Games-Studio/GW2Citadel/blob/v0.2.9.5/docs/personal-meter.md)

Use this versioned ZIP to install the prerelease. The loose executable in the repository root belongs to an older build.

The built-in **Personal Combat Meter** reads damage dealt, damage taken, critical hits and self-healing from your visible English combat chat. It displays observed DPS and the largest strike. Totals refresh every 30 seconds, and Mumble Link supplies the fight timer. Personal works with arcDPS uninstalled.

Map tiles can refresh after ten minutes even when you stand still. WvW map changes depend on ArenaNet publishing the updated data.

**ZIP SHA-256** `61e88285b53261f988753d08ace49bd2b44c1d8004791c1f3db34594e8e9daab`

### Legacy exit-crash fixer

If Guild Wars 2 crashes while closing and `arcdps_lastcrash.log` identifies `arcdps_bridge.dll`, close the game and run:

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File .\GW2Citadel-ExitCrash-Fixer.ps1
```

The fixer verifies the patched DLL with SHA-256 and creates a timestamped backup before installation. To undo it, add `-Restore` to the command. The patch is for `arcdps_bridge` v1.0.4 and does not change the bridge protocol.

## Interface

Statistics opens on the **Personal** tab. The **MORE** menu includes the following tools.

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

1. Install the Microsoft .NET 9 Desktop Runtime for Windows x64. English text recognition must be available in Windows for the chat reader.
2. Close older copies of Citadel. Extract the whole Windows ZIP into a fresh folder and run `GW2Citadel.exe` from that folder. The overlay should show **0.2.9.5**.
3. In Guild Wars 2, open an English combat chat tab and enable incoming and outgoing damage and healing. In Citadel, select **MORE → PERSONAL COMBAT METER → Choose chat area**, then mark the message area and return to the game.
4. To check the meter, land a few strikes or heal yourself below full health. Compare the new chat lines with the totals after the next 30-second refresh. Fast scrolling and unclear text can cause missed hits.

Install this prerelease from the ZIP. Automatic patch delivery requires a signed update manifest from the studio.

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

### The personal meter is empty

Choose the combat chat area, keep the game in focus, and generate a new hit or self-heal after the reader starts. The first screen of chat establishes a baseline. Use **Start reading** to resume a saved area. The [personal meter guide](https://github.com/Silly-Rabbit-Games-Studio/GW2Citadel/blob/v0.2.9.5/docs/personal-meter.md) explains the controls and how observed DPS is calculated.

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

Source for this preview is available at the [v0.2.9.5 tag](https://github.com/Silly-Rabbit-Games-Studio/GW2Citadel/tree/v0.2.9.5).

Local settings are stored at `%LOCALAPPDATA%\GW2Citadel\settings.json`.

## Reporting problems

Use the repository's [Issues page](https://github.com/Silly-Rabbit-Games-Studio/GW2Citadel/issues). Include the GW2Citadel version, Windows version, game mode, installed providers, reproduction steps, and a screenshot with API keys and webhook URLs hidden.

## Credits and licenses

GW2Citadel is not affiliated with or endorsed by ArenaNet or NCSOFT. Guild Wars 2 and related names and artwork belong to their respective owners. Third-party components remain subject to their original licenses; see `THIRD_PARTY_NOTICES.md`.


Credits and licenses

GW2Citadel is an independent community project and is not affiliated with or endorsed by ArenaNet or NCSOFT.

Guild Wars 2, ArenaNet, and their associated names and artwork are trademarks or registered trademarks of their respective owners.

Third-party components remain subject to their original licenses. See THIRD_PARTY_NOTICES.md for attribution and licensing details.
