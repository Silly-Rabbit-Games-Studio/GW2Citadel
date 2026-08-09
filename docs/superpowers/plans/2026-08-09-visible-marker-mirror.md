# GW2Citadel Visible Marker Mirror Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Add an opt-in Windows feature that mirrors friendly commander, party/squad, mentor, and squad-map markers already visible on the Guild Wars 2 minimap into GW2Citadel's native map.

**Architecture:** Extend the existing Mumble snapshot with compass metadata, capture only the calculated GW2 minimap rectangle using Windows screen APIs, classify visible marker-shaped pixel regions, and transform their offsets into approximate continent coordinates. Keep capture and recognition in the external client; the ArcDPS bridge remains isolated and is compatibility-tested rather than used as a position source.

**Tech Stack:** .NET 9, WPF, C# 12, Windows GDI/User32 P/Invoke, xUnit, PowerShell packaging and self-repair.

## Global Constraints

- Windows preview only; non-Windows builds report the feature as unavailable.
- The feature is off by default and never reads process memory, injects DLLs, inspects packets, sends game input, automates gameplay, or infers hidden state.
- Capture only the visible minimap rectangle at 2, 5, or 10 FPS; Balanced defaults to 5 FPS.
- Never retain full gameplay frames or upload screenshots or positions.
- Clear mirrored markers immediately when capture is stale, calibration is invalid, Guild Wars 2 is minimized, the map changes, or confidence is too low.
- Check the fixed-origin signed update manifest at startup and every 20 minutes; verified packages may stage automatically but install only after Guild Wars 2 and GW2Citadel close.
- Check deltaConnected's official arcDPS version metadata every 20 minutes; install a changed build only when the signed GW2Citadel compatibility manifest pins its SHA-256 and compatible bridge/provider set.
- Never patch ArenaNet game files; detect the official game build and let the Guild Wars 2 launcher finish before validating or installing the managed add-on set.
- Existing Mumble updates, ArcDPS combat transport, healing provider transport, and shutdown behavior must remain responsive.
- Every production behavior is introduced through a failing automated test first.

---

## File structure

- `GW2Citadel.Core/MumbleState.cs`: compass and process metadata exposed by Mumble.
- `GW2Citadel.Core/MumbleLinkReader.cs`: parses extended Mumble context.
- `MarkerMirror/VisibleMarkerSettings.cs`: opt-in settings and capture-rate policy.
- `MarkerMirror/MinimapGeometry.cs`: calculates the screen capture rectangle.
- `MarkerMirror/MinimapCalibration.cs`: validates the calculated rectangle across consecutive frames.
- `MarkerMirror/MarkerRecognizer.cs`: pure pixel-region classifier with no Windows dependency.
- `MarkerMirror/MarkerCoordinateMapper.cs`: transforms recognized offsets into map coordinates.
- `MarkerMirror/WindowsMinimapCapture.cs`: Windows-only cropped screen capture.
- `MarkerMirror/VisibleMarkerMirror.cs`: lifecycle, throttling, confidence, and stale-result orchestration.
- `MapOverlayWindow.cs`: renders approximate markers and status.
- `MapControlsWindow.cs`: exposes safe opt-in controls.
- `GW2Citadel-Self-Repair.ps1`: validates package and bridge compatibility without downloading arbitrary URLs.

### Task 1: Parse complete Mumble compass context

**Files:**
- Modify: `src/GW2Citadel/GW2Citadel.Core/MumbleState.cs`
- Modify: `src/GW2Citadel/GW2Citadel.Core/MumbleLinkReader.cs`
- Modify: `tests/GW2Citadel.Tests/Core/MumbleLinkReaderTests.cs`

**Interfaces:**
- Produces: `MumbleState.UiState`, `CompassWidth`, `CompassHeight`, `CompassRotation`, `MapCenterX`, `MapCenterY`, `MapScale`, `ProcessId`, `IsCompassTopRight`, and `GameHasFocus`.

- [ ] **Step 1: Write failing context parsing tests**

Add snapshot values at context offsets 48 through 80 and assert:

```csharp
MumbleState state = MumbleLinkReader.ParseSnapshot(snapshot);
Assert.Equal((ushort)300, state.CompassWidth);
Assert.Equal((ushort)250, state.CompassHeight);
Assert.Equal(1.25f, state.CompassRotation);
Assert.Equal(204489f, state.MapCenterX);
Assert.Equal(42, state.ProcessId);
Assert.True(state.IsCompassTopRight);
```

