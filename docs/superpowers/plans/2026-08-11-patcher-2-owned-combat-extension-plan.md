# Patcher 2 Owned Combat Extension Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Replace four required third-party provider DLLs with one original `arcdps_gw2citadel.dll`, connect it safely to `GW2Citadel.exe`, and add a fail-closed self-updater that keeps owned files current after GW2 build changes.

**Architecture:** A small x64 native arcDPS extension receives documented extension callbacks, converts them into a bounded versioned binary protocol, and serves them over a per-user named pipe. The existing .NET 9 WPF companion validates and normalizes that stream, while Patcher 2 stages signed owned releases transactionally and manages official arcDPS as a separately confirmed provider.

**Tech Stack:** C++20/MSVC x64, CMake, .NET 9 WPF/C# 12, named pipes, System.Text.Json, PowerShell 5.1, Pester, xUnit.

## Global Constraints

- `d3d11.dll` remains the unmodified official arcDPS loader and is never published as a GW2Citadel asset.
- The owned extension consumes only documented arcDPS extension callbacks; no memory scanning, private hooks, input automation, packet modification, or ArenaNet binary patching.
- Required installed providers are exactly `Official arcDPS` and `GW2Citadel Extension`.
- Never replace add-on files while Guild Wars 2, GW2Citadel, or a relevant launcher/child process is active.
- Owned updates require fixed-origin HTTPS, a valid manifest signature, exact SHA-256, exact size, and a compatible GW2 build decision.
- Official arcDPS replacement always requires visible user confirmation.
- Unknown GW2 builds pause combat and preserve safe map, API, MumbleLink, settings, and saved-report features.
- Every failed migration or install restores the complete prior layout.
- Secrets and private player data are excluded from diagnostic exports by default.

---

### Task 1: Versioned Combat Transport Contract

**Files:**
- Create: `src/GW2Citadel.Protocol/GW2Citadel.Protocol.csproj`
- Create: `src/GW2Citadel.Protocol/CombatEnvelope.cs`
- Create: `src/GW2Citadel.Protocol/CombatFrameCodec.cs`
- Create: `tests/GW2Citadel.Tests/Protocol/CombatFrameCodecTests.cs`
- Modify: `GW2Citadel.sln`
- Modify: `tests/GW2Citadel.Tests/GW2Citadel.Tests.csproj`

**Interfaces:**
- Produces: `CombatEnvelope(byte ProtocolVersion, ulong Sequence, CombatMessageKind Kind, ReadOnlyMemory<byte> Payload)`.
- Produces: `CombatFrameCodec.Encode(CombatEnvelope) : byte[]` and `TryDecode(ReadOnlySpan<byte>, out CombatEnvelope, out string) : bool`.
- Wire limit: 65,536 bytes total, little-endian header, magic `GWC2`, protocol version `2`.

- [ ] **Step 1: Write failing codec tests**

```csharp
[Fact]
public void RejectsOversizedAndWrongMagicFrames()
{
    Assert.False(CombatFrameCodec.TryDecode(new byte[70_000], out _, out var oversized));
    Assert.Equal("frame exceeds 65536 bytes", oversized);
    Assert.False(CombatFrameCodec.TryDecode("BAD!"u8, out _, out var magic));
    Assert.Equal("invalid frame magic", magic);
}

[Fact]
public void RoundTripsVersionTwoEnvelope()
{
    var input = new CombatEnvelope(2, 42, CombatMessageKind.CombatEvent, new byte[] { 1, 2, 3 });
    Assert.True(CombatFrameCodec.TryDecode(CombatFrameCodec.Encode(input), out var output, out _));
    Assert.Equal(input.ProtocolVersion, output.ProtocolVersion);
    Assert.Equal(input.Sequence, output.Sequence);
    Assert.Equal(input.Kind, output.Kind);
    Assert.Equal(input.Payload.ToArray(), output.Payload.ToArray());
}
```

- [ ] **Step 2: Run the focused tests and verify failure**

