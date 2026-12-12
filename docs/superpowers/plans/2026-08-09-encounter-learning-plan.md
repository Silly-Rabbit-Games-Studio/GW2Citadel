# Encounter Learning Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Add automatic and manual encounter learning for supported party, squad, story, expansion, and Living World activities.

**Architecture:** A reviewed versioned guide catalog maps supported arcDPS encounter IDs and map context to immutable mechanic sequences. An encounter selector resolves automatic versus manual selection, while native WPF surfaces show a short cue and complete guide without automating gameplay.

**Tech Stack:** C# 12, .NET 9 WPF, System.Text.Json, arcDPS bridge events, GW2 API character metadata, xUnit

## Global Constraints

- `LEARNING` is independently switchable.
- Automatic encounter identification and manual selection must both work.
- Visual cues are enabled with LEARNING; sound is optional and defaults off.
- Never press dodge, move, target, automate input, inspect packets, or read undocumented memory.
- API character context is metadata with a visible refresh time, not live combat state.
- Every guide and mechanic includes source attribution and catalog version.

---

### Task 1: Define the Encounter and Mechanic Catalog

**Files:**
- Create: `src/GW2Citadel/Learning/EncounterGuide.cs`
- Create: `src/GW2Citadel/Learning/MechanicCue.cs`
- Create: `src/GW2Citadel/Learning/EncounterCatalog.cs`
- Create: `assets/learning/encounter-guides.json`
- Test: `tests/GW2Citadel.Tests/Learning/EncounterCatalogTests.cs`

**Interfaces:**
- Produces: `EncounterGuide? FindByArcEncounter(long id)` and `IReadOnlyList<EncounterGuide> FindByCategory(...)`.
- Guides expose category, instance, wing, encounter, difficulty, group size, prerequisites, phases, roles, and ordered `MechanicCue` entries.

- [ ] **Step 1: Write failing catalog tests**

Test duplicate encounter keys, unsupported group sizes, empty phases, invalid cue order, missing attribution, raid wing lookup, fractal difficulty lookup, dungeon path lookup, and valid story/public-instance entries.

- [ ] **Step 2: Verify RED**

Run: `dotnet test tests/GW2Citadel.Tests/GW2Citadel.Tests.csproj -c Release --filter FullyQualifiedName~EncounterCatalogTests`

Expected: FAIL because learning catalog types do not exist.

- [ ] **Step 3: Implement strict catalog parsing**

Reject invalid catalogs atomically. Treat all guide text as display-only data and prohibit executable actions, scripts, URLs outside the source allowlist, and input bindings.

- [ ] **Step 4: Add an initial reviewed guide set**

Cover representative dungeon, fractal, raid wing, public/strike instance, story, expansion, and Living World encounters with phase mechanics, positioning, breakbar, defensive, and dodge guidance.

- [ ] **Step 5: Run tests and commit**

```powershell
dotnet test GW2Citadel.sln -c Release
git add src/GW2Citadel/Learning assets/learning tests/GW2Citadel.Tests/Learning/EncounterCatalogTests.cs
git commit -m "Add validated encounter learning catalog"
```

### Task 2: Resolve Automatic and Manual Encounter Selection

**Files:**
- Create: `src/GW2Citadel/Learning/EncounterObservation.cs`
- Create: `src/GW2Citadel/Learning/EncounterSelectionService.cs`
- Modify: `src/GW2Citadel/GW2Citadel.Core/ArcBridgeClient.cs`
- Test: `tests/GW2Citadel.Tests/Learning/EncounterSelectionTests.cs`

**Interfaces:**
- Produces: `EncounterSelection Resolve(EncounterObservation observation, string? manualGuideId, bool enabled)`.

- [ ] **Step 1: Write failing precedence tests**

Assert disabled returns none, manual selection overrides automatic, known arcDPS ID selects its guide, map context narrows ambiguity, unknown ID returns manual-only state, and encounter end clears automatic selection without clearing the saved manual choice.

- [ ] **Step 2: Verify RED**

Run: `dotnet test tests/GW2Citadel.Tests/GW2Citadel.Tests.csproj -c Release --filter FullyQualifiedName~EncounterSelectionTests`

Expected: FAIL because selection service does not exist.

