# GW2Citadel Visible Marker Mirror Design

Date: 2026-08-09
Status: Approved direction; implementation pending specification review

## Goal

Mirror friendly markers that Guild Wars 2 already renders on the player's minimap onto the GW2Citadel map. The feature is read-only and must not reveal information hidden by the game, control gameplay, inspect private game memory, inject code, or automate input.

## Supported markers

- Public friendly commander tags currently visible to the player
- Private commander tags only when Guild Wars 2 already shows them to the player
- Party and squad member markers currently visible on the minimap
- Mentor tags currently visible on the minimap
- Squad map markers currently visible on the minimap

Enemy markers, stealthed players, hidden private tags, and markers outside the captured minimap are never inferred or reconstructed.

## User experience

The Map Events & Layers window gains a `VISIBLE GW2 MARKERS` toggle. It is off by default and includes a short notice that third-party tools are used at the account owner's risk.

When enabled, GW2Citadel finds the Guild Wars 2 client window and locates its visible minimap. It mirrors recognized markers into the existing local map. Each mirrored marker is identified as `VISIBLE / APPROXIMATE` in its tooltip or legend. A small status indicator reports `READY`, `CALIBRATING`, `PAUSED`, or `UNAVAILABLE`.

The mirror pauses instead of guessing when Guild Wars 2 is minimized, the minimap is covered or hidden, the capture is stale, map identity changes, or recognition confidence falls below the required threshold.

## Architecture

### Integration boundary

The marker mirror runs in the external GW2Citadel client, never inside an ArcDPS DLL. The existing ArcDPS bridge remains responsible only for supported combat-data transport. This separation ensures that capture or recognition failure cannot run on Guild Wars 2's rendering thread or cause the game to exit.

The implementation updates the main client, Mumble context parser, map renderer, settings, installer, self-repair checks, updater manifest, release documentation, and diagnostic status. The bridge package and protocol receive compatibility tests and version checks. Bridge source changes are made only if those tests identify a concrete compatibility defect; unrelated bridge behavior is not changed.

### Minimap capture

A Windows-only capture component reads pixels from the Guild Wars 2 window without injecting into the game. Capture is restricted to the detected minimap rectangle. Frames are processed at a low configurable rate, initially 5 frames per second, to limit CPU and GPU use.

### Minimap calibration

Calibration finds the minimap boundary and validates it using stable visual features. Mumble Link supplies the current map, compass dimensions, compass placement, rotation, map scale, player position, and game focus state where available. Citadel supports north-up and rotating minimaps.

Calibration must succeed for multiple consecutive frames before markers are displayed. It is repeated after resolution, UI scale, map, compass placement, or window-size changes.

### Marker recognition

Marker templates are derived from clean user-visible captures and stored as original GW2Citadel recognition data rather than redistributed game assets. Detection uses color and shape constraints plus temporal agreement across frames. Similar-looking terrain or UI pixels must not create a marker unless the confidence threshold and consecutive-frame rule are satisfied.

### Coordinate mapping

Detected marker offsets are measured relative to the player's minimap marker. Compass rotation and map scale convert those offsets into approximate continent coordinates. The existing native map renderer draws the resulting markers without changing its tile source or player-position pipeline.

### Safety boundary

The component performs no process-memory reads, packet inspection, DLL injection, hooks, game input, pathfinding, targeting, combat automation, or hidden-state inference. It never stores full gameplay frames. Diagnostic mode may save only an explicitly user-approved cropped minimap image with a visible privacy warning.

## Settings and persistence

- `Visible GW2 Markers`: off by default
- `Marker types`: Commander, Party/Squad, Mentor, Squad Markers
- `Capture rate`: Low (2 FPS), Balanced (5 FPS), Smooth (10 FPS)
- `Show confidence status`: on by default

Settings are stored locally in the existing GW2Citadel settings location. No screenshot or position data is uploaded.

## Failure handling

- If screen capture permission is unavailable, show a non-blocking explanation and leave the normal map working.
- If the minimap cannot be located, show `CALIBRATING` and render no mirrored markers.
- If recognition becomes unreliable, clear mirrored markers immediately rather than leaving stale positions.
- If Guild Wars 2 exits, stop capture and release all capture resources without affecting the ArcDPS bridge.
- On non-Windows builds, show the feature as unavailable; Linux support requires a separate capture implementation.

## Performance requirements

- Balanced mode targets no more than 5 cropped frames per second.
- Only the minimap rectangle is processed after calibration.
- Reuse image buffers and avoid retaining frames.
- Pause capture while GW2 is minimized, unfocused if the user selects that option, or the Citadel map is hidden.
- Marker processing must not delay Mumble position updates or ArcDPS data collection.

## Testing

Automated tests cover compass placement, rotation transforms, scale transforms, marker confidence, consecutive-frame confirmation, stale-marker removal, map changes, minimized-window behavior, and unsupported-platform behavior.

Recorded cropped test fixtures cover multiple resolutions, UI scales, day/night terrain, WvW maps, commander-tag colors, rotating maps, and overlapping icons. Fixtures must contain no account names, chat, or unrelated screen content.

Manual preview testing verifies that every mirrored marker was already visible on the GW2 minimap and that disabling `Show All Commander Tags` removes public tags from Citadel after the short confidence window.

## Release boundary

The feature ships first as an opt-in Windows preview. It will not be labeled final until false-positive testing passes across supported UI scales and ArenaNet has not introduced a conflicting policy or client change. GW2Citadel documentation will state that ArenaNet does not approve or endorse third-party programs and use remains at the account owner's risk.

The preview package includes compatible bridge and provider files, the updated self-repair tool, signed-file hashes, and a manifest that prevents arbitrary download URL substitution. Packaging validation confirms that the client still starts and exits safely when the bridge is missing, outdated, connected, disconnected, or unloading with Guild Wars 2.

## Update and self-repair behavior

GW2Citadel checks its fixed-origin signed update manifest at startup and every 20 minutes while running. A newer verified package may download automatically into a private staging directory, but installation waits until Guild Wars 2 and GW2Citadel are closed. Active ArcDPS, bridge, provider, or capture files are never replaced in place.

Self-repair validates the installed client, bridge compatibility payload, marker-recognition data, and cache schema against the signed manifest. It rebuilds disposable caches locally and restores damaged or outdated packaged files only from a successfully hash-verified staged release. Network failure leaves the current working installation intact. Every replacement creates a recoverable backup, and failed post-install validation rolls back to that backup.

The coordinator also checks deltaConnected's official arcDPS version and download metadata every 20 minutes. A newly observed arcDPS build is reported immediately, but it is installed only after the GW2Citadel compatibility manifest contains that exact build's SHA-256 hash and compatible bridge/provider versions. The upstream MD5 file may identify a changed download but is never accepted as the sole integrity check. This compatibility gate prevents an arcDPS API change from automatically breaking healing, boon, combat, or bridge integrations.

ArenaNet's launcher remains the only component allowed to patch Guild Wars 2 game files. GW2Citadel detects a changed game build, pauses add-on installation, and validates the complete compatible add-on set after the official launcher finishes. The managed set includes arcDPS, bridge, healing provider, boon table, Extras provider, GW2Citadel, marker-recognition data, and cache schema. No game executable or ArenaNet-owned data file is replaced by Citadel.