Run: `dotnet test tests/GW2Citadel.Tests/GW2Citadel.Tests.csproj --filter CombatFrameCodecTests`
Expected: FAIL because `GW2Citadel.Protocol` and codec types do not exist.

- [ ] **Step 3: Implement the bounded contract**

```csharp
public enum CombatMessageKind : byte { Hello = 1, Agent = 2, CombatEvent = 3, Reset = 4, Closing = 5 }
public sealed record CombatEnvelope(byte ProtocolVersion, ulong Sequence, CombatMessageKind Kind, ReadOnlyMemory<byte> Payload);

public static class CombatFrameCodec
{
    public const int MaximumFrameBytes = 65_536;
    private const int HeaderBytes = 18;

    public static byte[] Encode(CombatEnvelope value)
    {
        int length = checked(HeaderBytes + value.Payload.Length);
        if (length > MaximumFrameBytes) throw new ArgumentOutOfRangeException(nameof(value));
        byte[] frame = new byte[length];
        "GWC2"u8.CopyTo(frame);
        frame[4] = value.ProtocolVersion;
        frame[5] = (byte)value.Kind;
        BinaryPrimitives.WriteUInt64LittleEndian(frame.AsSpan(6, 8), value.Sequence);
        BinaryPrimitives.WriteUInt32LittleEndian(frame.AsSpan(14, 4), (uint)value.Payload.Length);
        value.Payload.Span.CopyTo(frame.AsSpan(HeaderBytes));
        return frame;
    }

    public static bool TryDecode(ReadOnlySpan<byte> frame, out CombatEnvelope value, out string reason)
    {
        value = new(0, 0, 0, ReadOnlyMemory<byte>.Empty);
        reason = "";
        if (frame.Length > MaximumFrameBytes) { reason = "frame exceeds 65536 bytes"; return false; }
        if (frame.Length < 4 || !frame[..4].SequenceEqual("GWC2"u8)) { reason = "invalid frame magic"; return false; }
        if (frame.Length < HeaderBytes) { reason = "truncated frame header"; return false; }
        var kind = (CombatMessageKind)frame[5];
        if (!Enum.IsDefined(kind)) { reason = "unknown message kind"; return false; }
        uint payloadLength = BinaryPrimitives.ReadUInt32LittleEndian(frame.Slice(14, 4));
        if (payloadLength != frame.Length - HeaderBytes) { reason = "payload length mismatch"; return false; }
        value = new(frame[4], BinaryPrimitives.ReadUInt64LittleEndian(frame.Slice(6, 8)), kind,
            frame[HeaderBytes..].ToArray());
        return true;
    }
}
```

- [ ] **Step 4: Run codec tests and the existing suite**

Run: `dotnet test tests/GW2Citadel.Tests/GW2Citadel.Tests.csproj`
Expected: all tests PASS.

- [ ] **Step 5: Commit the protocol contract**

```powershell
git add GW2Citadel.sln src/GW2Citadel.Protocol tests/GW2Citadel.Tests
git commit -m "Add bounded combat transport protocol"
```

### Task 2: Original Native arcDPS Extension Shell

**Files:**
- Create: `src/GW2Citadel.ArcExtension/CMakeLists.txt`
- Create: `src/GW2Citadel.ArcExtension/include/arcdps_extension.h`
- Create: `src/GW2Citadel.ArcExtension/include/citadel_event.h`
- Create: `src/GW2Citadel.ArcExtension/src/extension.cpp`
- Create: `src/GW2Citadel.ArcExtension/tests/extension_lifecycle_tests.cpp`
- Create: `scripts/Build-ArcExtension.ps1`
- Modify: `THIRD_PARTY_NOTICES.md`

