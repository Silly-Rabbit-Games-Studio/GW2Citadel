# Statistics Data Patch Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Build a testable GW2Citadel client that correctly classifies players, enemies, NPCs, pets, and siege; tracks incoming attackers; and displays provider-supplied NPC health.

**Architecture:** Restore the recoverable managed source into a normal .NET solution, then move identity, health, siege, and incoming-attack logic out of `StatisticsWindow` into focused state classes. `StatisticsWindow` remains the WPF adapter that parses bridge JSON into typed observations and renders immutable rows.

**Tech Stack:** C# 12, .NET 9, WPF, System.Text.Json, xUnit, arcDPS bridge v1 JSON events

## Global Constraints

- Windows x64 client; target `net9.0-windows` with WPF enabled.
- Do not read undocumented game memory, inspect packets, automate input, or reveal hidden actors.
- Never estimate missing health; render `Unknown` when provider data is insufficient.
- Hostile player names are anonymized as `Enemy`; supplied friendly names are preserved.
- `Attacking You` means a qualifying incoming damage event occurred in the last five seconds.
- Keep third-party add-ons independently updateable; do not merge them into the managed client DLL.

---

### Task 1: Restore a Maintainable Source and Test Solution

**Files:**
- Create: `src/GW2Citadel/GW2Citadel.csproj`
- Create: `src/GW2Citadel/App.xaml`
- Create: `src/GW2Citadel/App.xaml.cs`
- Create: `src/GW2Citadel/OverlayWindow.cs`
- Create: `src/GW2Citadel/StatisticsWindow.cs`
- Create: `src/GW2Citadel/MapOverlayWindow.cs`
- Create: `src/GW2Citadel/Core/ArcBridgeClient.cs`
- Create: `src/GW2Citadel/Core/MumbleLinkReader.cs`
- Create: remaining recovered window, module, row, and core `.cs` files listed by `decompiled-v0.1.54.2/GW2Citadel.csproj`
- Create: `tests/GW2Citadel.Tests/GW2Citadel.Tests.csproj`
- Create: `GW2Citadel.sln`
- Modify: `.gitignore`

**Interfaces:**
- Produces: buildable `GW2Citadel.sln` and xUnit test project referencing `GW2Citadel.csproj`.

- [ ] **Step 1: Add a failing baseline assembly test**

```csharp
using Xunit;

namespace GW2Citadel.Tests;

public sealed class AssemblySmokeTests
{
    [Fact]
    public void OverlayAssemblyLoads() =>
        Assert.NotNull(typeof(GW2Citadel.StatisticsWindow).Assembly);
}
```

- [ ] **Step 2: Verify RED before source restoration**

Run: `C:\Users\Sarah\Documents\Codex\.dotnet9\dotnet.exe test tests\GW2Citadel.Tests\GW2Citadel.Tests.csproj --no-restore`

Expected: FAIL because `src/GW2Citadel/GW2Citadel.csproj` and the referenced `StatisticsWindow` source do not exist.

- [ ] **Step 3: Restore source without changing behavior**

Copy the decompiled source from `C:\Users\Sarah\Documents\Codex\2026-08-05\GW2Citadel-shutdown-fix\decompiled-v0.1.54.2` into `src/GW2Citadel`, replace embedded BAML startup with normal `App.xaml`, set `<TargetFramework>net9.0-windows</TargetFramework>`, and reference the repository's WebView2 assemblies with explicit `HintPath` values.

- [ ] **Step 4: Build and run the baseline test**

Run: `C:\Users\Sarah\Documents\Codex\.dotnet9\dotnet.exe test GW2Citadel.sln -c Release`

Expected: PASS with zero compiler errors and `AssemblySmokeTests.OverlayAssemblyLoads` passing.

- [ ] **Step 5: Commit the source baseline**

```powershell
git add GW2Citadel.sln src tests .gitignore
git commit -m "Restore maintainable GW2Citadel source baseline"
```

### Task 2: Centralize Actor Identity Resolution

**Files:**
- Create: `src/GW2Citadel/Statistics/ActorIdentity.cs`
- Create: `src/GW2Citadel/Statistics/ActorIdentityResolver.cs`
- Test: `tests/GW2Citadel.Tests/Statistics/ActorIdentityResolverTests.cs`

**Interfaces:**
- Produces: `ActorIdentity Resolve(AgentObservation observation)` and `void SetLocalTeam(uint team)`.
- `AgentObservation` fields: `ulong AgentId`, `ushort InstanceId`, `string? Name`, `uint Profession`, `uint Elite`, `uint Team`, `bool IsSelf`, `bool IsNpc`, `ushort MasterInstanceId`.
- `ActorIdentity` fields: `ulong AgentId`, `string DisplayName`, `string Profession`, `ActorKind Kind`, `bool IsFriendly`.

- [ ] **Step 1: Write failing classification tests**

