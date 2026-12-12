# Competitive Map Team Layers Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Add account-aware WvW red/green/blue and PvP red/blue map layers, with official API objective data and safe mirroring of only player markers visibly rendered by Guild Wars 2.

**Architecture:** A pure competitive-mode/domain layer resolves account world, match team, scores, and objective ownership from official API JSON. Marker recognition gains team-aware color classes while retaining silhouette and consecutive-frame gates. `MapOverlayWindow` consumes immutable snapshots, keeps API and capture status independent, and clears live markers on every invalidation boundary.

**Tech Stack:** .NET 9, C# 12, WPF, `HttpClient`, `System.Text.Json`, xUnit, Pester, existing Mumble Link and marker-mirror components.

## Global Constraints

- WvW has red, green, and blue teams; structured PvP has red and blue teams.
- Never assume the account's team is green.
- API data may enrich identity, scores, and objectives but may not create live player positions.
- Live player markers come only from a verified Guild Wars 2 minimap or expanded-map crop.
- Clear live markers on disappearance, stale/failed capture, minimize, exit, or map/shard/instance/mode change.
- Do not read game memory, inspect packets, automate gameplay, infer hidden positions, or retain expired enemy reveals.
- No Nexus binary or copied third-party implementation.

---

### Task 1: Competitive Mode and Team Domain

**Files:**
- Create: `src/GW2Citadel/Map/CompetitiveTeam.cs`
- Create: `src/GW2Citadel/Map/CompetitiveMapState.cs`
- Create: `src/GW2Citadel/Map/WvwMatchResolver.cs`
- Test: `tests/GW2Citadel.Tests/Map/CompetitiveMapStateTests.cs`

**Interfaces:**
- Produces: `CompetitiveTeam { None, Red, Green, Blue }`
- Produces: `WvwMatchResolver.Resolve(int accountWorldId, WvwMatchDocument document)`
- Produces: immutable `CompetitiveMapState` with mode, assigned team, scores, objectives, timestamp, and status.

- [ ] **Step 1: Write failing domain tests**

Test that a world present in `all_worlds.red` resolves Red, a different world in Green resolves Green, an unlisted world resolves None, and PvP rejects Green.

- [ ] **Step 2: Run the focused tests and verify RED**

Run: `dotnet test tests/GW2Citadel.Tests/GW2Citadel.Tests.csproj --filter FullyQualifiedName~CompetitiveMapStateTests`

- [ ] **Step 3: Implement the minimal pure domain types**

Parse exact API team names case-insensitively, keep unknown values as None, and expose all three WvW scores without reordering by the account team.

- [ ] **Step 4: Run focused tests and verify GREEN**

- [ ] **Step 5: Commit**

Commit message: `Add competitive map team domain`

---

### Task 2: Official API Account, World, and WvW Client

**Files:**
- Create: `src/GW2Citadel/Map/WvwApiClient.cs`
- Create: `src/GW2Citadel/Map/WvwApiModels.cs`
- Modify: `src/GW2Citadel/GW2Citadel.Core/Gw2ApiClient.cs`
- Test: `tests/GW2Citadel.Tests/Map/WvwApiClientTests.cs`

**Interfaces:**
- Consumes: API key from existing Windows Credential Manager flow.
- Produces: `Task<WvwAccountContext> LoadAccountContextAsync(string apiKey, CancellationToken token)`.
- Produces: `Task<CompetitiveMapState> LoadMatchAsync(WvwAccountContext account, CancellationToken token)`.

- [ ] **Step 1: Write failing JSON fixture tests**

Cover account world ID and WvW rank, world-name lookup, match team assignment, red/green/blue scores, objective owner, last-flipped time, guild ID, missing permission, unassigned world, malformed response, and cancellation.

- [ ] **Step 2: Run focused tests and verify RED**

- [ ] **Step 3: Implement injectable HTTP parsing and bounded cache expiry**

Use official HTTPS endpoints only. Preserve the last objective snapshot for a short stale interval with `LastUpdated`; never reuse API state as a player-position source.

- [ ] **Step 4: Run focused tests and verify GREEN**

- [ ] **Step 5: Commit**

Commit message: `Add account aware WvW API client`

---

### Task 3: Team-Aware Visible Marker Recognition

**Files:**
- Modify: `src/GW2Citadel/MarkerMirror/VisibleMarkerSettings.cs`
- Modify: `src/GW2Citadel/MarkerMirror/MarkerRecognizer.cs`
- Modify: `src/GW2Citadel/MarkerMirror/VisibleMarkerMirror.cs`
- Modify: `src/GW2Citadel/MarkerMirror/MarkerPresentationGate.cs`
- Test: `tests/GW2Citadel.Tests/MarkerMirror/MarkerRecognizerTests.cs`
- Test: `tests/GW2Citadel.Tests/MarkerMirror/VisibleMarkerMirrorTests.cs`

