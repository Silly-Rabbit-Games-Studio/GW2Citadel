# Current Zone Map Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Add a compact, mode-aware current-zone map with official tiles, live local position, map markers, WvW ownership, future-map discovery, and Tyrian time.

**Architecture:** `CurrentZoneMapService` composes Mumble state, official API metadata, tile selection, marker layers, WvW data, and a local Tyrian clock into immutable view state. The WPF map control renders cached 256-pixel official tiles and vector markers without placing network logic in the window.

**Tech Stack:** C# 12, .NET 9 WPF, HttpClient, System.Text.Json, Mumble Link, official Guild Wars 2 API and tile service, xUnit

## Global Constraints

- Default 420 by 420 pixels; resizable from 280 by 280 through 700 by 700.
- Discover maps from live official metadata; hardcoded IDs cannot be the support list.
- WvW objective layers appear only on WvW maps.
- Show only the local live position unless a supported provider supplies legitimate additional coordinates.
- Render `Map image unavailable` instead of substituting an unrelated map.
- Pause network refresh and rendering while hidden; use bounded local cache storage.
- Display Tyrian game time only, never computer local time.

---

### Task 1: Expand Mumble Link State Safely

**Files:**
- Modify: `src/GW2Citadel/Core/MumbleState.cs`
- Modify: `src/GW2Citadel/Core/MumbleLinkReader.cs`
- Test: `tests/GW2Citadel.Tests/Core/MumbleLinkReaderTests.cs`

**Interfaces:**
- Produces: `MumbleState(IsConnected, UiTick, MapId, AvatarPosition, AvatarFront, LastUpdatedUtc)`.

- [ ] **Step 1: Write a failing byte-layout test**

Construct a byte buffer containing UI version/tick, avatar position `(1,2,3)`, avatar front `(0,0,1)`, and context map ID `38`. Assert the reader returns the exact values and rejects a context shorter than 32 bytes.

- [ ] **Step 2: Verify RED, implement buffer parsing, and verify GREEN**

Keep production memory-map access separate from `ParseSnapshot(ReadOnlySpan<byte>)` so tests exercise real parsing without opening shared memory. Run: `dotnet test tests\GW2Citadel.Tests --filter MumbleLinkReaderTests`.

- [ ] **Step 3: Commit**

```powershell
git add src/GW2Citadel/Core/MumbleState.cs src/GW2Citadel/Core/MumbleLinkReader.cs tests/GW2Citadel.Tests/Core/MumbleLinkReaderTests.cs
git commit -m "Expose Mumble position and facing state"
```

### Task 2: Add Official Map Metadata Models and Discovery

**Files:**
- Create: `src/GW2Citadel/Map/MapMetadata.cs`
- Create: `src/GW2Citadel/Map/Gw2MapMetadataClient.cs`
- Create: `src/GW2Citadel/Map/MapModeClassifier.cs`
- Test: `tests/GW2Citadel.Tests/Map/MapMetadataTests.cs`

**Interfaces:**
- Produces: `Task<MapMetadata?> GetMapAsync(int mapId, CancellationToken token)` and `MapMode Classify(MapMetadata map, WvwAssociation? wvw)`.
- `MapMetadata` includes `Id`, `Name`, `Type`, `DefaultFloor`, `ContinentId`, `MapRect`, `ContinentRect`, and published floors.

- [ ] **Step 1: Write failing metadata and future-map tests**

Deserialize representative public, PvP, and WvW JSON. Use unknown map ID `999999` with WvW objective association and assert classification is `WvW` without adding the ID to a catalog.

- [ ] **Step 2: Verify RED, implement official endpoint parsing and capability classification, and verify GREEN**

Call `/v2/maps/{id}` and relevant WvW metadata endpoints through an injected `HttpClient`. Run: `dotnet test tests\GW2Citadel.Tests --filter MapMetadataTests`.

- [ ] **Step 3: Commit**

```powershell
git add src/GW2Citadel/Map tests/GW2Citadel.Tests/Map/MapMetadataTests.cs
git commit -m "Discover current and future maps from official metadata"
```

