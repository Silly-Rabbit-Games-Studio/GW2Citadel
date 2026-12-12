# Progress Tracker and Optional AI Advisor Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Add factual daily, weekly, character, and account progress tracking with an optional privacy-controlled OpenAI explanation layer.

**Architecture:** Typed GW2 endpoint clients feed a deterministic local analyzer that remains authoritative and functional offline. A separate consent-gated advisor creates a minimized redacted summary and calls the OpenAI Responses API only after explicit user action.

**Tech Stack:** C# 12, .NET 9 WPF, official GW2 API, Windows Credential Manager, OpenAI Responses API, System.Text.Json, xUnit

## Global Constraints

- `DAILY` and `AI ADVISOR` are independent master switches.
- All factual findings are generated locally before AI use.
- Every result shows source category and last refresh time.
- Unsupported or broken endpoint data displays `Data unavailable`.
- Never claim a specific missing hero challenge without reliable completion data.
- Users supply their own OpenAI key and acknowledge possible API charges.
- Never log or transmit GW2 keys, OpenAI keys, raw inventories, account identifiers, chat, combat logs, webhooks, or unrelated personal data.
- GW2Citadel must remain fully functional without OpenAI.

---

### Task 1: Add Typed GW2 Progress Clients and Permission Validation

**Files:**
- Create: `src/GW2Citadel/Progress/Gw2PermissionSet.cs`
- Create: `src/GW2Citadel/Progress/ProgressSnapshot.cs`
- Create: `src/GW2Citadel/Progress/Gw2ProgressClient.cs`
- Test: `tests/GW2Citadel.Tests/Progress/Gw2ProgressClientTests.cs`

**Interfaces:**
- Produces: `Task<Gw2PermissionSet> GetPermissionsAsync(CancellationToken token)`.
- Produces: `Task<ProgressSnapshot> LoadAsync(string characterName, CancellationToken token)`.

- [ ] **Step 1: Write failing endpoint-fixture tests**

Test token permissions, URL-encoded character names, Wizard's Vault daily/weekly, account achievements, dungeons, raids, world bosses, character core/build/equipment/training/quests, partial permission results, rate limits, empty hero-point response, and timestamps.

- [ ] **Step 2: Verify RED**

Run: `dotnet test tests/GW2Citadel.Tests/GW2Citadel.Tests.csproj -c Release --filter FullyQualifiedName~Gw2ProgressClientTests`

Expected: FAIL because progress clients do not exist.

- [ ] **Step 3: Implement permission-gated requests**

Send the GW2 key only in the Authorization header, request only endpoints allowed by token permissions, bound concurrency, and return per-section `Ready`, `PermissionMissing`, `Unavailable`, or `RateLimited` status.

- [ ] **Step 4: Implement conservative refresh caching**

Cache public metadata separately from private progress, retain last successful results on transient failure, and expose the exact retrieval time.

- [ ] **Step 5: Run tests and commit**

```powershell
dotnet test GW2Citadel.sln -c Release
git add src/GW2Citadel/Progress tests/GW2Citadel.Tests/Progress/Gw2ProgressClientTests.cs
git commit -m "Load documented GW2 progress safely"
```

### Task 2: Generate Deterministic Local Findings

**Files:**
- Create: `src/GW2Citadel/Progress/ProgressFinding.cs`
- Create: `src/GW2Citadel/Progress/ProgressAnalyzer.cs`
- Test: `tests/GW2Citadel.Tests/Progress/ProgressAnalyzerTests.cs`

**Interfaces:**
- Produces: `IReadOnlyList<ProgressFinding> Analyze(ProgressSnapshot snapshot)`.

- [ ] **Step 1: Write failing analysis tests**

Test incomplete training, empty equipment upgrades, incomplete Wizard's Vault objectives, remaining raid encounters, dungeon progress, world-boss completion, incomplete story/quests, unavailable hero points, partial permissions, and stable severity ordering.

- [ ] **Step 2: Verify RED**

Run: `dotnet test tests/GW2Citadel.Tests/GW2Citadel.Tests.csproj -c Release --filter FullyQualifiedName~ProgressAnalyzerTests`

Expected: FAIL because analyzer types do not exist.

- [ ] **Step 3: Implement explicit rules**

Each finding includes code, severity, title, evidence, source endpoint category, refresh time, and suggested user action. `Data unavailable` findings never imply incomplete progress.

- [ ] **Step 4: Run tests and commit**

```powershell
dotnet test GW2Citadel.sln -c Release
git add src/GW2Citadel/Progress/ProgressFinding.cs src/GW2Citadel/Progress/ProgressAnalyzer.cs tests/GW2Citadel.Tests/Progress/ProgressAnalyzerTests.cs
git commit -m "Add factual character progress analysis"
```

### Task 3: Add Secure OpenAI Advisor Boundary

