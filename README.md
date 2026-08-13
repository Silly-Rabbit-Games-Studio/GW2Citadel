# GW2Citadel

GW2Citadel is a lightweight Windows companion overlay for Guild Wars 2. It combines combat statistics, navigation, maps, guides, account tools, and privacy-conscious visible-marker support in a compact interface. It does not automate gameplay, control a character, read undocumented game memory, alter network traffic, or bypass Guild Wars 2 protections.

Official project: [gameforgecollective/GW2Citadel](https://github.com/gameforgecollective/GW2Citadel)

## Current preview

**0.2.5.1** is an active-development Windows preview, not a final release. Its owned combat-data path requires exactly:

1. **Official arcDPS** - `d3d11.dll`, obtained separately from deltaConnected.
2. **GW2Citadel Extension** - `arcdps_gw2citadel.dll`, original GW2Citadel code included in the preview ZIP.

The ZIP does not contain official arcDPS or borrowed bridge, healing, boon-table, or Extras binaries. Specifically, it excludes `d3d11.dll`, `arcdps_bridge.dll`, `arcdps_healing_stats.dll`, `d3d9_arcdps_table.dll`, and `arcdps_unofficial_extras.dll`.

ArcDPS Healing Stats remains an optional, separately installed legacy provider. The migration preserves its DLL and configuration. It is not a required provider, is not bundled or managed by GW2Citadel, and is not a live healing source for the companion's owned extension path.

The local Task 9 artifact is intentionally not published. Its signed compatibility manifest is an unpublished, synthetic fixture, and live Guild Wars 2 release gates remain incomplete. See `docs/testing/patcher2-owned-extension-checklist.md` before sharing or testing it. Do not describe it as a final release.

## What Preview 13 includes

- One original x64 arcDPS extension for combat damage, boon, NPC, pet, summon, siege, context, and connection events exposed by the documented arcDPS extension callbacks.
- A bounded protocol-version-2 named-pipe link between the owned extension and companion.
- One shared encounter state and squad-combat-end reset path for owned combat, boons, NPCs, siege, and a bounded Real Time feed. The companion's Healing view has no owned live source in this preview.
- A World Restructuring-aware WvW map. The active WvW team selects the matchup; the legacy home world remains visible as community identity.
- WvW rank, assigned color, score, and objective ownership.
- An information panel below the map, keeping tiles and markers unobscured.
- Patcher 2 fail-closed compatibility decisions, transactional legacy-provider migration, rollback, update notifications, and explicit confirmation before an official arcDPS replacement.
- Updater compatibility notice now auto-hides **Compatibility Pending** after 18 seconds if no durable install/rollback result appears, reducing screen clutter while keeping alerts available in the event log and for action-required paths.

Only data delivered through the installed providers can appear in combat views. Live accuracy still requires in-game validation.

## Install the testing preview

1. Download the Patcher 2 preview ZIP only from the official repository when a disclosed preview asset is available.
2. Verify its published SHA-256 against the release entry.
3. Extract the complete ZIP into a normal writable folder; do not run it from inside the ZIP.
4. Obtain official arcDPS from [deltaConnected](https://www.deltaconnected.com/arcdps/x64) and install `d3d11.dll` according to its official instructions. It is not a GW2Citadel asset.
5. Place the included `arcdps_gw2citadel.dll` in the Guild Wars 2 add-on location selected by GW2Citadel's setup flow.
6. Optionally retain a separately installed ArcDPS Healing Stats provider for its own legacy/in-game healing display; the preview does not package or manage it.
7. Keep all companion files, the `trust` folder, and documentation together, then run `GW2Citadel.exe`.

If a legacy layout is detected, **Simplify installation** shows the exact superseded bridge, boon-table, and Extras files it will back up and disable. It preserves `arcdps_healing_stats.dll` and `arcdps_healing_stats.ini`. The migration does not touch official `d3d11.dll`, writes a recovery journal before changes, validates the owned extension, and rolls back on failure. Close Guild Wars 2, its launcher, and GW2Citadel before migration or update installation.

## Signed updates and compatibility

Patcher 2 uses `https://github.com/gameforgecollective/GW2Citadel` over standard HTTPS port 443. Before trusting an owned-file URL, hash, size, target, or build range, it verifies a detached ECDSA P-256/SHA-256 manifest signature using the bundled `trust\patcher2-signing-public.cer` and its pinned certificate hash. The private signing key is not included.

This manifest signature authenticates publisher-created preview metadata; it is not Windows Authenticode. The executable and ZIP are not Authenticode-signed, so Windows or antivirus reputation warnings remain possible.

Owned updates are staged only after fixed-origin, signature, exact SHA-256, exact size, target, and compatible-GW2-build checks pass. A network, signature, manifest, hash, size, process, path, or compatibility failure leaves the current installation unchanged. No files are hot-swapped while Guild Wars 2, a relevant launcher/child process, or GW2Citadel is active.

Official arcDPS remains separate from owned assets. The updater can observe deltaConnected's official version and MD5 metadata, but MD5 detects change only and never authorizes installation. A replacement requires a complete official download, SHA-256 verification, published compatibility evidence, the closed-process gate, and the visible **Install verified arcDPS update** confirmation. A changed or replayed approval is rejected.

An unknown Guild Wars 2 build displays **GW2 update detected - combat temporarily paused; maps and API remain available.** It journals a request to disable the installed `arcdps_gw2citadel.dll`, then performs the exact-file move only after Guild Wars 2, its launcher, and GW2Citadel have closed. A later verified build journals and performs the matching re-enable under the same exclusion and recovery rules. This prevents an unsupported owned DLL from loading on the next launch while map, API, MumbleLink, settings, and saved-report features stay available.

The updater checks at startup and on an anchored 20-minute cadence with one check in flight. Install/migration transactions use recoverable backups and a durable journal. A later failure restores the prior application/provider layout. ArenaNet-owned executables, `.dat` files, and package files are always read-only to GW2Citadel.

## Map and visible-marker preview

The map and visible-marker features are still being developed and calibrated. Some squad, commander, mentor, team, or revealed-enemy icons may be missing or approximate depending on Guild Wars 2 UI scale, resolution, map mode, and whether the game itself renders the icon. Do not rely on this preview as a complete tactical map.

**VISIBLE GW2 MARKERS** is off until enabled. It processes only a cropped Guild Wars 2 minimap locally and mirrors supported icons already visible in that crop. It cannot reveal a private or hidden location. Balanced mode samples at 5 FPS; rotating and north-up minimaps use approximate alignment and are labeled **VISIBLE / APPROXIMATE**.

Capture and marker presentation pause or clear on minimize, game exit, map change, stale frames, low confidence, unrelated foreground applications, or an invalid minimap crop. Normal operation does not store frames. A diagnostic image requires separate confirmation, names the exact destination, and captures only one minimap crop-not chat, the account name, API keys, webhooks, or the rest of the screen. Frames, positions, account data, API data, and combat/provider data stay on the PC.

Screen capture, overlays, and add-ons may be affected by future ArenaNet policy or client changes. GW2Citadel is not endorsed by ArenaNet; stop using a preview feature if current ArenaNet guidance disallows it.

## Interface and features

The compact statistics window opens automatically. Use **MORE** for:

- Combat, DPS, boons, NPCs, and WvW siege statistics from the owned provider path; the existing Healing view has no owned live source in this preview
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

### Statistics remain empty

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

```powershell
dotnet test .\tests\GW2Citadel.Tests\GW2Citadel.Tests.csproj -c Release
powershell -File .\scripts\Build-ArcExtension.ps1 -Configuration Release
Invoke-Pester .\tests\Packaging\*.Tests.ps1
powershell -File .\scripts\Build-Patcher2Preview.ps1 -VerifyExtracted
```

Local settings are stored under `%LOCALAPPDATA%\GW2Citadel`. Generated preview artifacts are under `artifacts\patcher2-preview` and the signed owned manifest is under `artifacts\manifests`.

## Reporting problems

Use the official [Issues page](https://github.com/gameforgecollective/GW2Citadel/issues). Include the GW2Citadel version, Windows version, game mode, installed providers, exact reproduction steps, and screenshots with API keys, webhook URLs, and private account data hidden.

## Credits and licenses

GW2Citadel is independent and is not affiliated with or endorsed by ArenaNet or NCSOFT. Guild Wars 2 and related names and artwork belong to their respective owners. Third-party components remain subject to their original licenses; see `THIRD_PARTY_NOTICES.md`.