### Task 3: Convert Mumble Coordinates to Continent Coordinates

**Files:**
- Create: `src/GW2Citadel/Map/MapCoordinateConverter.cs`
- Test: `tests/GW2Citadel.Tests/Map/MapCoordinateConverterTests.cs`

**Interfaces:**
- Produces: `PointD ToContinent(Vector3 mumbleMeters, MapMetadata map)` and `double FacingRadians(Vector3 avatarFront)`.

- [ ] **Step 1: Write failing conversion tests**

Convert Mumble meters to inches using `39.3701`, map X/Z into `map_rect`, flip the vertical axis into `continent_rect`, and assert the map center converts to the continent rectangle center. Test north/east facing vectors separately.

- [ ] **Step 2: Verify RED, implement the affine transform, and verify GREEN**

Run: `dotnet test tests\GW2Citadel.Tests --filter MapCoordinateConverterTests`.

- [ ] **Step 3: Commit**

```powershell
git add src/GW2Citadel/Map/MapCoordinateConverter.cs tests/GW2Citadel.Tests/Map/MapCoordinateConverterTests.cs
git commit -m "Convert Mumble positions into official map coordinates"
```

### Task 4: Add Bounded Official Tile Cache

**Files:**
- Create: `src/GW2Citadel/Map/MapTileKey.cs`
- Create: `src/GW2Citadel/Map/MapTileCache.cs`
- Test: `tests/GW2Citadel.Tests/Map/MapTileCacheTests.cs`

**Interfaces:**
- Produces: `Task<Stream?> GetTileAsync(MapTileKey key, CancellationToken token)` and `Task PruneAsync(long maximumBytes, CancellationToken token)`.

- [ ] **Step 1: Write failing cache-hit, offline, and pruning tests**

Assert the second request for a tile does not call HTTP, an HTTP failure returns an existing cached tile, and pruning keeps total bytes at or below 200 MB by deleting the least recently used entries.

- [ ] **Step 2: Verify RED, implement atomic `.tmp` to final writes, and verify GREEN**

Use `%LOCALAPPDATA%\GW2Citadel\MapCache`, official `https://tiles.guildwars2.com/{continent}/{floor}/{zoom}/{x}/{y}.jpg` URLs, and a single concurrency lock per tile key. Run: `dotnet test tests\GW2Citadel.Tests --filter MapTileCacheTests`.

- [ ] **Step 3: Commit**

```powershell
git add src/GW2Citadel/Map/MapTileKey.cs src/GW2Citadel/Map/MapTileCache.cs tests/GW2Citadel.Tests/Map/MapTileCacheTests.cs
git commit -m "Add bounded official map tile cache"
```

### Task 5: Build Mode-Specific Marker Layers

**Files:**
- Create: `src/GW2Citadel/Map/MapMarker.cs`
- Create: `src/GW2Citadel/Map/MapMarkerService.cs`
- Create: `src/GW2Citadel/Map/WvwObjectiveService.cs`
- Test: `tests/GW2Citadel.Tests/Map/MapMarkerServiceTests.cs`

**Interfaces:**
- Produces: `Task<IReadOnlyList<MapMarker>> LoadMarkersAsync(MapMetadata map, MapMode mode, CancellationToken token)`.
- `MapMarker` includes `Id`, `Kind`, `Label`, `ContinentPosition`, `IconUrl`, and optional `TeamColor`/polygon.

- [ ] **Step 1: Write failing mode-layer tests**

Assert PvE receives exploration markers but no WvW ownership polygons; WvW receives camps/towers/keeps/castles/ruins and team colors but no hearts; PvP receives only published public markers.

- [ ] **Step 2: Verify RED, implement official-data mapping, and verify GREEN**

Do not synthesize NPC markers. Run: `dotnet test tests\GW2Citadel.Tests --filter MapMarkerServiceTests`.

- [ ] **Step 3: Commit**