**Interfaces:**
- Consumes: documented arcDPS `get_init_addr` / `get_release_addr` extension ABI pinned in `arcdps_extension.h` with source URL and retrieval date.
- Produces: x64 `arcdps_gw2citadel.dll` exporting only the documented lifecycle entry points.
- Produces: `CitadelEventSink::Start()`, `Stop()`, `AcceptCombat(const cbtevent&)`, and `AcceptAgent(const ag*, const char*)`.

- [ ] **Step 1: Add a failing lifecycle harness**

```cpp
TEST(ExtensionLifecycle, StopIsIdempotentAndRejectsPostStopEvents) {
    CitadelEventSink sink;
    ASSERT_TRUE(sink.Start());
    sink.Stop();
    sink.Stop();
    EXPECT_FALSE(sink.AcceptCombat(FakeCombatEvent()));
    EXPECT_EQ(0u, sink.PendingCount());
}
```

- [ ] **Step 2: Configure and verify the native test fails**

Run: `powershell -File scripts/Build-ArcExtension.ps1 -TestOnly`
Expected: FAIL because the native project and event sink are not implemented.

- [ ] **Step 3: Implement minimal documented lifecycle exports**

```cpp
extern "C" __declspec(dllexport) void* get_init_addr(char* arc_version, void* imgui, void* malloc_fn, void* free_fn);
extern "C" __declspec(dllexport) void* get_release_addr();

bool CitadelEventSink::AcceptCombat(const cbtevent& event) noexcept {
    if (!running_.load(std::memory_order_acquire)) return false;
    return queue_.try_push(ToCitadelEvent(event));
}
```

The callback path performs no allocation through the CRT, does not throw across the ABI, and drops excess events using an atomic counter instead of blocking the game thread.

- [ ] **Step 4: Build x64 Release and run lifecycle tests**

Run: `powershell -File scripts/Build-ArcExtension.ps1 -Configuration Release`
Expected: native tests PASS and output PE machine is AMD64.

- [ ] **Step 5: Commit the native shell**

```powershell
git add src/GW2Citadel.ArcExtension scripts/Build-ArcExtension.ps1 THIRD_PARTY_NOTICES.md
git commit -m "Add original arcDPS extension lifecycle"
```

### Task 3: Native Event Conversion and Shared Encounter Semantics

**Files:**
- Create: `src/GW2Citadel.ArcExtension/src/event_converter.cpp`
- Create: `src/GW2Citadel.ArcExtension/include/event_converter.h`
- Create: `src/GW2Citadel.ArcExtension/tests/event_converter_tests.cpp`
- Modify: `src/GW2Citadel/Statistics/NormalizedCombatEvent.cs`
- Modify: `src/GW2Citadel/Statistics/EncounterState.cs`
- Modify: `tests/GW2Citadel.Tests/Statistics/EncounterStateTests.cs`

**Interfaces:**
- Produces: stable agent/combat payloads containing source, target, skill, amount, duration, state change, profession, elite, team, instance, master instance, and provider time.
- Consumes: existing `NormalizedCombatEvent` and one shared `EncounterState.Reset` path.

- [ ] **Step 1: Add failing conversion and aggregation cases**

```cpp
TEST(EventConverter, PreservesHealingAndBoonRecipient) {
    auto healing = Convert(FakeHealing(1001, 2002, 895, 3456));
    EXPECT_EQ(1001u, healing.source_agent);
    EXPECT_EQ(2002u, healing.target_agent);
    EXPECT_EQ(3456, healing.amount);
}
```

```csharp
[Fact]
public void OneResetClearsCombatHealingAndBoons()
{
    var state = EncounterFixture.WithDamageHealingAndBoon();
    state.Reset(DateTimeOffset.UtcNow);
    var snapshot = state.CreateSnapshot();
    Assert.Empty(snapshot.Combat);
    Assert.Empty(snapshot.Healing);
    Assert.Empty(snapshot.Boons);
}
```

- [ ] **Step 2: Run native and managed focused tests to verify failure**

Run: `powershell -File scripts/Build-ArcExtension.ps1 -TestOnly`
Run: `dotnet test tests/GW2Citadel.Tests/GW2Citadel.Tests.csproj --filter EncounterStateTests`
Expected: new conversion cases FAIL before implementation.