```csharp
[Theory]
[InlineData("Area")]
[InlineData("0")]
[InlineData("")]
[InlineData("   ")]
public void HostilePlaceholderNamesBecomeEnemy(string name)
{
    var resolver = new ActorIdentityResolver();
    resolver.SetLocalTeam(1);
    var result = resolver.Resolve(AgentObservation.Player(20, name, team: 2));
    Assert.Equal("Enemy", result.DisplayName);
}

[Fact]
public void FriendlySuppliedNameIsPreserved()
{
    var resolver = new ActorIdentityResolver();
    resolver.SetLocalTeam(1);
    var result = resolver.Resolve(AgentObservation.Player(21, "Raven Aeirikson", team: 1));
    Assert.Equal("Raven Aeirikson", result.DisplayName);
    Assert.True(result.IsFriendly);
}
```

- [ ] **Step 2: Verify RED**

Run: `dotnet test tests\GW2Citadel.Tests --filter ActorIdentityResolverTests`

Expected: FAIL because `ActorIdentityResolver` is undefined.

- [ ] **Step 3: Implement the minimal resolver**

Normalize `null`, whitespace, `0`, and `Area` with `StringComparison.OrdinalIgnoreCase`. Apply classification in this order: self, friendly player, hostile player, owned pet/summon, WvW siege, ordinary NPC. Use `ProfessionCatalog.Display` only for player professions.

- [ ] **Step 4: Add late-team and pet ownership tests**

Test that setting the local team after early agent registration reclassifies fallback `Ally`/`Enemy` identities and that a pet master instance produces `NPC Pet/Summon - Ranger` without replacing a valid pet name.

- [ ] **Step 5: Run all identity tests**

Run: `dotnet test tests\GW2Citadel.Tests --filter ActorIdentityResolverTests`

Expected: PASS.

- [ ] **Step 6: Commit**

```powershell
git add src/GW2Citadel/Statistics tests/GW2Citadel.Tests/Statistics
git commit -m "Fix player enemy and pet identity resolution"
```

### Task 3: Separate WvW Siege from Ordinary NPCs

**Files:**
- Create: `src/GW2Citadel/Statistics/SiegeClassifier.cs`
- Test: `tests/GW2Citadel.Tests/Statistics/SiegeClassifierTests.cs`

**Interfaces:**
- Produces: `bool IsSiege(string? actorName)`.

- [ ] **Step 1: Write the failing table-driven test**

```csharp
[Theory]
[InlineData("Superior Arrow Cart")]
[InlineData("Guild Catapult")]
[InlineData("Omega Siege Golem")]
[InlineData("Burning Oil")]
public void KnownWvwWeaponsAreSiege(string name) =>
    Assert.True(SiegeClassifier.IsSiege(name));

[Theory]
[InlineData("Juvenile Rock Gazelle")]
[InlineData("Veteran Wolf")]
public void CreaturesAreNotSiege(string name) =>
    Assert.False(SiegeClassifier.IsSiege(name));
```

- [ ] **Step 2: Verify RED, implement the case-insensitive catalog, and verify GREEN**

Run before and after implementation: `dotnet test tests\GW2Citadel.Tests --filter SiegeClassifierTests`

Expected before: FAIL because `SiegeClassifier` is undefined. Expected after: PASS.

- [ ] **Step 3: Commit**

```powershell
git add src/GW2Citadel/Statistics/SiegeClassifier.cs tests/GW2Citadel.Tests/Statistics/SiegeClassifierTests.cs
git commit -m "Separate WvW siege from NPC creatures"
```

### Task 4: Track Provider-Supplied NPC Health

**Files:**
- Create: `src/GW2Citadel/Statistics/HealthState.cs`
- Create: `src/GW2Citadel/Statistics/HealthStateTracker.cs`
- Test: `tests/GW2Citadel.Tests/Statistics/HealthStateTrackerTests.cs`

**Interfaces:**
- Produces: `void SetMaximum(ulong agentId, long maximum)`, `void SetPercent(ulong agentId, double percent)`, and `HealthState Get(ulong agentId)`.
- `HealthState` exposes nullable `Maximum`, `Current`, `Lost`, and `Percent`; `HasCompleteData` is true only when maximum and percent are valid.

- [ ] **Step 1: Write failing health calculation tests**

```csharp
[Fact]
public void MaximumAndPercentProduceCurrentAndLostHealth()
{
    var tracker = new HealthStateTracker();
    tracker.SetMaximum(7, 100_000);
    tracker.SetPercent(7, 73.5);
    var health = tracker.Get(7);
    Assert.Equal(100_000, health.Maximum);
    Assert.Equal(73_500, health.Current);
    Assert.Equal(26_500, health.Lost);
    Assert.Equal(73.5, health.Percent);
}

[Fact]
public void MissingMaximumDoesNotEstimateHealth()
{
    var tracker = new HealthStateTracker();
    tracker.SetPercent(7, 50);
    Assert.False(tracker.Get(7).HasCompleteData);
}
```

- [ ] **Step 2: Verify RED, implement clamped calculations, and verify GREEN**

Clamp percent to 0 through 100, reject non-positive maxima, and use checked/rounded arithmetic. Run: `dotnet test tests\GW2Citadel.Tests --filter HealthStateTrackerTests`.