**Files:**
- Create: `src/GW2Citadel/Advisor/OpenAiCredentialStore.cs`
- Create: `src/GW2Citadel/Advisor/AdvisorSummaryBuilder.cs`
- Create: `src/GW2Citadel/Advisor/OpenAiAdvisorClient.cs`
- Test: `tests/GW2Citadel.Tests/Advisor/AdvisorPrivacyTests.cs`

**Interfaces:**
- Produces: `AdvisorPreview BuildPreview(string characterDisplayName, IReadOnlyList<ProgressFinding> findings)`.
- Produces: `Task<AdvisorAnswer> AskAsync(AdvisorPreview approvedPreview, string question, CancellationToken token)`.

- [ ] **Step 1: Write failing privacy tests**

Test key never appears in settings/log objects, GW2 key redaction, account-ID redaction, inventory exclusion, webhook exclusion, explicit consent requirement, request cancellation, API-disabled operation, and local-finding precedence.

- [ ] **Step 2: Verify RED**

Run: `dotnet test tests/GW2Citadel.Tests/GW2Citadel.Tests.csproj -c Release --filter FullyQualifiedName~AdvisorPrivacyTests`

Expected: FAIL because advisor boundary types do not exist.

- [ ] **Step 3: Implement Windows Credential Manager storage**

Store only the OpenAI key under a GW2Citadel-specific credential target. Provide save, replace, test, and delete operations without exposing the value after entry.

- [ ] **Step 4: Implement minimized preview and Responses API request**

Send only approved finding codes, titles, evidence, refresh timestamps, selected profession/build summary, and the user's question. Do not upload files or raw endpoint responses. Label the response as generated advice.

- [ ] **Step 5: Run tests and commit**

```powershell
dotnet test GW2Citadel.sln -c Release
git add src/GW2Citadel/Advisor tests/GW2Citadel.Tests/Advisor/AdvisorPrivacyTests.cs
git commit -m "Add privacy controlled optional AI advisor"
```

### Task 4: Build Daily Tracker and Advisor UI

**Files:**
- Create: `src/GW2Citadel/GW2Citadel/ProgressWindow.cs`
- Create: `src/GW2Citadel/GW2Citadel/AdvisorWindow.cs`
- Modify: `src/GW2Citadel/GW2Citadel/ToolsWindow.cs`
- Modify: `src/GW2Citadel/GW2Citadel.Core/CitadelSettings.cs`
- Test: `tests/GW2Citadel.Tests/Progress/ProgressUiStateTests.cs`

- [ ] **Step 1: Write failing UI-state tests**

Assert independent toggles, section statuses, refresh timestamps, selected character, no-key operation, API cost notice, preview-before-send, cancel, clear key, stale result display, and authoritative local findings above generated advice.

- [ ] **Step 2: Verify RED**

Run: `dotnet test tests/GW2Citadel.Tests/GW2Citadel.Tests.csproj -c Release --filter FullyQualifiedName~ProgressUiStateTests`

Expected: FAIL because progress UI state is not implemented.

- [ ] **Step 3: Build the native progress window**

Add Daily, Weekly, Character, Story, Instances, and Data Status sections with source and refresh labels. Refresh only on demand or while visible at the configured conservative interval.

- [ ] **Step 4: Build the advisor consent flow**

Add key setup, cost notice, selected-data preview, editable question, send, cancel, generated label, and delete-key controls.

- [ ] **Step 5: Run all tests and commit**

```powershell
dotnet test GW2Citadel.sln -c Release
git add src/GW2Citadel/GW2Citadel/ProgressWindow.cs src/GW2Citadel/GW2Citadel/AdvisorWindow.cs src/GW2Citadel/GW2Citadel/ToolsWindow.cs src/GW2Citadel/GW2Citadel.Core/CitadelSettings.cs tests/GW2Citadel.Tests/Progress/ProgressUiStateTests.cs
git commit -m "Add daily tracker and optional advisor UI"
```

### Task 5: Integration and Preview Verification

**Files:**
- Create: `docs/testing/progress-advisor-preview-checklist.md`

- [ ] **Step 1: Run all automated tests and a clean publish**

Run `dotnet test GW2Citadel.sln -c Release`, then publish the Windows preview into a new empty output directory.

- [ ] **Step 2: Verify with no keys**

Confirm minimap, events, learning, and local public schedules work; private tracker sections explain missing GW2 permissions; advisor remains off.

- [ ] **Step 3: Verify with scoped test keys**

Confirm permission detection, character matching, findings, preview redaction, explicit OpenAI send, cancellation, key deletion, and absence of keys in logs/settings/package.

- [ ] **Step 4: Commit sanitized evidence**

```powershell
git add docs/testing/progress-advisor-preview-checklist.md
git commit -m "Document progress and advisor preview checks"
```
