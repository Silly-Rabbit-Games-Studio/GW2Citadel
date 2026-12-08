# GW2Citadel

GW2Citadel is a lightweight Windows companion overlay for Guild Wars 2. It combines combat statistics, navigation, maps, guides, account tools, and privacy-conscious visible-marker support in a compact interface. It does not automate gameplay, control a character, read undocumented game memory, alter network traffic, or bypass Guild Wars 2 protections.

## GW2Citadel 0.2.9.6 for Windows

1. Download **GW2Citadel-0.2.9.6-win-x64.zip** from the [studio release page](https://github.com/Silly-Rabbit-Games-Studio/GW2Citadel/releases/tag/v0.2.9.6). Install the Microsoft .NET 9 Desktop Runtime for Windows x64 if the app requests it.
2. Extract the entire ZIP into a writable folder, close older copies of Citadel, and run `GW2Citadel.exe` from the extracted folder.
3. For combat statistics, open **MORE > COMBAT METER** and select the full message area of an English combat chat tab. The meter counts your visible strikes and self-heals independently of arcDPS. [Combat Meter setup](docs/personal-meter.md).
4. In Mist War, **Zone** fits the active map and loads its terrain beneath the objectives. Choose **Follow a WvW team** to see objective owners from a public match without an account API key. [WvW map controls](docs/wvw-map.md).
5. **MORE > APP UPDATES** shows the installed version and checks the studio's latest Windows release. Starting with 0.2.9.6, GW2Citadel checks automatically on launch and every ten minutes while open. When a newer release is ready, one click restarts the companion. Guild Wars 2 can stay open.

### How app updates work

GW2Citadel downloads the latest stable companion ZIP from this repository, checks its size and SHA-256 against GitHub's release metadata, and verifies the extracted files and version. It saves the new copy beside previous versions under your Windows account. When you approve the restart, the new copy opens and updates the **GW2Citadel** Start menu shortcut. Use that shortcut next time. An older portable EXE still starts its own version. Users on 0.2.9.5 or earlier need to download 0.2.9.6 once.

## Optional legacy combat extension and companion features

- One original x64 arcDPS extension for combat damage, boon, NPC, pet, summon, siege, context, and connection events exposed by the documented arcDPS extension callbacks.
- A bounded protocol-version-2 named-pipe link between the owned extension and companion.
- One shared encounter state and squad-combat-end reset path for owned combat, boons, NPCs, siege, and a bounded Real Time feed. The companion's Healing view has no owned live source in this preview.
- A World Restructuring-aware WvW map. The active WvW team selects the matchup; the legacy home world remains visible as community identity.
- WvW rank, assigned color, score, and objective ownership.
- An information panel below the map, keeping tiles and markers unobscured.
- Patcher 2 fail-closed compatibility decisions, transactional legacy-provider migration, rollback, update notifications, and explicit confirmation before an official arcDPS replacement.
- Updater compatibility notice now auto-hides **Compatibility Pending** after 18 seconds if no durable install/rollback result appears, reducing screen clutter while keeping alerts available in the event log and for action-required paths.

The legacy statistics tabs depend on data delivered by the compatible extension. Combat Meter operates independently.

## Set up optional extension statistics

For the legacy **ARC DAMAGE**, **BOONS**, **NPCS**, **SIEGE** and **REAL TIME** tabs, install official arcDPS following the publisher's instructions and use a version of `arcdps_gw2citadel.dll` verified for your game build. The optional add-on check helps you inspect these files. [Official arcDPS downloads](https://www.deltaconnected.com/arcdps/x64).

ArcDPS Healing Stats is a separate optional in-game display. The legacy extension does not supply healing events to the companion's **HEALING** tab. Use **Combat Meter** for your character's observed self-healing.

If a legacy layout is detected, **Simplify installation** shows the exact superseded bridge, boon-table, and Extras files it will back up and disable. It preserves `arcdps_healing_stats.dll` and `arcdps_healing_stats.ini`. The migration does not touch official `d3d11.dll`, writes a recovery journal before changes, validates the owned extension, and rolls back on failure. Close Guild Wars 2, its launcher, and GW2Citadel before migration or update installation.

## Legacy add-on patching and compatibility

Patcher 2 uses the official project over HTTPS. Before trusting an owned-file URL, hash, size, target, or build range, it verifies a detached ECDSA P-256/SHA-256 manifest signature using the bundled `trust\patcher2-signing-public.cer` and its pinned certificate hash. [Official project](https://github.com/Silly-Rabbit-Games-Studio/GW2Citadel).

This manifest signature authenticates publisher-created preview metadata; it is not Windows Authenticode. The executable and ZIP are not Authenticode-signed, so Windows or antivirus reputation warnings remain possible.

Owned updates are staged only after fixed-origin, signature, exact SHA-256, exact size, target, and compatible-GW2-build checks pass. A network, signature, manifest, hash, size, process, path, or compatibility failure leaves the current installation unchanged. No files are hot-swapped while Guild Wars 2, a relevant launcher/child process, or GW2Citadel is active.

Official arcDPS remains separate from owned assets. The updater can observe deltaConnected's official version and MD5 metadata, but MD5 detects change only and never authorizes installation. A replacement requires a complete official download, SHA-256 verification, published compatibility evidence, the closed-process gate, and the visible **Install verified arcDPS update** confirmation. A changed or replayed approval is rejected.

For an unknown Guild Wars 2 build, the optional extension can show a compatibility notice. The patcher journals a request to disable the installed `arcdps_gw2citadel.dll` after Guild Wars 2, its launcher, and GW2Citadel have closed. A later verified build can re-enable it. Combat Meter continues to use visible chat independently of that compatibility check.

The legacy patcher checks at startup and every 30 seconds while the companion is running. It skips a check if the previous one is still active. An update can be installed once compatible signed files are available and the required processes are closed. Install and migration transactions use recoverable backups and a durable journal.

## Map and visible-marker preview

The map and visible-marker features are still being developed and calibrated. Some squad, commander, mentor, team, or revealed-enemy icons may be missing or approximate depending on Guild Wars 2 UI scale, resolution, map mode, and whether the game itself renders the icon. Do not rely on this preview as a complete tactical map.

**VISIBLE GW2 MARKERS** is off until enabled. It processes only a cropped Guild Wars 2 minimap locally and mirrors supported icons already visible in that crop. It cannot reveal a private or hidden location. Balanced mode samples at 5 FPS; rotating and north-up minimaps use approximate alignment and are labeled **VISIBLE / APPROXIMATE**.

Capture and marker presentation pause or clear on minimize, game exit, map change, stale frames, low confidence, unrelated foreground applications, or an invalid minimap crop. Normal operation does not store frames. A diagnostic image requires separate confirmation, names the exact destination, and captures only one minimap crop-not chat, the account name, API keys, webhooks, or the rest of the screen. Frames, positions, account data, API data, and combat/provider data stay on the PC.

Screen capture, overlays, and add-ons may be affected by future ArenaNet policy or client changes. GW2Citadel is not endorsed by ArenaNet; stop using a preview feature if current ArenaNet guidance disallows it.

## Interface and features

The compact statistics window opens automatically. Use **MORE** for:

- The built-in damage and self-healing meter
- Optional extension statistics for combat, DPS, boons, NPCs, and WvW siege
- A shared encounter timer and reset
- A bounded Real Time diagnostics feed with independent clear control
- Essential, Standard, and Detailed column levels
- Tyria and World Restructuring-aware WvW maps
- Guild Wars 2 API/account tools and GW2Efficiency
- Elite Insights and community resources
- Add-on setup, update state, timers, and optional Discord webhook reports

Statistics windows can be minimized, dragged, and resized. The information panel remains outside the map viewport.

## Privacy and safety

API keys and Discord webhook URLs remain local. Never include them in screenshots or bug reports. The owned transport excludes ArenaNet account names, API keys, webhooks, credentials, and diagnostic secrets; character names may remain local to the current-user pipe where required for the statistics display. Diagnostics are anonymized by default.

Guild Wars 2 and GW2Citadel may need the same Windows permission level for MumbleLink and local provider communication. Avoid running either as administrator unless the installation genuinely requires it.

## Troubleshooting

### Guild Wars 2 or MumbleLink is unavailable

- Confirm Guild Wars 2 is running and its Mumble Link option is enabled.
- Match the Windows permission level of Guild Wars 2 and GW2Citadel.
- Restart GW2Citadel after reaching character selection.

### Combat Meter totals stay at zero

Keep the dedicated English combat chat tab visible, enable incoming and outgoing damage and healing messages, and focus Guild Wars 2. Start reading, then attack a target and wait up to 30 seconds. Old messages already on screen when the reader starts establish its baseline. If the chat moved, choose the area again.

### Optional extension statistics remain empty

- Confirm official arcDPS loaded.
- Confirm `arcdps_gw2citadel.dll` is installed and enabled.
- Check for **Waiting for GW2Citadel extension**, **Compatibility pending**, or **Protocol mismatch**.
- Enter combat after opening GW2Citadel.
- Do not reinstall the superseded bridge, boon-table, or Extras providers for the Patcher 2 preview.
- ArcDPS Healing Stats is optional and separate. Keeping it does not feed the companion's Healing view through `arcdps_gw2citadel.dll`.

### Read-only updater check

After extraction, the bundled updater helper can be loaded for signed update, migration, recovery, and rollback operations. Do not use the older exit-crash bridge fixer as Patcher 2 installation guidance; that workflow belongs to the legacy stable hotfix.

## Development

GW2Citadel uses .NET 9/WPF and an original C++20/MSVC x64 arcDPS extension.

To package the standalone companion on Windows, run `./scripts/Build-StudioRelease.ps1 -OutputDirectory ./artifacts/studio-release`. A stable Git tag matching the four-part version in the companion project runs the Windows tests, builds the portable ZIP and publishes it to the app's GitHub release channel. Use a new version and tag for each release.

```powershell
dotnet test .\tests\GW2Citadel.Tests\GW2Citadel.Tests.csproj -c Release
powershell -File .\scripts\Build-ArcExtension.ps1 -Configuration Release
Invoke-Pester .\tests\Packaging\*.Tests.ps1
powershell -File .\scripts\Build-Patcher2Preview.ps1 -VerifyExtracted
```

Local settings are stored under `%LOCALAPPDATA%\GW2Citadel`. Generated preview artifacts are under `artifacts\patcher2-preview` and the signed owned manifest is under `artifacts\manifests`.

## Reporting problems

Include the GW2Citadel version, Windows version, game mode, active statistics tab, installed providers, exact reproduction steps, and screenshots with API keys, webhook URLs, and private account data hidden. [Report an issue](https://github.com/Silly-Rabbit-Games-Studio/GW2Citadel/issues).

## Credits and licenses

GW2Citadel is independent and is not affiliated with or endorsed by ArenaNet or NCSOFT. Guild Wars 2 and related names and artwork belong to their respective owners. Third-party components remain subject to their original licenses; see `THIRD_PARTY_NOTICES.md`.

