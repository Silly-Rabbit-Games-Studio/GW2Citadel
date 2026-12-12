# Event Trigger Overlay Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Add selectable current-map, world-boss, and major-meta countdowns and reminders to the native minimap.

**Architecture:** A signed local schedule catalog feeds a deterministic UTC recurrence engine. `EventTriggerService` filters selected events against the current minimap state and emits presentation-neutral reminders consumed by the native WPF overlay.

**Tech Stack:** C# 12, .NET 9 WPF, System.Text.Json, SHA-256, xUnit

## Global Constraints

- `EVENTS` is independently switchable and defaults off for existing users.
- Visual reminders are enabled when EVENTS is on; sound is optional and defaults off.
- Supported reminder lead times are exactly 5, 10, 15, and 30 minutes.
- Never label schedule-derived state as live instance state.
- Runtime data comes only from reviewed signed catalogs and documented official APIs.
- No browser, WebView2, arbitrary runtime scraping, or input automation.

---

### Task 1: Define and Validate the Signed Event Catalog

**Files:**
- Create: `src/GW2Citadel/Events/EventDefinition.cs`
- Create: `src/GW2Citadel/Events/EventCatalog.cs`
- Create: `src/GW2Citadel/Events/EventCatalogValidator.cs`
- Create: `assets/events/event-catalog.json`
- Test: `tests/GW2Citadel.Tests/Events/EventCatalogTests.cs`

**Interfaces:**
- Produces: `EventCatalog Load(Stream json, string expectedSha256)`.
- `EventDefinition` exposes `Id`, `Name`, `Category`, `MapId`, `MapPoint?`, `TimeSpan[] StartsUtc`, `TimeSpan Duration`, `bool CanBeManuallyTriggered`, and `string SourceLabel`.

- [ ] **Step 1: Write failing validation tests**

Test duplicate IDs, invalid map coordinates, invalid UTC times, nonpositive duration, unknown category, hash mismatch, and a valid recurring world boss.

- [ ] **Step 2: Verify RED**

Run: `dotnet test tests/GW2Citadel.Tests/GW2Citadel.Tests.csproj -c Release --filter FullyQualifiedName~EventCatalogTests`

Expected: FAIL because the catalog types do not exist.

- [ ] **Step 3: Implement strict parsing and SHA-256 validation**

Reject the entire catalog on any invalid entry. Normalize IDs ordinally and never accept URLs or executable content in the catalog.

- [ ] **Step 4: Add the reviewed initial catalog**

Include synchronized core world bosses and verified major metas with names, map IDs, positions when verified, UTC starts, duration, manual-trigger warnings, and source labels.

- [ ] **Step 5: Run tests and commit**

```powershell
dotnet test GW2Citadel.sln -c Release
git add src/GW2Citadel/Events assets/events tests/GW2Citadel.Tests/Events/EventCatalogTests.cs
git commit -m "Add validated GW2 event schedule catalog"
```

### Task 2: Calculate Upcoming Events and Trigger Reminders

**Files:**
- Create: `src/GW2Citadel/Events/EventOccurrence.cs`
- Create: `src/GW2Citadel/Events/EventScheduleEngine.cs`
- Create: `src/GW2Citadel/Events/EventTriggerService.cs`
- Test: `tests/GW2Citadel.Tests/Events/EventScheduleEngineTests.cs`

**Interfaces:**
- Produces: `IReadOnlyList<EventOccurrence> GetOccurrences(DateTimeOffset now, TimeSpan horizon)`.
- Produces: `IReadOnlyList<EventReminder> Update(EventTriggerSettings settings, int currentMapId, DateTimeOffset now)`.

- [ ] **Step 1: Write failing recurrence tests**

Test midnight UTC wrapping, simultaneous bosses, current-map filtering, Starting Soon filtering, scheduled-window labeling, manual-trigger warnings, disabled state, and one reminder per occurrence.

- [ ] **Step 2: Verify RED**

Run: `dotnet test tests/GW2Citadel.Tests/GW2Citadel.Tests.csproj -c Release --filter FullyQualifiedName~EventScheduleEngineTests`

Expected: FAIL because the schedule engine is missing.

- [ ] **Step 3: Implement deterministic occurrence generation**

Generate occurrences from the catalog's daily UTC times, retain stable occurrence IDs, and label states only as `Upcoming`, `Starting`, `Scheduled Window`, or `Schedule Unavailable`.

- [ ] **Step 4: Implement reminder de-duplication and settings**

Persist selected IDs, filter, lead time, master enabled flag, and sound flag. Reset reminder history only after an occurrence ends.

- [ ] **Step 5: Run tests and commit**

```powershell
dotnet test GW2Citadel.sln -c Release
git add src/GW2Citadel/Events tests/GW2Citadel.Tests/Events/EventScheduleEngineTests.cs
git commit -m "Add selectable event countdown triggers"
```

### Task 3: Add Native Event Selector and Minimap Layer

**Files:**
- Create: `src/GW2Citadel/GW2Citadel/EventSelectorWindow.cs`
- Modify: `src/GW2Citadel/GW2Citadel/MapOverlayWindow.cs`
- Modify: `src/GW2Citadel/GW2Citadel.Core/CitadelSettings.cs`
- Test: `tests/GW2Citadel.Tests/Events/EventUiStateTests.cs`

**Interfaces:**
- Consumes: `EventTriggerService.Update(...)`.
- Produces: `EVENTS` toggle, selector filters, countdown rows, verified map markers, visual reminders, and optional sound.

- [ ] **Step 1: Write failing UI-state tests**

Assert master off suppresses rows/markers/sound, sound defaults off, selection survives map changes, filters return correct rows, and verified positions alone create markers.

- [ ] **Step 2: Verify RED**

Run: `dotnet test tests/GW2Citadel.Tests/GW2Citadel.Tests.csproj -c Release --filter FullyQualifiedName~EventUiStateTests`

Expected: FAIL because event UI state is not integrated.

- [ ] **Step 3: Build the compact native selector**

Add category checkboxes, event selection, `Current Map`, `Starting Soon`, and `All`, plus lead-time and sound controls. Do not host web content.

- [ ] **Step 4: Render countdowns and reminders**

Add a compact list and marker layer to the minimap. Play a packaged short sound only when the setting is enabled and a new reminder is emitted.

- [ ] **Step 5: Run full tests and commit**

```powershell
dotnet test GW2Citadel.sln -c Release
git add src/GW2Citadel/GW2Citadel/EventSelectorWindow.cs src/GW2Citadel/GW2Citadel/MapOverlayWindow.cs src/GW2Citadel/GW2Citadel.Core/CitadelSettings.cs tests/GW2Citadel.Tests/Events/EventUiStateTests.cs
git commit -m "Add native minimap event controls"
```

### Task 4: Preview Verification

**Files:**
- Create: `docs/testing/event-trigger-preview-checklist.md`

- [ ] **Step 1: Verify catalog, schedule, and UI tests**

Run: `dotnet test GW2Citadel.sln -c Release` and require zero failures.

- [ ] **Step 2: Test UTC rollover and two scheduled occurrences**

Record event name, expected UTC start, displayed countdown, visual reminder, sound-off behavior, current-map filter, and manual-trigger warning.

- [ ] **Step 3: Commit sanitized evidence**

```powershell
git add docs/testing/event-trigger-preview-checklist.md
git commit -m "Document event trigger preview checks"
```
