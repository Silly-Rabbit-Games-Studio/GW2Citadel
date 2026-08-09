# Native Follow-Player Minimap Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Replace the external website navigation with a native, interactive top-down minimap that follows the local player and displays facing, compass, coordinates, official markers, and Tyrian time.

**Architecture:** Expand the documented Mumble Link snapshot, convert avatar coordinates through official map metadata, and compose immutable minimap state in a service outside the WPF window. A native WPF renderer displays cached official tiles beneath a centered rotating player arrow, with screen-aligned compass and status overlays.

**Tech Stack:** C# 12, .NET 9 WPF, Mumble Link shared memory, `HttpClient`, `System.Text.Json`, official Guild Wars 2 API and tile service, xUnit

## Global Constraints

- Default size is 420 by 420 pixels; resize limits are 280 by 280 through 700 by 700.
- Keep the local player centered and rotate only the player-facing arrow.
- Display a fixed north compass, official map name, coordinates, zoom, and Tyrian phase.
- Support PvE, PvP, WvW, cities, lobbies, instances, and future official maps.
- Do not use WebView2, external websites, undocumented memory, packet inspection, hidden actors, or input automation.
- WvW objective ownership appears only on WvW maps.
- Cache official tiles under `%LOCALAPPDATA%\GW2Citadel\MapCache` with a 200 MB limit.
- Pause downloads and rendering while hidden.
- Render `Map image unavailable` rather than opening a browser or displaying an unrelated map.

---

### Task 1: Parse Complete Mumble Position and Facing State

**Files:**
- Modify: `src/GW2Citadel/GW2Citadel.Core/MumbleState.cs`
- Modify: `src/GW2Citadel/GW2Citadel.Core/MumbleLinkReader.cs`
- Test: `tests/GW2Citadel.Tests/Core/MumbleLinkReaderTests.cs`

**Interfaces:**
- Produces: `MumbleState(bool IsConnected, uint UiTick, int MapId, Vector3 AvatarPosition, Vector3 AvatarFront)`.
- Produces: `static MumbleState ParseSnapshot(ReadOnlySpan<byte> snapshot)` for deterministic tests.

- [ ] **Step 1: Write a failing binary-layout test**

Create a 1364-byte fixture containing UI version, UI tick, avatar position `(1, 2, 3)`, avatar front `(0, 0, 1)`, context length `32`, and map ID `38` at context offset `28`. Assert every parsed field matches and a context shorter than 32 bytes produces map ID `0`.

- [ ] **Step 2: Run the focused test and verify RED**

Run: `dotnet test tests/GW2Citadel.Tests/GW2Citadel.Tests.csproj -c Release --filter FullyQualifiedName~MumbleLinkReaderTests`

Expected: FAIL because `ParseSnapshot`, `AvatarPosition`, and `AvatarFront` do not exist.

- [ ] **Step 3: Implement the documented snapshot parser**

Read UI version at byte `0`, UI tick at byte `4`, avatar position at bytes `8..19`, avatar front at bytes `20..31`, context length at byte `1104`, and map ID at context byte `28`. Use `System.Numerics.Vector3`; reject truncated buffers without throwing.

- [ ] **Step 4: Route shared-memory reads through the parser**

Read the mapped snapshot into one reusable buffer and call `ParseSnapshot`. Preserve the existing reopen behavior after `FileNotFoundException` and `IOException`.

- [ ] **Step 5: Run focused and full tests**

Run: `dotnet test GW2Citadel.sln -c Release`

Expected: all tests PASS.

- [ ] **Step 6: Commit**

```powershell
git add src/GW2Citadel/GW2Citadel.Core/MumbleState.cs src/GW2Citadel/GW2Citadel.Core/MumbleLinkReader.cs tests/GW2Citadel.Tests/Core/MumbleLinkReaderTests.cs
git commit -m "Expose Mumble position and facing data"
```

### Task 2: Load Official Map Metadata and Convert Coordinates

**Files:**
- Create: `src/GW2Citadel/Map/MapMetadata.cs`
- Create: `src/GW2Citadel/Map/Gw2MapMetadataClient.cs`
- Create: `src/GW2Citadel/Map/MapCoordinateConverter.cs`
- Create: `src/GW2Citadel/Map/MapModeClassifier.cs`
- Test: `tests/GW2Citadel.Tests/Map/MapCoordinateConverterTests.cs`
- Test: `tests/GW2Citadel.Tests/Map/MapMetadataTests.cs`

**Interfaces:**
- Produces: `Task<MapMetadata?> GetMapAsync(int mapId, CancellationToken token)`.
- Produces: `MapPoint ToContinent(Vector3 avatarMeters, MapMetadata map)`.
- Produces: `double FacingDegrees(Vector3 avatarFront)`.
- `MapMetadata` contains `Id`, `Name`, `Type`, `DefaultFloor`, `ContinentId`, `MapRect`, and `ContinentRect`.

- [ ] **Step 1: Write failing metadata deserialization tests**