- [ ] **Step 2: Run the focused test and verify RED**

Run: `dotnet test tests/GW2Citadel.Tests/GW2Citadel.Tests.csproj --filter FullyQualifiedName~MumbleLinkReaderTests`

Expected: compile failure because the compass properties do not exist.

- [ ] **Step 3: Extend the state and parser**

Append optional fields to `MumbleState` so existing callers remain source-compatible:

```csharp
uint UiState = 0,
ushort CompassWidth = 0,
ushort CompassHeight = 0,
float CompassRotation = 0,
float PlayerContinentX = 0,
float PlayerContinentY = 0,
float MapCenterX = 0,
float MapCenterY = 0,
float MapScale = 0,
uint ProcessId = 0
```

Parse them from `ContextOffset + 48`, using little-endian helpers. Add `IsCompassTopRight => (UiState & 4) != 0` and `GameHasFocus => (UiState & 16) != 0`.

- [ ] **Step 4: Verify focused and full tests pass**

Run the focused command, then `dotnet test tests/GW2Citadel.Tests/GW2Citadel.Tests.csproj`.

- [ ] **Step 5: Commit**

Commit message: `Parse Mumble compass context`

### Task 2: Define opt-in settings and capture policy

**Files:**
- Create: `src/GW2Citadel/MarkerMirror/VisibleMarkerSettings.cs`
- Modify: `src/GW2Citadel/Map/MapControlSettings.cs`
- Modify: `src/GW2Citadel/GW2Citadel.Core/CitadelSettings.cs`
- Modify: `src/GW2Citadel/GW2Citadel.Core/SettingsStore.cs`
- Create: `tests/GW2Citadel.Tests/MarkerMirror/VisibleMarkerSettingsTests.cs`

**Interfaces:**
- Produces: `MarkerKind`, `MarkerCaptureRate`, `VisibleMarkerSettings`, `CaptureInterval`.

- [ ] **Step 1: Write failing default and rate tests**

```csharp
var settings = new VisibleMarkerSettings();
Assert.False(settings.Enabled);
Assert.Equal(TimeSpan.FromMilliseconds(200), settings.CaptureInterval);
Assert.True(settings.Commanders);
Assert.True(settings.PartyAndSquad);
```

- [ ] **Step 2: Verify RED because the types are missing**

Run the test filtered to `VisibleMarkerSettingsTests`.

- [ ] **Step 3: Implement immutable settings**

```csharp
public enum MarkerCaptureRate { Low, Balanced, Smooth }
public sealed record VisibleMarkerSettings(
    bool Enabled = false,
    bool Commanders = true,
    bool PartyAndSquad = true,
    bool Mentors = true,
    bool SquadMarkers = true,
    MarkerCaptureRate Rate = MarkerCaptureRate.Balanced)
{
    public TimeSpan CaptureInterval => Rate switch {
        MarkerCaptureRate.Low => TimeSpan.FromMilliseconds(500),
        MarkerCaptureRate.Smooth => TimeSpan.FromMilliseconds(100),
        _ => TimeSpan.FromMilliseconds(200)
    };
}
```

Add `VisibleMarkers` to `MapControlSettings`.

Persist only the toggle, marker-kind switches, and capture rate through `CitadelSettings`/`SettingsStore`. Loading a missing or older settings file must produce the safe disabled defaults; never persist frames or detected positions.

- [ ] **Step 4: Run focused and full tests**

- [ ] **Step 5: Commit**

Commit message: `Add visible marker mirror settings`

### Task 3: Calculate and validate the minimap capture rectangle

**Files:**
- Create: `src/GW2Citadel/MarkerMirror/MinimapGeometry.cs`
- Create: `src/GW2Citadel/MarkerMirror/MinimapCalibration.cs`
- Create: `tests/GW2Citadel.Tests/MarkerMirror/MinimapGeometryTests.cs`

**Interfaces:**
- Consumes: `MumbleState.CompassWidth`, `CompassHeight`, `IsCompassTopRight` and a GW2 client rectangle.
- Produces: `PixelRect Locate(PixelRect client, MumbleState state)`, `CalibrationResult Validate(PixelFrame frame, PixelRect candidate)`, and `bool IsValid`.

- [ ] **Step 1: Write failing bottom-right, top-right, and invalid tests**