- [ ] **Step 3: Parse supported encounter observations**

Map only documented bridge combat and state-change fields into the observation. Keep raw JSON outside the learning service.

- [ ] **Step 4: Implement selection precedence and lifecycle**

Use enabled, manual, automatic, ambiguous, and unavailable states with explicit reasons.

- [ ] **Step 5: Run tests and commit**

```powershell
dotnet test GW2Citadel.sln -c Release
git add src/GW2Citadel/Learning src/GW2Citadel/GW2Citadel.Core/ArcBridgeClient.cs tests/GW2Citadel.Tests/Learning/EncounterSelectionTests.cs
git commit -m "Recognize supported encounters safely"
```

### Task 3: Tailor Factual Guidance to Character Metadata

**Files:**
- Create: `src/GW2Citadel/Learning/CharacterCombatContext.cs`
- Create: `src/GW2Citadel/Learning/GuideContextService.cs`
- Modify: `src/GW2Citadel/GW2Citadel.Core/Gw2ApiClient.cs`
- Test: `tests/GW2Citadel.Tests/Learning/GuideContextServiceTests.cs`

**Interfaces:**
- Produces: `Task<CharacterCombatContext?> LoadAsync(string characterName, CancellationToken token)`.
- Produces: `IReadOnlyList<ContextNote> BuildNotes(EncounterGuide guide, CharacterCombatContext? context)`.

- [ ] **Step 1: Write failing context tests**

Test profession, build, equipment, and training parsing; missing permissions; stale timestamp labeling; no-key operation; and deterministic role notes without invented build scores.

- [ ] **Step 2: Verify RED**

Run: `dotnet test tests/GW2Citadel.Tests/GW2Citadel.Tests.csproj -c Release --filter FullyQualifiedName~GuideContextServiceTests`

Expected: FAIL because context service is absent.

- [ ] **Step 3: Implement minimal API reads and permission checks**

Use Authorization headers, URL-encode character names, cache bounded metadata, and expose refresh timestamps. Never log keys or response bodies containing inventory.

- [ ] **Step 4: Implement factual context notes**

Generate only rule-backed notes such as missing specializations, incomplete training, or empty upgrade slots.

- [ ] **Step 5: Run tests and commit**

```powershell
dotnet test GW2Citadel.sln -c Release
git add src/GW2Citadel/Learning src/GW2Citadel/GW2Citadel.Core/Gw2ApiClient.cs tests/GW2Citadel.Tests/Learning/GuideContextServiceTests.cs
git commit -m "Tailor encounter guides to character metadata"
```

### Task 4: Build Native Learning Controls

**Files:**
- Create: `src/GW2Citadel/GW2Citadel/LearningWindow.cs`
- Modify: `src/GW2Citadel/GW2Citadel/MapOverlayWindow.cs`
- Modify: `src/GW2Citadel/GW2Citadel.Core/CitadelSettings.cs`
- Test: `tests/GW2Citadel.Tests/Learning/LearningUiStateTests.cs`

- [ ] **Step 1: Write failing UI-state tests**

Assert toggle behavior, manual browser hierarchy, automatic badge, next-mechanic card, phase ordering, sound default-off, stale metadata label, and no command capable of generating game input.

- [ ] **Step 2: Verify RED**

Run: `dotnet test tests/GW2Citadel.Tests/GW2Citadel.Tests.csproj -c Release --filter FullyQualifiedName~LearningUiStateTests`

Expected: FAIL because native learning UI is missing.

- [ ] **Step 3: Build selector and guide panel**

Add category, instance, wing/path, encounter, and difficulty selection plus a phase list, glossary, practice mode, attribution, and refresh labels.

- [ ] **Step 4: Add minimap cue and optional sound**

Render a short display-only cue. Sound fires only for a new cue when enabled; it never causes input.

- [ ] **Step 5: Run tests and commit**

```powershell
dotnet test GW2Citadel.sln -c Release
git add src/GW2Citadel/GW2Citadel/LearningWindow.cs src/GW2Citadel/GW2Citadel/MapOverlayWindow.cs src/GW2Citadel/GW2Citadel.Core/CitadelSettings.cs tests/GW2Citadel.Tests/Learning/LearningUiStateTests.cs
git commit -m "Add native encounter learning controls"
```