- [ ] **Step 3: Implement explicit event mapping**

```cpp
switch (event.is_statechange) {
case CBTS_NONE: return ConvertCombat(event, source, target, skill_name);
case CBTS_ENTERCOMBAT: return MakeContext(ContextKind::EnterCombat, event);
case CBTS_EXITCOMBAT: return MakeContext(ContextKind::ExitCombat, event);
default: return std::nullopt;
}
```

Map healing or barrier only when the documented callback marks it; never infer healing from skill IDs alone. Preserve raw team/agent evidence for the managed identity resolver.

- [ ] **Step 4: Run all native and managed statistics tests**

Run: `powershell -File scripts/Build-ArcExtension.ps1 -Configuration Release`
Run: `dotnet test tests/GW2Citadel.Tests/GW2Citadel.Tests.csproj --filter "FullyQualifiedName~Statistics"`
Expected: PASS.

- [ ] **Step 5: Commit event conversion**

```powershell
git add src/GW2Citadel.ArcExtension src/GW2Citadel/Statistics tests/GW2Citadel.Tests/Statistics
git commit -m "Normalize Citadel combat healing and boon events"
```

### Task 4: Secure Per-User Pipe Server and Companion Client

**Files:**
- Create: `src/GW2Citadel.ArcExtension/src/pipe_server.cpp`
- Create: `src/GW2Citadel.ArcExtension/include/pipe_server.h`
- Create: `src/GW2Citadel.ArcExtension/tests/pipe_server_tests.cpp`
- Create: `src/GW2Citadel/GW2Citadel.Core/CitadelCombatClient.cs`
- Create: `tests/GW2Citadel.Tests/Core/CitadelCombatClientTests.cs`
- Modify: `src/GW2Citadel/GW2Citadel.Core/ArcBridgeClient.cs`

**Interfaces:**
- Produces pipe name: `GW2Citadel.Combat.v2.<WindowsSessionId>`.
- Produces handshake: client sends protocol `2` and a 32-byte startup nonce read from a user-only file; server replies with protocol and extension version.
- Produces client events: `ConnectionChanged(bool,string)` and `EventReceived(NormalizedCombatEvent)`.

- [ ] **Step 1: Add failing pipe security/lifecycle tests**

```csharp
[Fact]
public async Task RejectsWrongProtocolAndOversizedFrames()
{
    await using var server = new FakeCitadelPipeServer(protocol: 3);
    using var client = new CitadelCombatClient(server.PipeName, server.NoncePath);
    var result = await client.ConnectOnceAsync(CancellationToken.None);
    Assert.Equal(CombatConnectionStatus.ProtocolMismatch, result.Status);
}
```

- [ ] **Step 2: Run focused client and native server tests to verify failure**

Run: `dotnet test tests/GW2Citadel.Tests/GW2Citadel.Tests.csproj --filter CitadelCombatClientTests`
Run: `powershell -File scripts/Build-ArcExtension.ps1 -TestOnly`
Expected: FAIL because the server/client do not exist.

- [ ] **Step 3: Implement user-scoped transport and bounded shutdown**

```csharp
public sealed class CitadelCombatClient : IAsyncDisposable
{
    public event Action<bool, string>? ConnectionChanged;
    public event Action<NormalizedCombatEvent>? EventReceived;
    public Task<CombatConnectResult> ConnectOnceAsync(CancellationToken token);
    public ValueTask DisposeAsync();
}
```

Create the pipe with an ACL restricted to the current Windows user and SYSTEM. The server owns its worker, closes the pipe before joining, and guarantees no callback after `Stop()` returns. Retain `ArcBridgeClient` only as a migration diagnostic; remove it from normal startup in Task 5.

- [ ] **Step 4: Run real named-pipe lifecycle tests**

