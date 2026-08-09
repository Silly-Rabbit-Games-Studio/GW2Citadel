# Native Follow-Player Minimap Design

## Goal

Replace GW2Citadel's website-based navigation button with a native, interactive top-down minimap overlay that follows the local player inside Guild Wars 2.

## User Experience

- The map opens as a compact 420 by 420 pixel overlay.
- It is draggable and resizable between 280 by 280 and 700 by 700 pixels.
- The local player remains centered while the terrain moves underneath them.
- A player arrow rotates to match the character's facing direction.
- A fixed north compass and cardinal directions remain visible above the map.
- The footer displays the current official map name, player map coordinates, zoom level, and Tyrian day or night phase.
- Mouse-wheel input zooms the map while player-follow remains active.
- A `Center Player` action immediately restores the normal followed view after any temporary interaction.
- The overlay works for PvE, PvP, WvW, cities, lobbies, instances, and future maps published through official metadata.
- No map action opens a website or external browser.

## Data Sources

`MumbleLinkReader` supplies the current map ID, avatar position, and avatar-facing vector. `Gw2MapMetadataClient` loads current-map bounds and floor information from the official Guild Wars 2 API. Official Guild Wars 2 tiles provide the terrain image. Official map-floor data supplies published waypoints, points of interest, vistas, and other supported markers. WvW ownership and objective layers are requested only when the current map is classified as WvW.

The minimap shows only information supplied through documented Mumble Link and official APIs. It does not inspect game memory, packets, hidden actors, or player input.

## Components

### Mumble Snapshot

Expand `MumbleState` to include avatar position and facing vectors. Keep byte parsing separate from shared-memory access so the binary layout is testable.

### Map Metadata and Coordinate Conversion

Load map and continent rectangles from `/v2/maps/{id}`. Convert Mumble meters to map coordinates and then to continent coordinates using the official rectangle transforms. The converter also derives facing rotation for the player arrow.

### Tile Cache

Download official 256-pixel map tiles over HTTPS and store them under `%LOCALAPPDATA%\GW2Citadel\MapCache`. Use atomic writes, reuse existing tiles while offline, and prune least-recently-used files above 200 MB.

### Minimap View State

Compose the current map, centered player position, visible tile range, marker layers, facing angle, compass, coordinates, zoom, and Tyrian phase into an immutable view state. Network work stays outside the WPF window.

### Native WPF Renderer

Render cached tiles onto a clipped square canvas. Translate the map beneath a centered player arrow. Draw markers and WvW objective states as overlay elements. The compass stays screen-aligned while the player arrow rotates. The renderer does not host WebView2 and never navigates to an external URL.

## Interaction and Performance

- Default zoom is chosen to show useful nearby context without covering excessive screen space.
- Mouse-wheel zoom is clamped to supported official tile levels.
- Rendering is throttled to a lightweight cadence and updates only when the player, facing, map, or visible data changes.
- Downloads and rendering pause while the minimap is hidden.
- Map changes cancel obsolete requests and load the new current zone.
- Failed tile requests use valid cached tiles when available.

## Error Handling

- Missing Mumble Link: display `Waiting for Guild Wars 2 position data`.
- Unknown or unpublished map metadata: display `Map image unavailable` with the map ID.
- Offline API or tile service: retain valid cached data and show a small offline indicator.
- Invalid coordinates or bounds: suppress the player marker rather than placing it incorrectly.
- No failure opens a browser or substitutes an unrelated map.

## Verification

Automated tests cover Mumble byte parsing, coordinate conversion, map-mode classification, tile selection, cache reuse and pruning, zoom clamping, follow-player centering, compass orientation, Tyrian phase calculation, map switching, and hidden-window pause behavior.

Manual preview testing covers one PvE map, one PvP map, each available WvW map, a map transition, player movement and turning, zooming, resizing, offline cached operation, hiding and restoring the overlay, and normal Guild Wars 2 shutdown.

## Release Boundary

This native minimap is included in a new preview build for local testing. The final Complete Edition release and GitHub upload occur only after the user confirms the preview behavior in Guild Wars 2.
