# GW2Citadel Combat Normalizer, Column Detail, and Real Time Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Stabilize the ArcDPS statistics pipeline with original typed normalization, add a persistent three-level column-detail slider, and append a bounded REAL TIME diagnostics tab.

**Architecture:** `ArcBridgeClient` and `HealingProviderClient` continue transporting untrusted JSON. `CombatEventNormalizer` converts supported messages into typed records, `EncounterState` owns deterministic accumulation, and `StatisticsWindow` renders snapshots plus a bounded `RealTimeFeed`. Presentation detail is controlled by a persisted `ColumnDetailLevel` and never changes collected data.

**Tech Stack:** C# 12, .NET 9 WPF, `System.Text.Json`, named pipes, xUnit 2.9.3.

## Global Constraints

- Nexus is optional; copy no Nexus source, assets, names, or proprietary implementation.
- Consume only the existing ArcDPS bridge, optional healing provider, MumbleLink, and official Guild Wars 2 web API.
- Do not scan arbitrary game memory, automate input, or expose hidden/private players.
- Treat pipe and API input as untrusted and reject malformed records without terminating the UI or connection loop.
- One encounter reset clears Combat, Healing, Boons, NPCs, and Siege together; it does not clear Real Time history.
- Real Time retains at most 500 newest records and batches presentation on the existing 500 ms refresh interval.
- Preserve bounded bridge shutdown and do not hot-replace DLLs while Guild Wars 2 or GW2Citadel is running.
- Use the official [World versus World](https://wiki.guildwars2.com/wiki/World_versus_World) page and GW2 API schemas for player-facing terminology; represent current restructuring groups as WvW teams rather than inventing alliance membership.

---

## File Structure

- Create `src/GW2Citadel/Statistics/NormalizedCombatEvent.cs`: immutable normalized event contract and enums.
- Create `src/GW2Citadel/Statistics/CombatEventNormalizer.cs`: ArcDPS/healing JSON validation and conversion only.
- Create `src/GW2Citadel/Statistics/EncounterSnapshot.cs`: immutable table snapshot contracts.
- Create `src/GW2Citadel/Statistics/EncounterState.cs`: identities, group state, calculations, and shared reset clock.
- Create `src/GW2Citadel/Statistics/StatisticsProjection.cs`: pure conversion from encounter snapshots to existing WPF row records.
- Create `src/GW2Citadel/Statistics/ColumnDetailLevel.cs`: three persisted presentation levels.
- Create `src/GW2Citadel/Statistics/ColumnVisibilityPolicy.cs`: exact tab/column visibility matrix.
- Create `src/GW2Citadel/Statistics/RealTimeEntry.cs`: immutable feed row.
- Create `src/GW2Citadel/Statistics/RealTimeFeed.cs`: bounded, ordered, coalesced diagnostics state.
- Create `src/GW2Citadel/GW2Citadel/RealTimeRow.cs`: WPF row projection.
- Modify `src/GW2Citadel/GW2Citadel.Core/CitadelSettings.cs`: persist `ColumnDetail`.
- Modify `src/GW2Citadel/GW2Citadel/StatisticsTab.cs`: append `RealTime`.
- Modify `src/GW2Citadel/GW2Citadel/StatisticsWindow.cs`: render typed snapshots and Real Time feed.
- Modify `src/GW2Citadel/GW2Citadel/OverlayWindow.cs`: wire normalizer, persistence, slider, menu, and context events.
- Add focused xUnit files under `tests/GW2Citadel.Tests/Statistics` and `tests/GW2Citadel.Tests/Core`.

---

### Task 1: Typed provider normalization

**Files:**
- Create: `src/GW2Citadel/Statistics/NormalizedCombatEvent.cs`
- Create: `src/GW2Citadel/Statistics/CombatEventNormalizer.cs`
- Test: `tests/GW2Citadel.Tests/Statistics/CombatEventNormalizerTests.cs`

**Interfaces:**
- Consumes: cloned `JsonElement` messages from `ArcBridgeClient.EventReceived` and `HealingProviderClient.EventReceived`.
- Produces: `IReadOnlyList<NormalizedCombatEvent> CombatEventNormalizer.NormalizeArc(JsonElement message, DateTimeOffset receivedAt)` and `IReadOnlyList<NormalizedCombatEvent> CombatEventNormalizer.NormalizeHealing(JsonElement message, DateTimeOffset receivedAt)`.
- `NormalizedCombatEvent` exposes `Kind`, `Source`, `ReceivedAt`, `ProviderTime`, `Actor`, `Target`, `SkillId`, `SkillName`, `Amount`, `DurationMilliseconds`, and `Status`.

- [ ] **Step 1: Write failing normalization tests**

```csharp
[Fact]
public void DirectDamageNormalizesActorTargetAndPositiveAmount()
{
    using var json = JsonDocument.Parse(ArcFixtures.DirectDamage);
    var records = new CombatEventNormalizer().NormalizeArc(json.RootElement, Instant);
    var damage = Assert.Single(records.Where(x => x.Kind == NormalizedEventKind.Damage));
    Assert.Equal((ulong)10, damage.Actor.Id);
    Assert.Equal((ulong)20, damage.Target.Id);
    Assert.Equal(1840, damage.Amount);
}

[Theory]
[InlineData(-400, 0, 0, 0)]
[InlineData(400, 0, 1, 0)]
[InlineData(400, 0, 0, 1)]
public void InvalidStateOrActivationEventsDoNotCreateDamage(
    int value, int buffDamage, byte stateChange, byte activation)
{
    using var json = JsonDocument.Parse(ArcFixtures.Combat(value, buffDamage, stateChange, activation));
    Assert.DoesNotContain(
        new CombatEventNormalizer().NormalizeArc(json.RootElement, Instant),
        x => x.Kind == NormalizedEventKind.Damage);
}
```

- [ ] **Step 2: Run the focused tests and verify RED**

Run: `dotnet test tests/GW2Citadel.Tests/GW2Citadel.Tests.csproj --filter FullyQualifiedName~CombatEventNormalizerTests`

Expected: compilation fails because `CombatEventNormalizer` and `NormalizedCombatEvent` do not exist.

- [ ] **Step 3: Implement the minimal immutable contract and parser**

```csharp
public enum NormalizedEventKind
{
    Connection, Agent, GroupJoin, GroupUpdate, GroupLeave,
    Damage, Healing, Boon, Context, ParseError, Reset
}

public sealed record NormalizedActor(
    ulong Id, string DisplayName, uint Profession, uint Elite,
    uint Team, bool IsSelf, ushort InstanceId, ushort MasterInstanceId);

public sealed record NormalizedCombatEvent(
    NormalizedEventKind Kind,
    string Source,
    DateTimeOffset ReceivedAt,
    long ProviderTime,
    NormalizedActor? Actor = null,
    NormalizedActor? Target = null,
    uint SkillId = 0,
    string SkillName = "",
    long Amount = 0,
    long DurationMilliseconds = 0,
    string Status = "");
```

Implement `CombatEventNormalizer` with guarded `TryGetProperty`/numeric conversion. Emit agent observations before a supported action record, interpret positive direct or condition damage as Damage, negative supported values as Healing, tracked boon durations as Boon, and one ParseError record for structurally invalid supported message types. Ignore unsupported message types without error.

- [ ] **Step 4: Add healing-provider, boon, agent-update, legacy/current envelope, malformed-number, and unsupported-message cases**

```csharp
[Fact]
public void HealingProviderCreatesHealingRecordWithRecipientAndSkill()
{
    using var json = JsonDocument.Parse("""
        {"type":"HealingEvent","targetId":42,"targetName":"Raven","amount":900,
         "targetProfession":4,"targetElite":55,"skillName":"Water Spirit","time":1000}
        """);
    var healing = Assert.Single(new CombatEventNormalizer().NormalizeHealing(json.RootElement, Instant));
    Assert.Equal(NormalizedEventKind.Healing, healing.Kind);
    Assert.Equal("Raven", healing.Target!.DisplayName);
    Assert.Equal(900, healing.Amount);
}
```

- [ ] **Step 5: Run focused tests and verify GREEN**

Run: `dotnet test tests/GW2Citadel.Tests/GW2Citadel.Tests.csproj --filter FullyQualifiedName~CombatEventNormalizerTests`

Expected: all normalizer tests pass with no warnings.

- [ ] **Step 6: Commit Task 1**

```powershell
git add src/GW2Citadel/Statistics/NormalizedCombatEvent.cs src/GW2Citadel/Statistics/CombatEventNormalizer.cs tests/GW2Citadel.Tests/Statistics/CombatEventNormalizerTests.cs
git commit -m "Add typed ArcDPS combat normalization"
```

---

### Task 2: Deterministic encounter accumulation

**Files:**
- Create: `src/GW2Citadel/Statistics/EncounterSnapshot.cs`
- Create: `src/GW2Citadel/Statistics/EncounterState.cs`
- Test: `tests/GW2Citadel.Tests/Statistics/EncounterStateTests.cs`

**Interfaces:**
- Consumes: `void EncounterState.Apply(NormalizedCombatEvent record)`.
- Produces: `EncounterSnapshot EncounterState.CreateSnapshot()`, `bool EncounterState.ShouldReset(DateTimeOffset now, TimeSpan timeout)`, and `void EncounterState.Reset(DateTimeOffset at)`.
- `EncounterSnapshot` exposes immutable lists for combat, healing, boons, NPCs, siege, and group members plus `StartedAt`, `LastActivityAt`, and `Duration`.

- [ ] **Step 1: Write failing accumulation tests**

```csharp
[Fact]
public void OneClockCalculatesDamageHealingAndBoonUptime()
{
    var state = new EncounterState();
    state.Apply(Fixtures.Damage(atMs: 1_000, amount: 1_000));
    state.Apply(Fixtures.Healing(atMs: 6_000, amount: 500));
    state.Apply(Fixtures.Boon(atMs: 6_000, name: "Quickness", durationMs: 2_500));

    var snapshot = state.CreateSnapshot();
    Assert.Equal(200, Assert.Single(snapshot.Combat).Dps);
    Assert.Equal(100, Assert.Single(snapshot.Healing).Hps);
    Assert.Equal(50, Assert.Single(snapshot.Boons).Quickness);
}

[Fact]
public void ResetClearsEveryEncounterTableTogether()
{
    var state = Fixtures.PopulatedEncounter();
    state.Reset(Instant);
    var snapshot = state.CreateSnapshot();
    Assert.Empty(snapshot.Combat);
    Assert.Empty(snapshot.Healing);
    Assert.Empty(snapshot.Boons);
    Assert.Empty(snapshot.Npcs);
    Assert.Empty(snapshot.Siege);
}
```

- [ ] **Step 2: Run the focused tests and verify RED**

Run: `dotnet test tests/GW2Citadel.Tests/GW2Citadel.Tests.csproj --filter FullyQualifiedName~EncounterStateTests`

Expected: compilation fails because `EncounterState` and `EncounterSnapshot` do not exist.

- [ ] **Step 3: Implement identity, ownership, group, and encounter state**

Use dictionaries keyed by stable provider ID and instance ID. Delegate supplied-name/team decisions to the existing `ActorIdentityResolver`, profession display to `ProfessionCatalog`, and siege classification to `SiegeClassifier`. Keep pet/summon rows separate while recording their known owner profession. Update activity only for accepted Damage, Healing, or Boon records.

```csharp
public sealed class EncounterState
{
    public void Apply(NormalizedCombatEvent record);
    public EncounterSnapshot CreateSnapshot();
    public bool ShouldReset(DateTimeOffset now, TimeSpan timeout);
    public void Reset(DateTimeOffset at);
}
```

- [ ] **Step 4: Add edge-case tests for enemy placeholders, friendly names, pets, NPCs, siege, duplicate identity updates, and inactivity**

```csharp
[Theory]
[InlineData("Area")]
[InlineData("0")]
[InlineData("")]
public void HostilePlaceholderNeverBecomesACharacterName(string suppliedName)
{
    var state = new EncounterState();
    state.Apply(Fixtures.LocalAgent(team: 1));
    state.Apply(Fixtures.HostileAgent(suppliedName, team: 2));
    Assert.Contains(state.CreateSnapshot().Agents, x => x.DisplayName == "Enemy");
}
```

- [ ] **Step 5: Run normalizer, identity, siege, and encounter tests and verify GREEN**

Run: `dotnet test tests/GW2Citadel.Tests/GW2Citadel.Tests.csproj --filter "FullyQualifiedName~Statistics"`

Expected: all statistics tests pass.

- [ ] **Step 6: Commit Task 2**

```powershell
git add src/GW2Citadel/Statistics/EncounterSnapshot.cs src/GW2Citadel/Statistics/EncounterState.cs tests/GW2Citadel.Tests/Statistics/EncounterStateTests.cs
git commit -m "Accumulate normalized encounter statistics"
```

---

### Task 3: Persistent three-level column policy

**Files:**
- Create: `src/GW2Citadel/Statistics/ColumnDetailLevel.cs`
- Create: `src/GW2Citadel/Statistics/ColumnVisibilityPolicy.cs`
- Modify: `src/GW2Citadel/GW2Citadel.Core/CitadelSettings.cs`
- Test: `tests/GW2Citadel.Tests/Statistics/ColumnVisibilityPolicyTests.cs`
- Test: `tests/GW2Citadel.Tests/Core/SettingsStoreTests.cs`

**Interfaces:**
- Produces: `ColumnDetailLevel` values `Essential = 0`, `Standard = 1`, `Detailed = 2`.
- Produces: `bool ColumnVisibilityPolicy.IsVisible(StatisticsTab tab, string property, ColumnDetailLevel level)` and `double ColumnVisibilityPolicy.PreferredWidth(ColumnDetailLevel level)`.
- `CitadelSettings.ColumnDetail` defaults to `Essential` and safely falls back to `Essential` for invalid persisted values.

- [ ] **Step 1: Write failing exact-matrix and persistence tests**

```csharp
[Theory]
[InlineData(StatisticsTab.Combat, "Target", ColumnDetailLevel.Essential, false)]
[InlineData(StatisticsTab.Combat, "Target", ColumnDetailLevel.Standard, true)]
[InlineData(StatisticsTab.Boons, "Resistance", ColumnDetailLevel.Standard, false)]
[InlineData(StatisticsTab.Boons, "Resistance", ColumnDetailLevel.Detailed, true)]
public void VisibilityMatchesApprovedMatrix(
    StatisticsTab tab, string property, ColumnDetailLevel level, bool expected)
{
    Assert.Equal(expected, ColumnVisibilityPolicy.IsVisible(tab, property, level));
}
```

- [ ] **Step 2: Run focused tests and verify RED**

Run: `dotnet test tests/GW2Citadel.Tests/GW2Citadel.Tests.csproj --filter "FullyQualifiedName~ColumnVisibilityPolicyTests|FullyQualifiedName~SettingsStoreTests"`

Expected: compilation fails because the detail enum and policy do not exist.

- [ ] **Step 3: Implement the enum, complete visibility matrix, widths, and validated settings field**

```csharp
public enum ColumnDetailLevel { Essential = 0, Standard = 1, Detailed = 2 }

public static class ColumnVisibilityPolicy
{
    public static bool IsVisible(StatisticsTab tab, string property, ColumnDetailLevel level);
    public static double PreferredWidth(ColumnDetailLevel level) => level switch
    {
        ColumnDetailLevel.Essential => 540,
        ColumnDetailLevel.Standard => 650,
        ColumnDetailLevel.Detailed => 760,
        _ => 540
    };
}
```

Add `ColumnDetailLevel ColumnDetail = ColumnDetailLevel.Essential` to `CitadelSettings`. On load, normalize undefined enum values back to Essential before returning settings.

- [ ] **Step 4: Run focused tests and verify GREEN**

Run: `dotnet test tests/GW2Citadel.Tests/GW2Citadel.Tests.csproj --filter "FullyQualifiedName~ColumnVisibilityPolicyTests|FullyQualifiedName~SettingsStoreTests"`

Expected: all matrix and round-trip tests pass.

- [ ] **Step 5: Commit Task 3**

```powershell
git add src/GW2Citadel/Statistics/ColumnDetailLevel.cs src/GW2Citadel/Statistics/ColumnVisibilityPolicy.cs src/GW2Citadel/GW2Citadel.Core/CitadelSettings.cs tests/GW2Citadel.Tests/Statistics/ColumnVisibilityPolicyTests.cs tests/GW2Citadel.Tests/Core/SettingsStoreTests.cs
git commit -m "Add persistent column detail policy"
```

---

### Task 4: Bounded Real Time feed

**Files:**
- Create: `src/GW2Citadel/Statistics/RealTimeEntry.cs`
- Create: `src/GW2Citadel/Statistics/RealTimeFeed.cs`
- Test: `tests/GW2Citadel.Tests/Statistics/RealTimeFeedTests.cs`

**Interfaces:**
- Consumes: `void RealTimeFeed.Append(NormalizedCombatEvent record)`.
- Produces: `IReadOnlyList<RealTimeEntry> RealTimeFeed.Snapshot()`, `void RealTimeFeed.Clear()`, and `int Count`.
- `RealTimeEntry` exposes `Sequence`, `Time`, `Source`, `Category`, `Actor`, `Target`, `Summary`, and `Status`.

- [ ] **Step 1: Write failing ordering, source, coalescing, reset, and capacity tests**

```csharp
[Fact]
public void FeedKeepsOnlyNewestFiveHundredInSequenceOrder()
{
    var feed = new RealTimeFeed(capacity: 500);
    for (var i = 0; i < 510; i++) feed.Append(Fixtures.Status($"event-{i}"));
    var rows = feed.Snapshot();
    Assert.Equal(500, rows.Count);
    Assert.Equal("event-10", rows[0].Summary);
    Assert.Equal("event-509", rows[^1].Summary);
}

[Fact]
public void EquivalentConsecutiveConnectionStatesAreCoalesced()
{
    var feed = new RealTimeFeed();
    feed.Append(Fixtures.Connection("ArcDPS", "connected"));
    feed.Append(Fixtures.Connection("ArcDPS", "connected"));
    Assert.Single(feed.Snapshot());
}
```

- [ ] **Step 2: Run focused tests and verify RED**

Run: `dotnet test tests/GW2Citadel.Tests/GW2Citadel.Tests.csproj --filter FullyQualifiedName~RealTimeFeedTests`

Expected: compilation fails because `RealTimeFeed` does not exist.

- [ ] **Step 3: Implement the capacity-checked feed and deterministic summaries**

Use a private lock and queue/list; assign monotonically increasing sequence values. Coalesce only immediately consecutive connection entries with the same Source, Category, and Status. Preserve chronological insertion order. Clear resets rows but not the sequence counter.

- [ ] **Step 4: Run focused tests and verify GREEN**

Run: `dotnet test tests/GW2Citadel.Tests/GW2Citadel.Tests.csproj --filter FullyQualifiedName~RealTimeFeedTests`

Expected: all feed tests pass.

- [ ] **Step 5: Commit Task 4**

```powershell
git add src/GW2Citadel/Statistics/RealTimeEntry.cs src/GW2Citadel/Statistics/RealTimeFeed.cs tests/GW2Citadel.Tests/Statistics/RealTimeFeedTests.cs
git commit -m "Add bounded real-time diagnostics feed"
```

---

### Task 5: Statistics window and slider integration

**Files:**
- Create: `src/GW2Citadel/Statistics/StatisticsProjection.cs`
- Create: `src/GW2Citadel/GW2Citadel/RealTimeRow.cs`
- Modify: `src/GW2Citadel/GW2Citadel/StatisticsTab.cs`
- Modify: `src/GW2Citadel/GW2Citadel/StatisticsWindow.cs`
- Modify: `src/GW2Citadel/GW2Citadel/OverlayWindow.cs`
- Test: `tests/GW2Citadel.Tests/Statistics/StatisticsProjectionTests.cs`

**Interfaces:**
- `StatisticsWindow.Apply(NormalizedCombatEvent record)` updates encounter/feed state without parsing JSON.
- `StatisticsWindow.SetColumnDetail(ColumnDetailLevel level)` applies policy to tagged columns and updates width within the current monitor work area.
- `StatisticsWindow.ClearRealTimeFeed()` clears only Real Time.
- `StatisticsWindow.ColumnDetail` returns the active level.

- [ ] **Step 1: Write failing projection tests outside WPF controls**

Create `StatisticsProjection` as a public pure helper so tests can assert row values without opening a WPF window. It exposes `IReadOnlyList<CombatRow> Combat(EncounterSnapshot snapshot)`, `Healing(...)`, `Boons(...)`, `Npcs(...)`, and `Siege(...)`.

```csharp
[Fact]
public void SnapshotProjectionPreservesTargetProfessionAndRates()
{
    var snapshot = Fixtures.KnownSnapshot();
    var rows = StatisticsProjection.Combat(snapshot);
    var row = Assert.Single(rows);
    Assert.Equal("Semimira", row.Player);
    Assert.Equal("Ranger", row.Profession);
    Assert.Equal("Veteran Wolf", row.Target);
    Assert.Equal(1840, row.Damage);
}
```

- [ ] **Step 2: Run focused projection tests and verify RED**

Run: `dotnet test tests/GW2Citadel.Tests/GW2Citadel.Tests.csproj --filter FullyQualifiedName~StatisticsProjectionTests`

Expected: compilation fails because the projection helper is absent.

- [ ] **Step 3: Refactor `StatisticsWindow` to typed state and add REAL TIME**

Remove raw JSON parsing and encounter dictionaries from the window after tests cover equivalent behavior. Add the tabs in this exact order:

```csharp
Combat, Healing, Boons, Npcs, Siege, RealTime
```

Add a Real Time grid with Time, Source, Category, Actor, Target, Summary, and Status. Store each grid column's property key and owning `StatisticsTab`, then apply `ColumnVisibilityPolicy` whenever detail changes. Keep all grids read-only with horizontal scroll available.

- [ ] **Step 4: Replace the menu toggle with a three-position slider and persist changes**

```csharp
private MenuItem MakeColumnDetailSliderItem(CitadelSettings settings)
{
    var label = new TextBlock();
    var slider = new Slider
    {
        Minimum = 0,
        Maximum = 2,
        TickFrequency = 1,
        IsSnapToTickEnabled = true,
        Width = 180,
        Value = (int)settings.ColumnDetail
    };
    slider.ValueChanged += (_, _) => SetAndSaveColumnDetail((ColumnDetailLevel)(int)slider.Value, label);
    SetAndSaveColumnDetail(settings.ColumnDetail, label, save: false);
    var panel = new StackPanel();
    panel.Children.Add(label);
    panel.Children.Add(slider);
    return new MenuItem { Header = panel, StaysOpenOnClick = true };
}
```

Label values exactly `COLUMN DETAIL: ESSENTIAL`, `COLUMN DETAIL: STANDARD`, and `COLUMN DETAIL: DETAILED`. Add REAL TIME to both statistics menus and add `CLEAR REAL TIME FEED` below `RESET ENCOUNTER`.

- [ ] **Step 5: Wire provider and context records**

In `OverlayWindow`, create one `CombatEventNormalizer`. Normalize raw ArcDPS/healing messages off the pipe callback, marshal typed records to the dispatcher, then call `_statistics.Apply(record)`. Convert bridge/healing connection callbacks and Mumble map/Commander changes into typed Connection/Context records. Do not emit a context record every minimap refresh when values have not changed.

- [ ] **Step 6: Run statistics, settings, Mumble, and bridge tests and verify GREEN**

Run: `dotnet test tests/GW2Citadel.Tests/GW2Citadel.Tests.csproj --filter "FullyQualifiedName~Statistics|FullyQualifiedName~SettingsStore|FullyQualifiedName~MumbleLinkReader|FullyQualifiedName~ArcBridgeClientLifecycle"`

Expected: all selected tests pass.

- [ ] **Step 7: Commit Task 5**

```powershell
git add src/GW2Citadel/Statistics/StatisticsProjection.cs src/GW2Citadel/GW2Citadel/RealTimeRow.cs src/GW2Citadel/GW2Citadel/StatisticsTab.cs src/GW2Citadel/GW2Citadel/StatisticsWindow.cs src/GW2Citadel/GW2Citadel/OverlayWindow.cs tests/GW2Citadel.Tests/Statistics/StatisticsProjectionTests.cs
git commit -m "Add column slider and real-time statistics tab"
```

---

### Task 6: Lifecycle regression, documentation, and preview package

**Files:**
- Modify: `tests/GW2Citadel.Tests/Core/ArcBridgeClientLifecycleTests.cs`
- Modify: `README.md`
- Modify: `RELEASE_NOTES.txt`
- Modify: `docs/testing/native-minimap-preview-checklist.md`
- Modify: `src/GW2Citadel/GW2Citadel.csproj`
- Modify: `scripts/Build-VisibleMarkerPreview.ps1`
- Modify: `tests/Packaging/VisibleMarkerPackage.Tests.ps1`

**Interfaces:**
- The preview version advances from `0.2.0-preview.8` to the next unused preview number discovered from the repository immediately before packaging.
- The package contains no Nexus binary and retains the existing signed-manifest/hash verification behavior.

- [ ] **Step 1: Add a failing reconnect/no-duplicate lifecycle test**

```csharp
[Fact]
public async Task ReconnectSubscribesOncePerConnectionAndDoesNotReplayEvents()
{
    var observed = new ConcurrentQueue<string>();
    using var client = new ArcBridgeClient(UniquePipeName);
    client.EventReceived += json => observed.Enqueue(json.GetRawText());
    var server = RunTwoConnectionServerAsync(UniquePipeName);
    client.Start();
    await server.WaitAsync(TimeSpan.FromSeconds(6));
    Assert.Equal(2, observed.Count);
    Assert.Equal(2, SubscriptionCount);
}
```

- [ ] **Step 2: Run the lifecycle test and verify RED**

Run: `dotnet test tests/GW2Citadel.Tests/GW2Citadel.Tests.csproj --filter FullyQualifiedName~ReconnectSubscribesOncePerConnectionAndDoesNotReplayEvents`

Expected: the new two-connection fixture exposes any reconnect termination or duplicate behavior.

- [ ] **Step 3: Make the minimal lifecycle correction if the RED test identifies one**

Keep `Closing` terminal for an actual provider shutdown. For transient pipe loss, publish disconnected once, delay with cancellation, and reconnect. Track no event payloads between connections. Do not broaden exception swallowing beyond the existing cancellation/disconnect boundary.

- [ ] **Step 4: Update documentation and version**

Document the three slider positions, REAL TIME categories, 500-row bound, supported provider boundaries, Nexus-not-required statement, and live-test limitations. Update the manual checklist with slider persistence, all six tabs, clear-feed versus encounter-reset behavior, bridge restart, minimize/restore, drag/resize, and normal GW2/Citadel shutdown.

- [ ] **Step 5: Run all automated verification**

Run:

```powershell
dotnet test tests/GW2Citadel.Tests/GW2Citadel.Tests.csproj -c Release
Invoke-Pester tests/Packaging/VisibleMarkerPackage.Tests.ps1 -Output Detailed
dotnet build GW2Citadel.sln -c Release
```

Expected: all xUnit and Pester tests pass; Release build completes with zero errors and zero warnings.

- [ ] **Step 6: Build and inspect the preview artifact**

Run: `powershell -ExecutionPolicy Bypass -File scripts/Build-VisibleMarkerPreview.ps1`

Verify the ZIP contains GW2Citadel executable/runtime files, scripts, trust material, documentation, and required bridge patch assets; verify it contains no Nexus DLL or installer. Extract to a fresh temporary directory, launch with Guild Wars 2 closed, open all six tabs and all slider levels, then close normally and confirm exit code 0.

- [ ] **Step 7: Commit Task 6**

```powershell
git add tests/GW2Citadel.Tests/Core/ArcBridgeClientLifecycleTests.cs README.md RELEASE_NOTES.txt docs/testing/native-minimap-preview-checklist.md src/GW2Citadel/GW2Citadel.csproj scripts/Build-VisibleMarkerPreview.ps1 tests/Packaging/VisibleMarkerPackage.Tests.ps1 artifacts/manifests
git commit -m "Package combat normalizer preview"
```

- [ ] **Step 8: Record live verification honestly**

Do not mark Commander, WvW, squad, healing, boon, target, or shutdown behavior verified from automation alone. Provide Sarah the artifact path and SHA-256 plus a short in-game checklist. Publish or upload only after she explicitly approves the tested preview.