Run: `dotnet test tests/GW2Citadel.Tests/GW2Citadel.Tests.csproj --filter "CitadelCombatClientTests|ArcBridgeClientLifecycleTests"`
Expected: missing, rejected, healthy, disconnect, cancellation, and normal-close cases PASS.

- [ ] **Step 5: Commit owned transport**

```powershell
git add src/GW2Citadel.ArcExtension src/GW2Citadel/GW2Citadel.Core tests/GW2Citadel.Tests/Core
git commit -m "Connect companion to owned combat extension"
```

### Task 5: Switch the WPF Statistics Pipeline to the Owned Provider

**Files:**
- Modify: `src/GW2Citadel/GW2Citadel/App.cs`
- Modify: `src/GW2Citadel/GW2Citadel/StatisticsWindow.cs`
- Modify: `src/GW2Citadel/GW2Citadel.Modules/CombatModule.cs`
- Modify: `src/GW2Citadel/GW2Citadel.Modules/HealingModule.cs`
- Modify: `src/GW2Citadel/GW2Citadel.Modules/BoonModule.cs`
- Create: `tests/GW2Citadel.Tests/Core/OwnedProviderIntegrationTests.cs`

**Interfaces:**
- Consumes: `CitadelCombatClient.EventReceived`.
- Produces: a single `EncounterState` feeding combat, healing, boons, NPC, siege, and real-time views.
- Produces statuses: `Connected`, `Waiting for GW2Citadel extension`, `Compatibility pending`, and `Protocol mismatch`.

- [ ] **Step 1: Add a failing end-to-end fixture**

```csharp
[Fact]
public async Task OwnedProviderPopulatesAllStatisticsViewsAndResetsTogether()
{
    var harness = await OwnedProviderHarness.StartAsync();
    await harness.SendAsync(CombatFixtures.DamageHealingAndBoon);
    Assert.Single(harness.Snapshot.Combat);
    Assert.Single(harness.Snapshot.Healing);
    Assert.Single(harness.Snapshot.Boons);
    harness.Reset();
    Assert.Equal(EncounterSnapshot.Empty, harness.Snapshot);
}
```

- [ ] **Step 2: Run integration test and verify failure**

Run: `dotnet test tests/GW2Citadel.Tests/GW2Citadel.Tests.csproj --filter OwnedProviderIntegrationTests`
Expected: FAIL because application startup still selects the old bridge/provider clients.

- [ ] **Step 3: Wire the owned provider into one encounter state**

```csharp
combatClient.EventReceived += record => dispatcher.Invoke(() =>
{
    encounter.Apply(record);
    statisticsWindow.Render(encounter.CreateSnapshot());
});
```

Remove required startup use of `HealingProviderClient` and `ArcBridgeClient`. Keep old-provider detection only for the migration screen.

- [ ] **Step 4: Run module and full managed tests**

Run: `dotnet test tests/GW2Citadel.Tests/GW2Citadel.Tests.csproj`
Expected: all managed tests PASS.

- [ ] **Step 5: Commit the provider switch**

```powershell
git add src/GW2Citadel tests/GW2Citadel.Tests/Core
git commit -m "Use GW2Citadel owned statistics provider"
```

### Task 6: Patcher 2 Compatibility Decisions and Owned Manifest

**Files:**
- Create: `src/GW2Citadel/Updates/CompatibilityDecision.cs`
- Create: `src/GW2Citadel/Updates/CompatibilityStore.cs`
- Create: `tests/GW2Citadel.Tests/Updates/CompatibilityStoreTests.cs`
- Modify: `src/GW2Citadel/Updates/UpdateCoordinator.cs`
- Modify: `GW2Citadel-Self-Repair.ps1`
- Modify: `tests/Packaging/VisibleMarkerPackage.Tests.ps1`
- Create: `artifacts/manifests/GW2Citadel-patcher2-preview.json`