```csharp
Assert.Equal(new PixelRect(1580, 830, 320, 240),
    MinimapGeometry.Locate(new PixelRect(0, 0, 1920, 1080), BottomRightState));
Assert.Equal(new PixelRect(1580, 10, 320, 240),
    MinimapGeometry.Locate(new PixelRect(0, 0, 1920, 1080), TopRightState));
Assert.False(MinimapGeometry.Locate(client, stateWithZeroCompass).IsValid);
```

- [ ] **Step 2: Verify RED because `MinimapGeometry` is missing**

- [ ] **Step 3: Implement geometry with explicit 10-pixel edge inset**

Use compass dimensions exactly, choose top or bottom from `IsCompassTopRight`, clamp to the client rectangle, and return invalid for dimensions below 100 pixels or outside the client.

- [ ] **Step 4: Add failing calibration-stability tests**

Feed three frames with a stable candidate boundary and assert calibration becomes ready only on frame three. Then change the client size, compass size, compass placement, and map ID independently and assert the result returns to `Calibrating` with no usable rectangle.

- [ ] **Step 5: Implement calibration state**

`MinimapCalibration` validates that the candidate contains the expected player-centered minimap structure and stable outer boundary, tracks the last client/compass/map signature, and requires three matching frames. It returns `CalibrationResult(Status, Rectangle, Confidence)` and resets on any signature change.

- [ ] **Step 6: Run focused and full tests**

- [ ] **Step 7: Commit**

Commit message: `Locate visible GW2 minimap safely`

### Task 4: Recognize visible friendly marker candidates

**Files:**
- Create: `src/GW2Citadel/MarkerMirror/PixelFrame.cs`
- Create: `src/GW2Citadel/MarkerMirror/MarkerRecognizer.cs`
- Create: `tests/GW2Citadel.Tests/MarkerMirror/MarkerRecognizerTests.cs`
- Create: `tests/GW2Citadel.Tests/Fixtures/MarkerMirror/README.md`

**Interfaces:**
- Produces: `RecognizedMarker(MarkerKind Kind, ScreenPoint Center, double Confidence)` and `IReadOnlyList<RecognizedMarker> Recognize(PixelFrame frame, VisibleMarkerSettings settings)`.

- [ ] **Step 1: Create synthetic failing recognition tests**

Build small in-memory frames containing isolated commander-color diamonds, party/squad dots, mentor stars, neutral terrain colors, and clipped edge shapes. Assert enabled kinds are returned, disabled kinds are omitted, terrain returns no marker, and confidence stays within `0..1`.

- [ ] **Step 2: Verify RED because recognizer types are missing**

- [ ] **Step 3: Implement connected-component recognition**

Classify candidate pixels using bounded HSV ranges, group adjacent pixels, reject components outside per-kind size/aspect/fill limits, and score color, shape, and edge completeness. Require confidence `>= 0.86`; do not use OCR or player names.

- [ ] **Step 4: Add privacy-safe cropped fixtures**

Document that fixtures contain only minimap crops with account names, chat, and unrelated screen content removed. Add at least one north-up and one rotating synthetic fixture; do not copy copyrighted full-map imagery into the repository.

- [ ] **Step 5: Run focused and full tests**

- [ ] **Step 6: Commit**

Commit message: `Recognize visible friendly minimap markers`

### Task 5: Map screen offsets to approximate continent positions

**Files:**
- Create: `src/GW2Citadel/MarkerMirror/MarkerCoordinateMapper.cs`
- Create: `tests/GW2Citadel.Tests/MarkerMirror/MarkerCoordinateMapperTests.cs`

**Interfaces:**
- Consumes: player continent point, marker pixel offset, compass rotation, and positive map scale.
- Produces: `MapPoint ToContinent(MapPoint player, ScreenPoint offset, float rotation, float mapScale)`.

- [ ] **Step 1: Write failing north-up, rotated, and invalid-scale tests**

```csharp
Assert.Equal(new MapPoint(1010, 980), mapper.ToContinent(new(1000, 1000), new(10, -20), 0, 1));
Assert.Equal(new MapPoint(1020, 1010), mapper.ToContinent(new(1000, 1000), new(10, -20), MathF.PI / 2, 1));
Assert.False(mapper.ToContinent(player, offset, 0, 0).IsValid);
```

- [ ] **Step 2: Verify RED**

- [ ] **Step 3: Implement a single rotation-and-scale transform**

Rotate screen offsets back into north-up coordinates, divide by the validated map scale, and add the result to the player continent coordinate. Reject non-finite inputs and scale `<= 0`.

- [ ] **Step 4: Run focused and full tests**

- [ ] **Step 5: Commit**