Deserialize official-map JSON with `map_rect` and `continent_rect`, asserting exact rectangle values. Test public, PvP, WvW, and an unknown future type without a hardcoded map-ID catalog.

- [ ] **Step 2: Write failing coordinate and facing tests**

Assert the map-rectangle center converts to the continent-rectangle center after converting Mumble meters to inches with `39.3701`. Assert north `(0,0,1)` is `0` degrees and east `(1,0,0)` is `90` degrees.

- [ ] **Step 3: Run the focused tests and verify RED**

Run: `dotnet test tests/GW2Citadel.Tests/GW2Citadel.Tests.csproj -c Release --filter "FullyQualifiedName~MapMetadataTests|FullyQualifiedName~MapCoordinateConverterTests"`

Expected: FAIL because the map types do not exist.

- [ ] **Step 4: Implement metadata loading and affine conversion**

Use injected `HttpClient` with `/v2/maps/{id}`. Map avatar X and Z into `map_rect`, invert the vertical axis, and interpolate into `continent_rect`. Return an invalid point for zero-size rectangles instead of guessing.

- [ ] **Step 5: Run focused and full tests, then commit**

```powershell
dotnet test GW2Citadel.sln -c Release
git add src/GW2Citadel/Map tests/GW2Citadel.Tests/Map
git commit -m "Convert live player positions to official map coordinates"
```

### Task 3: Add a Bounded Official Tile Cache

**Files:**
- Create: `src/GW2Citadel/Map/MapTileKey.cs`
- Create: `src/GW2Citadel/Map/MapTileCache.cs`
- Test: `tests/GW2Citadel.Tests/Map/MapTileCacheTests.cs`

**Interfaces:**
- Produces: `Task<string?> GetTilePathAsync(MapTileKey key, CancellationToken token)`.
- Produces: `Task PruneAsync(long maximumBytes, CancellationToken token)`.
- `MapTileKey` contains `ContinentId`, `Floor`, `Zoom`, `X`, and `Y`.

- [ ] **Step 1: Write failing cache tests**

Use a fake HTTP handler to assert the second request is a cache hit, an existing cached tile survives an offline response, concurrent requests download once, temporary files are not returned, and least-recently-used pruning reduces total size to at most 200 MB.

- [ ] **Step 2: Verify RED**

Run: `dotnet test tests/GW2Citadel.Tests/GW2Citadel.Tests.csproj -c Release --filter FullyQualifiedName~MapTileCacheTests`

Expected: FAIL because `MapTileCache` does not exist.

- [ ] **Step 3: Implement secure atomic tile caching**

Request only `https://tiles.guildwars2.com/{continent}/{floor}/{zoom}/{x}/{y}.jpg`. Store tiles beneath the configured cache root, write to a uniquely named temporary file, validate a nonempty JPEG response, then atomically rename. Lock per normalized tile key.

- [ ] **Step 4: Implement bounded pruning and hidden-state cancellation**

Order files by last access time and remove the oldest until the directory is at or below the requested limit. Honor cancellation before HTTP requests and file writes.

- [ ] **Step 5: Run all tests and commit**

```powershell
dotnet test GW2Citadel.sln -c Release
git add src/GW2Citadel/Map/MapTileKey.cs src/GW2Citadel/Map/MapTileCache.cs tests/GW2Citadel.Tests/Map/MapTileCacheTests.cs
git commit -m "Cache official minimap tiles efficiently"
```

### Task 4: Compose Follow-Player Minimap State

**Files:**
- Create: `src/GW2Citadel/Map/MinimapViewState.cs`
- Create: `src/GW2Citadel/Map/MinimapStateService.cs`
- Create: `src/GW2Citadel/Map/TyrianClock.cs`
- Create: `src/GW2Citadel/Map/MapMarker.cs`
- Create: `src/GW2Citadel/Map/MapMarkerService.cs`
- Test: `tests/GW2Citadel.Tests/Map/MinimapStateServiceTests.cs`
- Test: `tests/GW2Citadel.Tests/Map/TyrianClockTests.cs`

**Interfaces:**
- Produces: `Task<MinimapViewState> BuildAsync(MumbleState mumble, int zoom, SizeD viewport, CancellationToken token)`.
- `MinimapViewState` includes map name, mode, player continent point, facing degrees, visible tile placements, visible markers, formatted coordinates, zoom, Tyrian phase, and status.

- [ ] **Step 1: Write failing follow-player tests**

Assert the player screen point is always the viewport center at 280, 420, and 700 pixels; tile offsets change when the avatar moves; facing changes only the arrow angle; zoom is clamped to official levels; and a map change cancels obsolete state.

- [ ] **Step 2: Write failing clock and marker tests**

Use fixed UTC instants to assert Tyrian phase labels and boundaries. Assert PvE markers load normally, WvW ownership is requested only for WvW mode, and unsupported marker data is ignored.

- [ ] **Step 3: Verify RED**