**Interfaces:**
- Produces states per component: `Compatible`, `Pending`, `Blocked` with `Reason`, `ObservedVersion`, `RequiredVersion`, and `CheckedAt`.
- Produces exact components: GW2 build, official arcDPS, owned extension, companion protocol, MumbleLink parser, API/cache schema, recognition data, report schema.
- Preserves staged provider entries across later 20-minute checks.

- [ ] **Step 1: Add failing compatibility and staged-plan tests**

```csharp
[Fact]
public void UnknownGw2BuildPausesCombatButLeavesSafeFeaturesAvailable()
{
    var result = CompatibilityDecision.ForUnknownBuild(170001);
    Assert.Equal(ComponentState.Pending, result.Extension.State);
    Assert.True(result.MumbleLink.CanRun);
    Assert.True(result.ApiCache.CanRun);
}
```

```powershell
It 'does not erase a staged provider plan on a later empty check' {
    $second.pending.providers.Count | Should -Be 2
}
```

- [ ] **Step 2: Run update tests and verify failure**

Run: `dotnet test tests/GW2Citadel.Tests/GW2Citadel.Tests.csproj --filter "CompatibilityStoreTests|UpdateCoordinatorTests"`
Run: `Invoke-Pester tests/Packaging/VisibleMarkerPackage.Tests.ps1`
Expected: new cases FAIL.

- [ ] **Step 3: Implement fail-closed decisions and owned package entries**

```csharp
public sealed record ComponentDecision(
    ComponentState State, string Reason, string ObservedVersion,
    string RequiredVersion, DateTimeOffset CheckedAt, bool CanRun);
```

Manifest entries for `GW2Citadel.exe` and `arcdps_gw2citadel.dll` require fixed GitHub release origin, signed manifest, SHA-256, size, target path, and compatible GW2 build range. Keep official arcDPS outside the owned-assets list.

- [ ] **Step 4: Run updater, packaging, and PowerShell parse tests**

Run: `dotnet test tests/GW2Citadel.Tests/GW2Citadel.Tests.csproj --filter "FullyQualifiedName~Updates"`
Run: `Invoke-Pester tests/Packaging/VisibleMarkerPackage.Tests.ps1`
Run: `[scriptblock]::Create((Get-Content -Raw GW2Citadel-Self-Repair.ps1)) | Out-Null`
Expected: PASS.

- [ ] **Step 5: Commit compatibility gating**

```powershell
git add src/GW2Citadel/Updates tests/GW2Citadel.Tests/Updates GW2Citadel-Self-Repair.ps1 tests/Packaging artifacts/manifests
git commit -m "Add Patcher 2 compatibility gate"
```

### Task 7: Transactional Simplify-Installation Migration

**Files:**
- Create: `src/GW2Citadel/Updates/AddonMigrationPlan.cs`
- Create: `tests/GW2Citadel.Tests/Updates/AddonMigrationPlanTests.cs`
- Modify: `src/GW2Citadel/GW2Citadel/SetupWindow.cs`
- Modify: `GW2Citadel-Self-Repair.ps1`
- Modify: `tests/Packaging/VisibleMarkerPackage.Tests.ps1`

**Interfaces:**
- Detects old providers by exact filenames and hashes, never by wildcard deletion.
- Produces a preview with `Backup`, `Install`, `Validate`, `Disable`, and `Rollback` operations.
- Migration root: `%LOCALAPPDATA%\GW2Citadel\Updater\migrations\<UTC timestamp>`.

- [ ] **Step 1: Add failing plan and rollback tests**

```csharp
[Fact]
public void PlanBacksUpExactLegacyFilesAndNeverTouchesD3d11()
{
    var plan = AddonMigrationPlan.Create(Fixture.LegacyAddonDirectory);
    Assert.DoesNotContain(plan.Operations, x => x.Source.EndsWith("d3d11.dll"));
    Assert.Equal(4, plan.Operations.Count(x => x.Kind == MigrationOperationKind.Backup));
}
```