Commit message: `Map visible marker offsets to Tyria`

### Task 6: Capture only the visible minimap and orchestrate safe lifecycle

**Files:**
- Create: `src/GW2Citadel/MarkerMirror/IMinimapCapture.cs`
- Create: `src/GW2Citadel/MarkerMirror/WindowsMinimapCapture.cs`
- Create: `src/GW2Citadel/MarkerMirror/VisibleMarkerMirror.cs`
- Modify: `src/GW2Citadel/GW2Citadel.Core/NativeMethods.cs`
- Create: `tests/GW2Citadel.Tests/MarkerMirror/VisibleMarkerMirrorTests.cs`

**Interfaces:**
- Produces: `Task<MarkerMirrorSnapshot> UpdateAsync(MumbleState state, VisibleMarkerSettings settings, CancellationToken token)` and `Clear()`.
- `MarkerMirrorSnapshot` contains `MarkerMirrorStatus Status`, timestamp, map ID, and immutable markers.

- [ ] **Step 1: Write failing orchestration tests with a deterministic fake capture**

Test disabled, minimized, invalid geometry, two-frame confirmation, stale-frame clearing, map-change clearing, throttling, and cancellation. The fake supplies cropped `PixelFrame` values only; it must not mock recognition results.

- [ ] **Step 2: Verify RED**

- [ ] **Step 3: Implement Windows capture boundary**

Use `GetClientRect`, `ClientToScreen`, `IsIconic`, `GetForegroundWindow`, `GetDC`, `CreateCompatibleDC`, `CreateDIBSection`, `BitBlt`, and matching cleanup calls. Allocate a buffer sized only to `MinimapGeometry.Locate`. Return unavailable instead of throwing when handles or capture fail.

- [ ] **Step 4: Implement lifecycle and confidence confirmation**

Throttle from `VisibleMarkerSettings.CaptureInterval`; require the same kind within six pixels for two consecutive frames; clear after one invalid/stale frame; never preserve results across map IDs; release GDI objects in `finally`/`Dispose`.

- [ ] **Step 5: Run focused tests, full tests, and a 1,000-frame GDI handle leak check**

The leak check must show no sustained increase after capture objects are disposed.

- [ ] **Step 6: Commit**

Commit message: `Capture visible GW2 minimap markers safely`

### Task 7: Add controls and render mirrored markers

**Files:**
- Modify: `src/GW2Citadel/GW2Citadel/MapControlsWindow.cs`
- Modify: `src/GW2Citadel/GW2Citadel/MapOverlayWindow.cs`
- Modify: `src/GW2Citadel/GW2Citadel/OverlayWindow.cs`
- Create: `tests/GW2Citadel.Tests/MarkerMirror/MarkerPresentationTests.cs`

**Interfaces:**
- Consumes: `VisibleMarkerMirror.UpdateAsync` snapshots.
- Produces: map icons labeled `VISIBLE / APPROXIMATE` and status `READY`, `CALIBRATING`, `PAUSED`, or `UNAVAILABLE`.

- [ ] **Step 1: Write failing presentation-policy tests**

Assert friendly commander/party/squad/mentor markers use green or their visible tag color, all tooltips contain `VISIBLE / APPROXIMATE`, hidden kinds render nothing, and stale snapshots produce an empty presentation.

- [ ] **Step 2: Verify RED**

- [ ] **Step 3: Add controls**

Add `VISIBLE GW2 MARKERS`, four marker-kind checkboxes, capture-rate selector, and the third-party risk note. Keep the toggle off by default.

Add a diagnostic action that can save one cropped minimap frame only after a separate confirmation dialog. The dialog states the exact destination and that no full-screen image, chat, account name, or API key is collected. Normal operation never writes frames.

- [ ] **Step 4: Render markers without blocking Mumble updates**

Run mirror updates on a separate cancellation-controlled task, marshal immutable snapshots to WPF, render icons above tiles and below the information panel, and clear immediately on non-ready status. Dispose capture before closing map/overlay windows.

- [ ] **Step 5: Run focused/full tests and manually verify window resize/drag/minimize/close**

- [ ] **Step 6: Commit**

Commit message: `Display visible GW2 markers on Citadel map`

### Task 8: Update self-repair, manifest, bridge compatibility, and preview package

**Files:**
- Modify: `GW2Citadel-Self-Repair.ps1`
- Modify: `README.md`
- Modify: `SECURITY.txt`
- Create: `artifacts/manifests/GW2Citadel-visible-marker-preview.json`
- Create: `tests/Packaging/VisibleMarkerPackage.Tests.ps1`
- Modify: `src/GW2Citadel/GW2Citadel.csproj`