**Interfaces:**
- Adds marker kinds `FriendlyPlayer`, `TeamRed`, `TeamGreen`, `TeamBlue`, and `RevealedEnemy`.
- `Recognize` consumes current `MapMode` and account `CompetitiveTeam` so the same pixel cannot be ambiguously labeled.

- [ ] **Step 1: Add failing color-and-silhouette fixtures**

Cover cyan/blue squad dots, green/white friendly dots, red/green/blue competitive dots, orange/red revealed enemies, objective icons with wrong silhouettes, two-frame confirmation, disappearance, and mode transitions.

- [ ] **Step 2: Run focused tests and verify RED**

- [ ] **Step 3: Split color classification from silhouette classification**

Require a dot silhouette for player markers. Commander, mentor, squad-map, and objective silhouettes retain their own classifiers. In WvW, color identifies visible team; in PvP only red/blue are valid; in PvE competitive dots are omitted.

- [ ] **Step 4: Enforce immediate invalidation boundaries**

Clear player candidates on capture failure, minimize, exit, stale frame, map/shard/instance change, and mode change. A disappeared revealed enemy is never predicted or retained.

- [ ] **Step 5: Run focused and full marker tests and verify GREEN**

- [ ] **Step 6: Commit**

Commit message: `Recognize visible competitive team markers`

---

### Task 4: WvW Status Panel, Objective Layers, and Toggles

**Files:**
- Modify: `src/GW2Citadel/Map/MapControlSettings.cs`
- Modify: `src/GW2Citadel/GW2Citadel.Core/CitadelSettings.cs`
- Modify: `src/GW2Citadel/GW2Citadel.Core/SettingsStore.cs`
- Modify: `src/GW2Citadel/GW2Citadel/MapControlsWindow.cs`
- Modify: `src/GW2Citadel/GW2Citadel/MapOverlayWindow.cs`
- Test: `tests/GW2Citadel.Tests/Map/MapControlSettingsTests.cs`
- Test: `tests/GW2Citadel.Tests/Core/SettingsStoreTests.cs`
- Test: `tests/GW2Citadel.Tests/MarkerMirror/MarkerPresentationTests.cs`

**Interfaces:**
- Adds persistent toggles for scores, objectives/borders, party/squad, commander/mentor, and revealed enemies.
- WvW panel is mode-driven: visible in WvW, hidden outside WvW, manually minimizable for the session.

- [ ] **Step 1: Write failing settings and presentation tests**

Assert defaults, persistence, invalid-value fallback, WvW automatic visibility, PvP two-team legend, PvE neutral legend, team colors, and independent API/capture status labels.

- [ ] **Step 2: Run focused tests and verify RED**

- [ ] **Step 3: Implement the WvW panel and layer rendering**

Show account server/world, WvW rank, match/map, assigned team highlight, all three scores, victory points, and available skirmish data. Render objective ownership and borders from API snapshots. Render player dots only from marker snapshots.

- [ ] **Step 4: Implement PvP and PvE separation**

PvP uses red/blue and hides all WvW objective/score UI. PvE uses friendly marker presentation without competitive team labels.

- [ ] **Step 5: Run focused and full tests and verify GREEN**

- [ ] **Step 6: Commit**

Commit message: `Add competitive map status and layers`

---

### Task 5: Preview Packaging and Manual Test Handoff

**Files:**
- Modify: `README.md`
- Modify: `RELEASE_NOTES.txt`
- Modify: `docs/testing/native-minimap-preview-checklist.md`
- Modify: `src/GW2Citadel/GW2Citadel.csproj`
- Modify: `artifacts/manifests/GW2Citadel-visible-marker-preview.json`
- Modify: `artifacts/manifests/GW2Citadel-visible-marker-preview.json.sig`

**Interfaces:**
- Advances from `0.2.0-preview.10` to the next unused preview version.
- Produces a signed-manifest/hash-verified Windows ZIP with no Nexus files.

- [ ] **Step 1: Update documentation and version**

Document API permissions, WvW/PvP mode behavior, layer toggles, stale status, visible-only enemy boundary, and live-test limitations.

- [ ] **Step 2: Run complete verification**

Run:

```powershell
dotnet test tests\GW2Citadel.Tests\GW2Citadel.Tests.csproj -c Release
powershell.exe -NoProfile -Command "Invoke-Pester -Script 'tests\Packaging\VisibleMarkerPackage.Tests.ps1' -EnableExit"
dotnet build GW2Citadel.sln -c Release --no-restore
```

- [ ] **Step 3: Build and inspect the preview**

Run: `powershell.exe -NoProfile -ExecutionPolicy Bypass -File scripts\Build-VisibleMarkerPreview.ps1`

Verify one executable, zero Nexus entries, matching SHA-256, extracted startup, normal close exit code 0, and a clean git diff.

- [ ] **Step 4: Commit**

Commit message: `Package competitive map preview`

- [ ] **Step 5: Hand off manual in-game checks**

Do not mark server assignment, real WvW/PvP colors, squad dots, expanded-map calibration, enemy reveal expiry, or shutdown verified until Sarah tests them in Guild Wars 2.