```powershell
It 'restores all legacy files when extension validation fails' {
    Invoke-Patcher2Migration -SimulateValidationFailure
    (Get-FileHash $legacyBridge).Hash | Should -Be $originalBridgeHash
}
```

- [ ] **Step 2: Run migration tests and verify failure**

Run: `dotnet test tests/GW2Citadel.Tests/GW2Citadel.Tests.csproj --filter AddonMigrationPlanTests`
Run: `Invoke-Pester tests/Packaging/VisibleMarkerPackage.Tests.ps1 -Tag Migration`
Expected: FAIL.

- [ ] **Step 3: Implement previewed transactional migration**

```csharp
public static readonly string[] SupersededProviders =
{
    "arcdps_bridge.dll", "arcdps_healing_stats.dll",
    "d3d9_arcdps_table.dll", "arcdps_unofficial_extras.dll"
};
```

PowerShell writes the durable journal before each same-volume atomic move, waits for the verified process gate, validates extension architecture/protocol, and only then moves legacy providers out of the active directory. No provider is deleted.

- [ ] **Step 4: Run migration, process-race, and recovery tests**

Run: `Invoke-Pester tests/Packaging/VisibleMarkerPackage.Tests.ps1`
Expected: successful migration, simulated interruption recovery, locked-file refusal, validation rollback, and exact-target tests PASS.

- [ ] **Step 5: Commit safe migration**

```powershell
git add src/GW2Citadel/Updates src/GW2Citadel/GW2Citadel/SetupWindow.cs tests GW2Citadel-Self-Repair.ps1
git commit -m "Add transactional addon simplification migration"
```

### Task 8: Update Notifications and Official arcDPS Confirmation

**Files:**
- Create: `src/GW2Citadel/Updates/UpdateNotification.cs`
- Create: `src/GW2Citadel/GW2Citadel/UpdateStatusWindow.cs`
- Create: `tests/GW2Citadel.Tests/Updates/UpdateNotificationTests.cs`
- Modify: `src/GW2Citadel/GW2Citadel/OverlayWindow.cs`
- Modify: `src/GW2Citadel/GW2Citadel/SetupWindow.cs`

**Interfaces:**
- Produces notifications: `UpdateDetected`, `Verified`, `WaitingForGameExit`, `CompatibilityPending`, `Installed`, `RolledBack`, `ActionRequired`.
- Produces explicit `Install verified arcDPS update` action; no silent official-provider replacement.

- [ ] **Step 1: Add failing notification-policy tests**

```csharp
[Fact]
public void OfficialArcDpsUpdateAlwaysRequiresConfirmation()
{
    var notice = UpdateNotification.ForOfficialArcDps("20260811");
    Assert.True(notice.RequiresConfirmation);
    Assert.Equal("Install verified arcDPS update", notice.ActionLabel);
}
```

- [ ] **Step 2: Run focused tests and verify failure**

Run: `dotnet test tests/GW2Citadel.Tests/GW2Citadel.Tests.csproj --filter UpdateNotificationTests`
Expected: FAIL.

- [ ] **Step 3: Implement accessible, non-blocking status UI**

```csharp
public sealed record UpdateNotification(
    UpdateNotificationKind Kind, string Title, string Message,
    bool RequiresConfirmation = false, string ActionLabel = "");
```

Show `GW2 update detected - combat temporarily paused; maps and API remain available.` for unknown builds. Never obscure the map with the information panel; place persistent status beneath it and use a dismissible toast for transitions.

- [ ] **Step 4: Run notification and WPF assembly smoke tests**

Run: `dotnet test tests/GW2Citadel.Tests/GW2Citadel.Tests.csproj --filter "UpdateNotificationTests|AssemblySmokeTests"`
Expected: PASS.

- [ ] **Step 5: Commit update UI**

```powershell
git add src/GW2Citadel/Updates src/GW2Citadel/GW2Citadel tests/GW2Citadel.Tests/Updates
git commit -m "Show safe Patcher 2 update states"
```