**Interfaces:**
- Produces: versioned Windows preview ZIP, SHA-256 digest, fixed-origin manifest, and bridge compatibility report.

- [ ] **Step 1: Write failing PowerShell package tests**

Assert the manifest contains only `https://github.com/gameforgecollective/GW2Citadel`, every artifact has a 64-character SHA-256 value, arbitrary URL replacement fails validation, the self-repair script refuses repair while GW2 is running, and bridge backup/restore remains reversible.

Also assert the update scheduler checks once at startup, schedules the next check for exactly 20 minutes later, does not overlap checks, stages only a newer valid version, leaves the current installation untouched on network/hash failure, and refuses installation while either GW2 or GW2Citadel is active.

Add arcDPS update tests asserting that a changed official `.version` or MD5 is detected, MD5 alone never authorizes installation, an unlisted SHA-256 remains `Compatibility Pending`, and only an exact SHA-256 plus bridge/provider compatibility entry can enter staging.

Add a game-build boundary test asserting that Citadel never writes `Gw2-64.exe`, `.dat`, or ArenaNet-owned package files, and that an official game-build change pauses add-on installation until the launcher and game processes are closed.

- [ ] **Step 2: Verify RED**

Run: `Invoke-Pester tests/Packaging/VisibleMarkerPackage.Tests.ps1`

- [ ] **Step 3: Implement signed-hash manifest validation and compatibility checks**

Keep the existing known bridge hash, require HTTPS and the exact `gameforgecollective/GW2Citadel` repository, download newer verified releases automatically into a private staging directory, verify every hash before staging or replacement, preserve backups, and never modify any bridge/provider file while GW2 or GW2Citadel is running.

Add an update scheduler with a 20-minute interval and a single-flight check. It may download a newer verified package automatically to a private staging directory. The installer runs only after both applications close, creates a recoverable backup, validates the installed hashes and cache schema, rebuilds disposable marker caches, and rolls back if post-install validation fails.

Poll `https://www.deltaconnected.com/arcdps/x64/d3d11.dll.version` and the official download metadata without executing downloaded content. Compare the observed build with the fixed-origin compatibility manifest. Compute SHA-256 locally and require an exact manifest match for the arcDPS DLL, bridge, healing provider, boon provider, and Extras provider before staging the set. Show `arcDPS update found — compatibility pending` until that entry exists.

Read the installed Guild Wars 2 build through supported file-version/process metadata only. Treat `Gw2-64.exe`, `.dat`, and ArenaNet package files as read-only. After the official launcher finishes, validate and stage arcDPS, bridge, healing provider, boon table, Extras provider, Citadel client, recognition data, and cache schema as one manifest-defined compatibility set.

- [ ] **Step 4: Perform bridge lifecycle regression tests**

Verify client startup and exit with bridge missing, healthy, mismatched, disconnected, and connected. Verify the existing bridge shutdown test still confirms no post-stop `Server.reset()` call. Change bridge source only if a failing compatibility test identifies a concrete defect.

- [ ] **Step 5: Update version and documentation**

Document opt-in behavior, capture limitations, privacy, ArenaNet risk notice, supported marker types, diagnostics, self-repair, and uninstall/disable steps. Set the next preview informational version without labeling it final.

- [ ] **Step 6: Run release verification**

Run all .NET tests, PowerShell packaging tests, Release publish, startup smoke test, cropped-capture manual test, GW2 minimize/exit test, and ZIP extraction startup test. Record warnings separately; no failed test may be waived.

- [ ] **Step 7: Commit**

Commit message: `Package visible marker mirror preview`

## Final acceptance checklist

- [ ] Only markers visibly present on the GW2 minimap appear in Citadel.
- [ ] Disabling `Show All Commander Tags` removes public tags after the two-frame confirmation window.
- [ ] Private or enemy markers not visible in GW2 never appear.
- [ ] North-up and rotating minimaps align within the documented approximate tolerance.
- [ ] Capture pauses and markers clear on minimize, map change, stale frame, low confidence, and game exit.
- [ ] No gameplay frames, positions, API keys, or account information leave the PC.
- [ ] ArcDPS combat/healing/boon data and game shutdown continue working.
- [ ] CPU/GPU use remains within the Balanced 5 FPS design target.
- [ ] Preview artifact hash and fixed-origin manifest verify successfully.
