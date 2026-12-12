using System.Buffers.Binary;
using System.Collections.Concurrent;
using System.IO.Pipes;
using System.Text;
using GW2Citadel.Core;
using GW2Citadel.Modules;
using GW2Citadel.Protocol;
using GW2Citadel.Statistics;
using GW2Citadel.Updates;
using Xunit;

namespace GW2Citadel.Tests.Core;

public sealed class OwnedProviderIntegrationTests
{
    private static readonly DateTimeOffset ReceivedAt = new(2026, 8, 11, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public void OwnedProviderPopulatesAllStatisticsViewsAndResetsTogether()
    {
        var provider = new OwnedStatisticsProvider();
        var player = Actor(10, "Semimira", profession: 4, team: 1, self: true);
        var npc = Actor(20, "Veteran Wolf");
        var siege = Actor(30, "Arrow Cart");

        provider.Apply(Event(NormalizedEventKind.Damage, 1_000, player, npc, amount: 100));
        provider.Apply(Event(NormalizedEventKind.Damage, 2_000, player, siege, amount: 50));
        provider.Apply(Event(NormalizedEventKind.Healing, 3_000, player, player, amount: 75));
        provider.Apply(Event(
            NormalizedEventKind.Boon, 4_000, player, player,
            skillName: "Quickness", duration: 1_000));

        OwnedStatisticsSnapshot snapshot = provider.CreateSnapshot();
        Assert.Single(snapshot.Combat);
        Assert.Single(snapshot.Healing);
        Assert.Single(snapshot.Boons);
        Assert.Single(snapshot.Npcs);
        Assert.Single(snapshot.Siege);
        Assert.Equal(4, snapshot.RealTime.Count);
        Assert.Single(new CombatModule().Render(snapshot));
        Assert.Single(new HealingModule().Render(snapshot));
        // The BOONS tab is live: this 1 s Quickness from a past timestamp has already run out.
        Assert.Empty(new BoonModule().Render(snapshot));

        provider.Reset(ReceivedAt.AddSeconds(5));

        snapshot = provider.CreateSnapshot();
        Assert.Empty(snapshot.Combat);
        Assert.Empty(snapshot.Healing);
        Assert.Empty(snapshot.Boons);
        Assert.Empty(snapshot.Npcs);
        Assert.Empty(snapshot.Siege);
        Assert.Empty(snapshot.RealTime);
        Assert.Null(snapshot.Encounter.StartedAt);
        Assert.Null(snapshot.Encounter.LastActivityAt);
    }

    [Fact]
    public async Task SessionConsumesCitadelCombatClientEventsAndOwnedReset()
    {
        string noncePath = WriteNonce();
        string pipeName = $"GW2Citadel.Combat.v2.integration.{Guid.NewGuid():N}";
        var provider = new OwnedStatisticsProvider();
        await using var client = new CitadelCombatClient(
            pipeName, noncePath, TimeSpan.FromMilliseconds(250));
        await using var session = new OwnedProviderSession(
            client, provider, TimeSpan.FromSeconds(30),
            () => CompatibleDecision(), ownsClient: false);
        var populated = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var perAgentExitPreserved = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var reset = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        int perAgentExitSent = 0;
        var connected = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var statuses = new ConcurrentQueue<OwnedProviderStatus>();
        provider.SnapshotChanged += snapshot =>
        {
            if (snapshot.Combat.Count == 1 && snapshot.Boons.Count == 1)
                populated.TrySetResult();
            if (Volatile.Read(ref perAgentExitSent) != 0 &&
                snapshot.Combat.Count == 1 && snapshot.Boons.Count == 1)
                perAgentExitPreserved.TrySetResult();
            if (snapshot.Combat.Count == 0 && snapshot.Boons.Count == 0 && snapshot.RealTime.Count == 0)
                reset.TrySetResult();
        };
        provider.StatusChanged += status =>
        {
            statuses.Enqueue(status);
            if (status == OwnedProviderStatus.Connected) connected.TrySetResult();
        };

        Task server = RunServerAsync(pipeName, async pipe =>
        {
            await ReadMessageAsync(pipe);
            await WriteEnvelopeAsync(pipe, CombatMessageKind.Hello, "integration-1.0"u8.ToArray(), 0);
            await WriteEnvelopeAsync(pipe, CombatMessageKind.CombatEvent,
                EventPayload(convertedKind: 1, amount: 100, skillName: "Strike"), 1);
            await WriteEnvelopeAsync(pipe, CombatMessageKind.CombatEvent,
                EventPayload(convertedKind: 2, duration: 1_000, skillName: "Quickness", targetSelf: true), 2);
            await populated.Task.WaitAsync(TimeSpan.FromSeconds(2));
            Volatile.Write(ref perAgentExitSent, 1);
            await WriteEnvelopeAsync(pipe, CombatMessageKind.CombatEvent,
                EventPayload(convertedKind: 3, contextKind: 2, stateChange: 2), 3);
            await perAgentExitPreserved.Task.WaitAsync(TimeSpan.FromSeconds(2));
            await WriteEnvelopeAsync(pipe, CombatMessageKind.Reset,
                EventPayload(convertedKind: 3, contextKind: 3, stateChange: 10), 4);
            await WriteEnvelopeAsync(pipe, CombatMessageKind.Closing, Array.Empty<byte>(), 5);
        });

        try
        {
            Assert.True(session.TryStart());
            await connected.Task.WaitAsync(TimeSpan.FromSeconds(2));
            Assert.Contains(OwnedProviderStatus.Connected, statuses);
            await reset.Task.WaitAsync(TimeSpan.FromSeconds(2));
            await server.WaitAsync(TimeSpan.FromSeconds(2));
        }
        finally
        {
            File.Delete(noncePath);
        }
    }

    [Theory]
    [InlineData(ComponentState.Pending)]
    [InlineData(ComponentState.Blocked)]
    public async Task PendingOrBlockedExtensionNeverConnectsCombatAndShowsExactStatus(ComponentState extensionState)
    {
        string noncePath = WriteNonce();
        string pipeName = $"GW2Citadel.Combat.v2.compatibility.{Guid.NewGuid():N}";
        var provider = new OwnedStatisticsProvider();
        await using var client = new CitadelCombatClient(
            pipeName, noncePath, TimeSpan.FromMilliseconds(100));
        CompatibilityDecision decision = CompatibleDecision() with
        {
            Extension = CompatibleDecision().Extension with
            {
                State = extensionState,
                Reason = "Compatibility evidence is unavailable.",
                CanRun = false
            }
        };
        await using var session = new OwnedProviderSession(
            client, provider, TimeSpan.FromMilliseconds(50), () => decision, ownsClient: false);
        await using var server = new NamedPipeServerStream(
            pipeName, PipeDirection.InOut, 1, PipeTransmissionMode.Message, PipeOptions.Asynchronous);

        try
        {
            Assert.False(session.TryStart());
            Assert.Equal(OwnedProviderStatus.CompatibilityPending, provider.Status);
            Assert.Equal("Compatibility pending", provider.StatusText);
            await Assert.ThrowsAsync<TimeoutException>(
                () => server.WaitForConnectionAsync().WaitAsync(TimeSpan.FromMilliseconds(250)));

            Assert.True(decision.MumbleLink.CanRun);
            Assert.True(decision.ApiCache.CanRun);
            Assert.NotNull(session.Statistics);
        }
        finally
        {
            File.Delete(noncePath);
        }
    }

    [Theory]
    [InlineData(ComponentState.Pending)]
    [InlineData(ComponentState.Blocked)]
    public async Task ConnectedSessionDisconnectsPromptlyWhenCompatibilityBecomesUnsafe(
        ComponentState unsafeState)
    {
        string noncePath = WriteNonce();
        string pipeName = $"GW2Citadel.Combat.v2.revocation.{Guid.NewGuid():N}";
        var provider = new OwnedStatisticsProvider();
        await using var client = new CitadelCombatClient(
            pipeName, noncePath, TimeSpan.FromMilliseconds(100));
        CompatibilityDecision compatible = CompatibleDecision();
        CompatibilityDecision current = compatible;
        await using var session = new OwnedProviderSession(
            client,
            provider,
            TimeSpan.FromMilliseconds(50),
            () => Volatile.Read(ref current),
            ownsClient: false,
            compatibilityPollInterval: TimeSpan.FromMilliseconds(10));
        var connected = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var compatibilityPending = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var serverDisconnected = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        provider.StatusChanged += status =>
        {
            if (status == OwnedProviderStatus.Connected) connected.TrySetResult();
            if (status == OwnedProviderStatus.CompatibilityPending) compatibilityPending.TrySetResult();
        };

        Task server = RunServerAsync(pipeName, async pipe =>
        {
            await ReadMessageAsync(pipe);
            await WriteEnvelopeAsync(pipe, CombatMessageKind.Hello, "integration-1.0"u8.ToArray(), 0);
            try
            {
                byte[] buffer = new byte[1];
                int read = await pipe.ReadAsync(buffer).AsTask().WaitAsync(TimeSpan.FromSeconds(2));
                if (read == 0) serverDisconnected.TrySetResult();
            }
            catch (IOException)
            {
                serverDisconnected.TrySetResult();
            }
        });

        try
        {
            Assert.True(session.TryStart());
            await connected.Task.WaitAsync(TimeSpan.FromSeconds(2));
            Volatile.Write(ref current, compatible with
            {
                Extension = compatible.Extension with
                {
                    State = unsafeState,
                    Reason = "Compatibility evidence was revoked.",
                    CanRun = false
                }
            });

            await compatibilityPending.Task.WaitAsync(TimeSpan.FromSeconds(2));
            await serverDisconnected.Task.WaitAsync(TimeSpan.FromSeconds(2));
            Assert.Equal("Compatibility pending", provider.StatusText);
            Assert.True(current.MumbleLink.CanRun);
            Assert.True(current.ApiCache.CanRun);
            await server.WaitAsync(TimeSpan.FromSeconds(2));
        }
        finally
        {
            File.Delete(noncePath);
        }
    }

    [Theory]
    [InlineData(CombatConnectionStatus.Connected, "Connected")]
    [InlineData(CombatConnectionStatus.Missing, "Waiting for GW2Citadel extension")]
    [InlineData(CombatConnectionStatus.Rejected, "Compatibility pending")]
    [InlineData(CombatConnectionStatus.ProtocolMismatch, "Protocol mismatch")]
    public void ConnectionOutcomesUseRequiredUserFacingStatuses(
        CombatConnectionStatus result,
        string expected)
    {
        Assert.Equal(expected, OwnedProviderSession.StatusTextFor(result));
    }

    private static NormalizedActor Actor(
        ulong id, string name, uint profession = 0, uint team = 0, bool self = false) =>
        new(id, name, profession, 0, team, self, (ushort)id, 0);

    private static NormalizedCombatEvent Event(
        NormalizedEventKind kind,
        long providerTime,
        NormalizedActor? actor,
        NormalizedActor? target = null,
        string skillName = "",
        long amount = 0,
        long duration = 0) =>
        new(kind, "GW2Citadel", ReceivedAt.AddMilliseconds(providerTime), providerTime,
            actor, target, 0, skillName, amount, duration);

    private static string WriteNonce()
    {
        string path = Path.Combine(Path.GetTempPath(), $"gw2citadel-{Guid.NewGuid():N}.nonce");
        File.WriteAllBytes(path, Enumerable.Range(0, 32).Select(value => (byte)value).ToArray());
        return path;
    }

    private static CompatibilityDecision CompatibleDecision()
    {
        var checkedAt = new DateTimeOffset(2026, 8, 11, 12, 0, 0, TimeSpan.Zero);
        ComponentDecision Compatible(string observed, string required) =>
            new(ComponentState.Compatible, "Verified compatibility evidence.", observed, required, checkedAt, CanRun: true);
        return new CompatibilityDecision(
            Compatible("170001", "170001"),
            Compatible("2026-08-11", "2026-08-11"),
            Compatible("0.2.5", "0.2.5"),
            Compatible("2", "2"),
            Compatible("1", "1"),
            Compatible("1", "1"),
            Compatible("1", "1"),
            Compatible("1", "1"));
    }

    private static async Task RunServerAsync(string pipeName, Func<NamedPipeServerStream, Task> session)
    {
        await using var pipe = new NamedPipeServerStream(
            pipeName, PipeDirection.InOut, 1, PipeTransmissionMode.Message, PipeOptions.Asynchronous);
        await pipe.WaitForConnectionAsync().WaitAsync(TimeSpan.FromSeconds(3));
        await session(pipe);
    }

    private static async Task<byte[]> ReadMessageAsync(PipeStream pipe)
    {
        using var result = new MemoryStream();
        byte[] chunk = new byte[4096];
        do
        {
            int read = await pipe.ReadAsync(chunk);
            if (read == 0) throw new IOException("Peer closed the pipe.");
            result.Write(chunk, 0, read);
        }
        while (!pipe.IsMessageComplete);
        return result.ToArray();
    }

    private static Task WriteEnvelopeAsync(
        PipeStream pipe,
        CombatMessageKind kind,
        byte[] payload,
        ulong sequence) =>
        WriteMessageAsync(pipe, CombatFrameCodec.Encode(new CombatEnvelope(2, sequence, kind, payload)));

    private static async Task WriteMessageAsync(PipeStream pipe, byte[] bytes)
    {
        await pipe.WriteAsync(bytes);
        await pipe.FlushAsync();
    }

    private static byte[] EventPayload(
        byte convertedKind,
        long amount = 0,
        long duration = 0,
        string skillName = "",
        byte contextKind = 0,
        byte stateChange = 0,
        bool targetSelf = false)
    {
        using var stream = new MemoryStream();
        using var writer = new BinaryWriter(stream, Encoding.UTF8, leaveOpen: true);
        writer.Write((byte)2);
        writer.Write(convertedKind);
        writer.Write(contextKind);
        writer.Write((byte)0);
        writer.Write(stateChange);
        writer.Write((ulong)42);
        writer.Write((ulong)0);
        writer.Write((uint)1234);
        writer.Write(amount);
        writer.Write(duration);
        writer.Write((uint)0);
        writer.Write((ulong)2);
        writer.Write((ulong)1);
        WriteActor(writer, 11, "Semimira", profession: 4, team: 1, self: true);
        if (targetSelf) WriteActor(writer, 11, "Semimira", profession: 4, team: 1, self: true);
        else WriteActor(writer, 21, "Veteran Wolf");
        WriteString(writer, skillName);
        return stream.ToArray();
    }

    private static void WriteActor(
        BinaryWriter writer,
        ulong id,
        string name,
        uint profession = 0,
        ushort team = 0,
        bool self = false)
    {
        writer.Write(id);
        writer.Write((ulong)0);
        writer.Write(profession);
        writer.Write((uint)0);
        writer.Write(team);
        writer.Write((ushort)1);
        writer.Write((ushort)id);
        writer.Write((ushort)0);
        writer.Write((byte)(self ? 1 : 0));
        WriteString(writer, name);
        WriteString(writer, "");
    }

    private static void WriteString(BinaryWriter writer, string value)
    {
        byte[] bytes = Encoding.UTF8.GetBytes(value);
        writer.Write((ushort)bytes.Length);
        writer.Write(bytes);
    }
}