### Task 9: Package, Extract, and Release-Gate the Two-Provider Preview

**Files:**
- Create: `scripts/Build-Patcher2Preview.ps1`
- Create: `tests/Packaging/Patcher2Package.Tests.ps1`
- Create: `docs/testing/patcher2-owned-extension-checklist.md`
- Modify: `README.md`
- Modify: `SECURITY.txt`
- Modify: `THIRD_PARTY_NOTICES.md`
- Modify: `src/GW2Citadel/GW2Citadel.csproj`
- Modify: `RELEASE_NOTES.txt`

**Interfaces:**
- Produces a preview ZIP containing the companion, owned extension, updater, trust material, documentation, and no third-party provider DLL.
- Produces SHA-256 inventory and signed manifest for owned files.

- [ ] **Step 1: Add failing package-content tests**

```powershell
It 'contains the owned extension and no borrowed provider DLLs' {
    $files | Should -Contain 'arcdps_gw2citadel.dll'
    $files | Should -Not -Contain 'd3d11.dll'
    $files | Should -Not -Contain 'arcdps_bridge.dll'
    $files | Should -Not -Contain 'arcdps_healing_stats.dll'
    $files | Should -Not -Contain 'd3d9_arcdps_table.dll'
    $files | Should -Not -Contain 'arcdps_unofficial_extras.dll'
}
```

- [ ] **Step 2: Run package tests and verify failure**

Run: `Invoke-Pester tests/Packaging/Patcher2Package.Tests.ps1`
Expected: FAIL because the package builder does not exist.

- [ ] **Step 3: Implement reproducible preview packaging**

```powershell
$ownedFiles = @(
    'GW2Citadel.exe', 'GW2Citadel.dll', 'GW2Citadel.deps.json',
    'GW2Citadel.runtimeconfig.json', 'arcdps_gw2citadel.dll',
    'GW2Citadel-Self-Repair.ps1', 'trust\patcher2-signing-public.cer'
)
```

Build x64 Release, copy only the explicit allowlist, generate SHA-256 inventory, sign the owned manifest, extract into a clean temporary directory, and run startup/normal-close smoke validation.

- [ ] **Step 4: Run complete verification**

Run: `dotnet test tests/GW2Citadel.Tests/GW2Citadel.Tests.csproj -c Release`
Run: `powershell -File scripts/Build-ArcExtension.ps1 -Configuration Release`
Run: `Invoke-Pester tests/Packaging/*.Tests.ps1`
Run: `powershell -File scripts/Build-Patcher2Preview.ps1 -VerifyExtracted`
Expected: all managed/native/Pester tests PASS; extracted startup and normal close return exit code 0; ZIP contains no third-party binaries.

- [ ] **Step 5: Perform and record manual live gates**

Follow `docs/testing/patcher2-owned-extension-checklist.md` and record each as PASS, FAIL, or NOT TESTED: clean install, legacy migration, GW2 startup, combat/healing/boon event reception, minimize/restore, map change, normal GW2 exit, incompatible-build simulation, waiting-for-exit update, rollback, and diagnostics redaction. A NOT TESTED live gate blocks a final release but may be disclosed in a preview.

- [ ] **Step 6: Commit the preview package work**

```powershell
git add scripts tests/Packaging docs/testing README.md SECURITY.txt THIRD_PARTY_NOTICES.md src/GW2Citadel/GW2Citadel.csproj RELEASE_NOTES.txt
git commit -m "Package Patcher 2 owned extension preview"
```

## Self-Review Results

- Spec coverage: installed components, original ownership, callback boundary, combat semantics, signed updates, explicit arcDPS confirmation, unknown-build behavior, migration, rollback, notifications, resource limits, diagnostics, and release gates are each assigned to a task.
- Placeholder scan: every code step names concrete behavior and every deferred action is assigned to a numbered task.
- Type consistency: protocol version `2`, pipe name, message kinds, compatibility states, migration filenames, and update-notification names are consistent across tasks.