Run: `dotnet test tests/GW2Citadel.Tests/GW2Citadel.Tests.csproj -c Release --filter "FullyQualifiedName~MinimapStateServiceTests|FullyQualifiedName~TyrianClockTests"`

Expected: FAIL because the state service and clock do not exist.

- [ ] **Step 4: Implement immutable state composition**

Compute the centered world-to-screen transform, visible tile range, marker positions, formatted map coordinates, fixed compass heading, player-facing angle, and Tyrian phase. Return explicit `WaitingForPosition`, `Loading`, `Ready`, `OfflineCache`, or `MapUnavailable` status.

- [ ] **Step 5: Run all tests and commit**

```powershell
dotnet test GW2Citadel.sln -c Release
git add src/GW2Citadel/Map tests/GW2Citadel.Tests/Map
git commit -m "Compose native follow player minimap state"
```

### Task 5: Replace the Website Window with the Native WPF Minimap

**Files:**
- Replace: `src/GW2Citadel/GW2Citadel/MapOverlayWindow.cs`
- Modify: `src/GW2Citadel/GW2Citadel/OverlayWindow.cs`
- Test: `tests/GW2Citadel.Tests/Map/MapOverlayWindowTests.cs`

**Interfaces:**
- Consumes: `MumbleState`, `MinimapStateService`, and `MinimapViewState`.
- Produces: native `MapOverlayWindow.UpdatePosition(MumbleState state, bool gameRunning)` with no browser launch path.

- [ ] **Step 1: Write failing window-structure tests**

Assert default/minimum/maximum dimensions, no `WebView2`, no `Process.Start`, no `OPEN TYRIA MAP` or `OPEN WVW MAP` text, centered player marker, compass labels, coordinate footer, mouse-wheel zoom, and pause cancellation when hidden.

- [ ] **Step 2: Run the window tests and verify RED**

Run: `dotnet test tests/GW2Citadel.Tests/GW2Citadel.Tests.csproj -c Release --filter FullyQualifiedName~MapOverlayWindowTests`

Expected: FAIL because the current window contains the external website button and lacks a native canvas.

- [ ] **Step 3: Build the native renderer**

Use a clipped WPF `Canvas` for tile `Image` elements and marker shapes. Keep the player marker centered, rotate its arrow by `FacingDegrees`, draw `N`, `E`, `S`, and `W` screen-aligned, and bind the footer to map name, coordinates, zoom, and Tyrian phase.

- [ ] **Step 4: Add interaction and lifecycle behavior**

Keep window dragging outside the map surface, clamp resizing, update zoom on the mouse wheel, cancel outstanding work when hidden or closed, and resume with a fresh state when shown. Remove every website URL and browser launch.

- [ ] **Step 5: Run all tests and commit**

```powershell
dotnet test GW2Citadel.sln -c Release
git add src/GW2Citadel/GW2Citadel/MapOverlayWindow.cs src/GW2Citadel/GW2Citadel/OverlayWindow.cs tests/GW2Citadel.Tests/Map/MapOverlayWindowTests.cs
git commit -m "Replace website navigation with native minimap"
```

### Task 6: Build and Verify the Corrected Preview

**Files:**
- Modify: `artifacts/preview/GW2Citadel-Complete-Edition-v0.2.0-preview.2/PREVIEW-TESTING.txt`
- Create: `docs/testing/native-minimap-preview-checklist.md`

**Interfaces:**
- Produces: `artifacts/preview/GW2Citadel-Complete-Edition-v0.2.0-preview.2.zip`.

- [ ] **Step 1: Run clean automated verification**

Run: `dotnet test GW2Citadel.sln -c Release`

Expected: all tests PASS with zero errors.

- [ ] **Step 2: Publish into a clean preview directory**

Run: `dotnet publish src/GW2Citadel/GW2Citadel.csproj -c Release -r win-x64 --self-contained false -o artifacts/preview/GW2Citadel-Complete-Edition-v0.2.0-preview.2`

Expected: `GW2Citadel.exe` and its required runtime files exist.

- [ ] **Step 3: Perform a process startup smoke test**

Launch the published EXE, wait for its main window handle, verify it remains running for at least five seconds, close it normally, and confirm no new `.NET Runtime` application error was logged.

- [ ] **Step 4: Package and hash the preview**

Include the self-repair tool and verified bridge payload using their existing safe directory layout. Create the ZIP, extract it to a fresh directory, verify the EXE starts from the extracted package, and calculate SHA-256.

- [ ] **Step 5: Document manual game checks**

Record PvE movement and turning, player centering, compass direction, coordinates, zoom, resize limits, map transition, PvP, WvW ownership, Tyrian phase, hide/resume CPU behavior, offline cache, and normal Guild Wars 2 shutdown. Mark untested scenarios explicitly rather than claiming them.

- [ ] **Step 6: Commit preview documentation**

```powershell
git add docs/testing/native-minimap-preview-checklist.md
git commit -m "Document native minimap preview testing"
```

The preview remains local until the user completes in-game testing. Do not upload a final GitHub release from this task.