- [ ] **Step 3: Commit**

```powershell
git add src/GW2Citadel/Statistics/HealthState.cs src/GW2Citadel/Statistics/HealthStateTracker.cs tests/GW2Citadel.Tests/Statistics/HealthStateTrackerTests.cs
git commit -m "Track provider supplied NPC health"
```

### Task 5: Track Actors Attacking the Local Player

**Files:**
- Create: `src/GW2Citadel/Statistics/IncomingAttackTracker.cs`
- Test: `tests/GW2Citadel.Tests/Statistics/IncomingAttackTrackerTests.cs`

**Interfaces:**
- Produces: `void RecordDamage(ulong sourceId, ulong destinationId, int damage, DateTimeOffset occurredAt)`, `bool IsAttackingLocalPlayer(ulong sourceId, DateTimeOffset now)`, `void SetLocalPlayer(ulong agentId)`, and `void Reset()`.

- [ ] **Step 1: Write failing incoming/outgoing/timeout tests**

```csharp
[Fact]
public void IncomingDamageMarksSourceForFiveSeconds()
{
    var now = DateTimeOffset.Parse("2026-08-09T12:00:00Z");
    var tracker = new IncomingAttackTracker(TimeSpan.FromSeconds(5));
    tracker.SetLocalPlayer(10);
    tracker.RecordDamage(20, 10, 500, now);
    Assert.True(tracker.IsAttackingLocalPlayer(20, now.AddSeconds(4.9)));
    Assert.False(tracker.IsAttackingLocalPlayer(20, now.AddSeconds(5.1)));
}

[Fact]
public void OutgoingDamageDoesNotMarkTarget()
{
    var now = DateTimeOffset.Parse("2026-08-09T12:00:00Z");
    var tracker = new IncomingAttackTracker(TimeSpan.FromSeconds(5));
    tracker.SetLocalPlayer(10);
    tracker.RecordDamage(10, 20, 500, now);
    Assert.False(tracker.IsAttackingLocalPlayer(20, now));
}
```

- [ ] **Step 2: Verify RED, implement minimal event-direction tracking, and verify GREEN**

Ignore damage less than or equal to zero and reset all entries on encounter reset. Run: `dotnet test tests\GW2Citadel.Tests --filter IncomingAttackTrackerTests`.

- [ ] **Step 3: Commit**

```powershell
git add src/GW2Citadel/Statistics/IncomingAttackTracker.cs tests/GW2Citadel.Tests/Statistics/IncomingAttackTrackerTests.cs
git commit -m "Add attacking you combat indicator"
```

### Task 6: Integrate Typed State into StatisticsWindow

**Files:**
- Modify: `src/GW2Citadel/StatisticsWindow.cs`
- Modify: `src/GW2Citadel/CombatRow.cs`
- Modify: `src/GW2Citadel/NpcRow.cs`
- Test: `tests/GW2Citadel.Tests/Statistics/BridgeEventIntegrationTests.cs`

**Interfaces:**
- Consumes: `ActorIdentityResolver`, `SiegeClassifier`, `HealthStateTracker`, and `IncomingAttackTracker`.
- Produces: `CombatRow(Player, Profession, Target, AttackingYou, Damage, Dps)` and `NpcRow(Name, Target, Type, MaximumHp, CurrentHp, HpLost, HpPercent, DamageTaken)`.

- [ ] **Step 1: Add failing JSON integration fixtures**

Use literal bridge JSON fixtures for agent registration, team discovery, damage, max-health update, health-percentage update, pet master IDs, and siege damage. Assert `Area` never reaches a displayed row, friendly names match across combat/healing/boons, and siege is absent from `Npcs` while present in `Siege`.

- [ ] **Step 2: Verify RED**

Run: `dotnet test tests\GW2Citadel.Tests --filter BridgeEventIntegrationTests`

Expected: FAIL on old `Area` label and missing row properties.

- [ ] **Step 3: Route bridge events through the new state classes**

Recognize arcDPS max-health and health-percentage state-change values in one parser method. Keep unsupported state changes inert. Replace duplicated name fallback logic with the resolver and keep the encounter reset clearing every tracker.

- [ ] **Step 4: Update WPF columns and compact widths**

Add `Attacking You` after `Target`. Add health columns to NPC and Siege. Bind nullable health display through preformatted row strings so missing values render exactly `Unknown`.

- [ ] **Step 5: Run integration and full tests**

Run: `dotnet test GW2Citadel.sln -c Release`

Expected: all tests PASS.

- [ ] **Step 6: Build the Release client**

Run: `dotnet publish src\GW2Citadel\GW2Citadel.csproj -c Release -r win-x64 --self-contained false -o artifacts\client`

Expected: `artifacts\client\GW2Citadel.exe` and `GW2Citadel.dll` exist with no build errors.

- [ ] **Step 7: Commit**

```powershell
git add src/GW2Citadel tests/GW2Citadel.Tests
git commit -m "Integrate corrected identities health and siege statistics"
```