```powershell
git add src/GW2Citadel/Map/MapMarker.cs src/GW2Citadel/Map/MapMarkerService.cs src/GW2Citadel/Map/WvwObjectiveService.cs tests/GW2Citadel.Tests/Map/MapMarkerServiceTests.cs
git commit -m "Add mode specific official map markers"
```

### Task 6: Add Map-Aware Tyrian Time

**Files:**
- Create: `src/GW2Citadel/Map/TyrianTimeService.cs`
- Create: `src/GW2Citadel/Map/DayNightProfile.cs`
- Test: `tests/GW2Citadel.Tests/Map/TyrianTimeServiceTests.cs`

**Interfaces:**
- Produces: `TyrianClockState GetState(DateTimeOffset utcNow, MapMetadata map)` with `TyrianTime`, `Phase`, `PhaseProgress`, and `TimeUntilNextPhase`.

- [ ] **Step 1: Write failing standard-cycle boundary tests**

Test the synchronized 120-minute cycle: Day 70 minutes corresponding to 06:00-20:00 Tyrian time, Dusk 5 minutes, Night 40 minutes, and Dawn 5 minutes. Add a data-selected Cantha/Castora profile with Day 55, Dusk 5, Night 55, Dawn 5. Test exact phase transitions and remaining durations.

- [ ] **Step 2: Verify RED, implement profile-based UTC calculation, and verify GREEN**

Maps known by metadata/profile data to have frozen or special cycles return `Unavailable` rather than a false standard clock. Run: `dotnet test tests\GW2Citadel.Tests --filter TyrianTimeServiceTests`.

- [ ] **Step 3: Commit**

```powershell
git add src/GW2Citadel/Map/TyrianTimeService.cs src/GW2Citadel/Map/DayNightProfile.cs tests/GW2Citadel.Tests/Map/TyrianTimeServiceTests.cs
git commit -m "Add map aware Tyrian day night clock"
```

### Task 7: Implement the Compact WPF Map View

**Files:**
- Create: `src/GW2Citadel/Map/MapViewportControl.cs`
- Modify: `src/GW2Citadel/MapOverlayWindow.cs`
- Create: `src/GW2Citadel/Map/CurrentZoneMapService.cs`
- Test: `tests/GW2Citadel.Tests/Map/CurrentZoneMapServiceTests.cs`

**Interfaces:**
- Consumes: Mumble state, metadata client, coordinate converter, tile cache, marker service, and Tyrian time service.
- Produces: immutable `CurrentZoneMapState` containing map label, mode, tiles, markers, local marker, clock, and status.

- [ ] **Step 1: Write failing service-state tests**

Assert map ID changes cancel stale loads; missing tile metadata produces `Map image unavailable`; hidden state stops polling; stale Mumble state removes the live marker; and future official map metadata loads without a client catalog entry.

- [ ] **Step 2: Verify RED and implement CurrentZoneMapService**

Use cancellation tokens for map switches, refresh local position at no more than 10 Hz while visible, refresh objectives/events no more than every 15 seconds, and make hidden state cancel both timers.

- [ ] **Step 3: Verify service tests GREEN**

Run: `dotnet test tests\GW2Citadel.Tests --filter CurrentZoneMapServiceTests`.

- [ ] **Step 4: Replace the link-only MapOverlayWindow**

Set default `Width`/`Height` to 420, `MinWidth`/`MinHeight` to 280, `MaxWidth`/`MaxHeight` to 700, and `ResizeMode = CanResizeWithGrip`. Render official tiles, compact scalable markers, WvW borders, local facing arrow, collapsed filters, center button, zoom slider, and bottom Tyrian clock strip.

- [ ] **Step 5: Run full tests and publish**

Run: `dotnet test GW2Citadel.sln -c Release` then `dotnet publish src\GW2Citadel\GW2Citadel.csproj -c Release -r win-x64 --self-contained false -o artifacts\client`.

Expected: all tests PASS and the map window build completes without warnings introduced by this task.

- [ ] **Step 6: Commit**

```powershell
git add src/GW2Citadel/Map src/GW2Citadel/MapOverlayWindow.cs tests/GW2Citadel.Tests/Map
git commit -m "Add compact live current zone map"
```
