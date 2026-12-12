using System.Buffers.Binary;
using System.Collections.Concurrent;
using System.IO.Pipes;
using System.Runtime.CompilerServices;
using System.Text;
using GW2Citadel.Core;
using GW2Citadel.Protocol;
using GW2Citadel.Statistics;
using Xunit;

namespace GW2Citadel.Tests.Core;

public sealed class CitadelCombatClientTests
{
    private static readonly ConditionalWeakTable<PipeStream, SequenceState> ServerSequences = new();
    [Fact]
    public async Task MissingPipeReturnsMissingAndCancellationReturnsCancelled()
    {
        string noncePath = WriteNonce();
        await using var client = new CitadelCombatClient(UniquePipeName(), noncePath, TimeSpan.FromMilliseconds(100));
        var unavailable = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        client.ConnectionChanged += (connected, message) =>
        {
            if (!connected) unavailable.TrySetResult(message);
        };
        try
        {
            Assert.Equal(CombatConnectionStatus.Missing, (await client.ConnectOnceAsync(CancellationToken.None)).Status);
            Assert.Equal("Waiting for GW2Citadel combat extension", await unavailable.Task.WaitAsync(TimeSpan.FromSeconds(1)));

            using var cancelled = new CancellationTokenSource();
            cancelled.Cancel();
            Assert.Equal(CombatConnectionStatus.Cancelled, (await client.ConnectOnceAsync(cancelled.Token)).Status);
        }
        finally
        {
            File.Delete(noncePath);
        }
    }

    [Fact]
    public async Task MissingNonceIsReportedAsMissingExtension()
    {
        string missingNonce = Path.Combine(Path.GetTempPath(), $"missing-{Guid.NewGuid():N}.nonce");
        await using var client = new CitadelCombatClient(UniquePipeName(), missingNonce);
        Assert.Equal(CombatConnectionStatus.Missing, (await client.ConnectOnceAsync(CancellationToken.None)).Status);
    }

    [Fact]
    public async Task MalformedEventPayloadIsRejectedWithoutEscapingDecoderExceptions()
    {
        string noncePath = WriteNonce();
        string pipeName = UniquePipeName();
        try
        {
            Task server = RunServerAsync(pipeName, async pipe =>
            {
                await ReadMessageAsync(pipe);
                await WriteEnvelopeAsync(pipe, CombatMessageKind.Hello, "test-4.0"u8.ToArray());
                byte[] truncatedHeader = new byte[44];
                truncatedHeader[0] = 1;
                await WriteEnvelopeAsync(pipe, CombatMessageKind.CombatEvent, truncatedHeader);
            });
            await using var client = new CitadelCombatClient(pipeName, noncePath);
            Assert.Equal(CombatConnectionStatus.Rejected, (await client.ConnectOnceAsync(CancellationToken.None)).Status);
            await server;
        }
        finally
        {
            File.Delete(noncePath);
        }
    }

    [Fact]
    public async Task RejectsWrongProtocolAndOversizedFrames()
    {
        string noncePath = WriteNonce();
        try
        {
            string protocolPipe = UniquePipeName();
            Task protocolServer = RunServerAsync(protocolPipe, async pipe =>
            {
                await ReadMessageAsync(pipe);
                byte[] reply = CombatFrameCodec.Encode(new CombatEnvelope(2, 0, CombatMessageKind.Hello, "test"u8.ToArray()));
                reply[4] = 3;
                await WriteMessageAsync(pipe, reply);
            });
            await using (var client = new CitadelCombatClient(protocolPipe, noncePath))
            {
                Assert.Equal(CombatConnectionStatus.ProtocolMismatch, (await client.ConnectOnceAsync(CancellationToken.None)).Status);
            }
            await protocolServer;

            string oversizedPipe = UniquePipeName();
            Task oversizedServer = RunServerAsync(oversizedPipe, async pipe =>
            {
                await ReadMessageAsync(pipe);
                await WriteMessageAsync(pipe, new byte[CombatFrameCodec.MaximumFrameBytes + 1]);
            });
            await using (var client = new CitadelCombatClient(oversizedPipe, noncePath))
            {
                Assert.Equal(CombatConnectionStatus.Rejected, (await client.ConnectOnceAsync(CancellationToken.None)).Status);
            }
            await oversizedServer;
        }
        finally
        {
            File.Delete(noncePath);
        }
    }

    [Fact]
    public async Task HealthySessionPreservesEvidenceAndReportsNormalClose()
    {
        string noncePath = WriteNonce();
        string pipeName = UniquePipeName();
        var transitions = new ConcurrentQueue<bool>();
        var received = new TaskCompletionSource<NormalizedCombatEvent>(TaskCreationOptions.RunContinuationsAsynchronously);
        Task server = RunServerAsync(pipeName, async pipe =>
        {
            CombatEnvelope hello = Decode(await ReadMessageAsync(pipe));
            Assert.Equal(CombatMessageKind.Hello, hello.Kind);
            Assert.Equal(File.ReadAllBytes(noncePath), hello.Payload.ToArray());
            await WriteEnvelopeAsync(pipe, CombatMessageKind.Hello, "test-4.0"u8.ToArray());
            await WriteEnvelopeAsync(pipe, CombatMessageKind.CombatEvent, DamagePayload());
            await WriteEnvelopeAsync(pipe, CombatMessageKind.Closing, Array.Empty<byte>());
        });

        await using var client = new CitadelCombatClient(pipeName, noncePath);
        client.ConnectionChanged += (connected, _) => transitions.Enqueue(connected);
        client.EventReceived += value => received.TrySetResult(value);
        CombatConnectResult result = await client.ConnectOnceAsync(CancellationToken.None);
        NormalizedCombatEvent combat = await received.Task.WaitAsync(TimeSpan.FromSeconds(2));
        await server;

        Assert.Equal(CombatConnectionStatus.NormalClose, result.Status);
        Assert.Equal(new[] { true, false }, transitions.ToArray());
        Assert.Equal(NormalizedEventKind.Damage, combat.Kind);
        Assert.Equal(42, combat.ProviderTime);
        Assert.Equal(9001, combat.Amount);
        Assert.Equal((ulong)11, combat.Actor!.Id);
        Assert.Equal((ulong)12, combat.Actor.CallbackId);
        Assert.Equal("", combat.Actor.AccountName);
        Assert.Equal((ushort)2, combat.Actor.Subgroup);
        Assert.Equal((uint)77, combat.BarrierDamage);
        Assert.Equal("Skill", combat.SkillName);
        Assert.Equal((ulong)42, combat.CallbackId);
        Assert.Equal((ulong)1, combat.CallbackRevision);
    }

    [Fact]
    public async Task RejectsNonMonotonicTransportSequenceWithinAConnection()
    {
        string noncePath = WriteNonce();
        string pipeName = UniquePipeName();
        var observed = new ConcurrentQueue<long>();
        try
        {
            Task server = RunServerAsync(pipeName, async pipe =>
            {
                await ReadMessageAsync(pipe);
                await WriteEnvelopeAsync(pipe, CombatMessageKind.Hello, "test-4.0"u8.ToArray(), sequence: 0);
                await WriteEnvelopeAsync(pipe, CombatMessageKind.CombatEvent, DamagePayload(amount: 2), sequence: 2);
                await WriteEnvelopeAsync(pipe, CombatMessageKind.CombatEvent, DamagePayload(amount: 1), sequence: 1);
            });
            await using var client = new CitadelCombatClient(pipeName, noncePath);
            client.EventReceived += value => observed.Enqueue(value.Amount);

            CombatConnectResult result = await client.ConnectOnceAsync(CancellationToken.None);
            await server;

            Assert.Equal(CombatConnectionStatus.Rejected, result.Status);
            Assert.Equal(new long[] { 2 }, observed.ToArray());
        }
        finally
        {
            File.Delete(noncePath);
        }
    }

    [Fact]
    public async Task DisconnectCanReconnectWithoutReplayingEvents()
    {
        string noncePath = WriteNonce();
        string pipeName = UniquePipeName();
        var observed = new ConcurrentQueue<long>();
        await using var client = new CitadelCombatClient(pipeName, noncePath);
        client.EventReceived += value => observed.Enqueue(value.Amount);
        try
        {
            Task first = RunServerAsync(pipeName, async pipe =>
            {
                await ReadMessageAsync(pipe);
                await WriteEnvelopeAsync(pipe, CombatMessageKind.Hello, "test-4.0"u8.ToArray());
                await WriteEnvelopeAsync(pipe, CombatMessageKind.CombatEvent, DamagePayload(amount: 1));
            });
            Assert.Equal(CombatConnectionStatus.Disconnected, (await client.ConnectOnceAsync(CancellationToken.None)).Status);
            await first;

            Task second = RunServerAsync(pipeName, async pipe =>
            {
                await ReadMessageAsync(pipe);
                await WriteEnvelopeAsync(pipe, CombatMessageKind.Hello, "test-4.0"u8.ToArray());
                await WriteEnvelopeAsync(pipe, CombatMessageKind.CombatEvent, DamagePayload(amount: 2));
                await WriteEnvelopeAsync(pipe, CombatMessageKind.Closing, Array.Empty<byte>());
            });
            Assert.Equal(CombatConnectionStatus.NormalClose, (await client.ConnectOnceAsync(CancellationToken.None)).Status);
            await second;
            Assert.Equal(new long[] { 1, 2 }, observed.ToArray());
        }
        finally
        {
            File.Delete(noncePath);
        }
    }

    [Fact]
    public async Task AlreadyCancelledAttemptsCannotPublishDisconnectedOverActiveConnection()
    {
        string noncePath = WriteNonce();
        string pipeName = UniquePipeName();
        var releaseServer = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var activeConnected = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var transitions = new ConcurrentQueue<bool>();
        Task server = RunServerAsync(pipeName, async pipe =>
        {
            await ReadMessageAsync(pipe);
            await WriteEnvelopeAsync(pipe, CombatMessageKind.Hello, "test-4.0"u8.ToArray());
            await releaseServer.Task;
            await WriteEnvelopeAsync(pipe, CombatMessageKind.Closing, Array.Empty<byte>());
        });

        try
        {
            await using var client = new CitadelCombatClient(pipeName, noncePath);
            client.ConnectionChanged += (connected, _) =>
            {
                transitions.Enqueue(connected);
                if (connected) activeConnected.TrySetResult();
            };
            Task<CombatConnectResult> active = client.ConnectOnceAsync(CancellationToken.None);
            await activeConnected.Task.WaitAsync(TimeSpan.FromSeconds(2));

            using var cancelled = new CancellationTokenSource();
            cancelled.Cancel();
            Task<CombatConnectResult>[] rejectedAttempts = Enumerable.Range(0, 16)
                .Select(_ => client.ConnectOnceAsync(cancelled.Token))
                .ToArray();
            CombatConnectResult[] results = await Task.WhenAll(rejectedAttempts);
            Assert.All(results, result => Assert.Equal(CombatConnectionStatus.Cancelled, result.Status));
            Assert.Equal(new[] { true }, transitions.ToArray());

            releaseServer.TrySetResult();
            Assert.Equal(CombatConnectionStatus.NormalClose, (await active).Status);
            await server;
            Assert.Equal(new[] { true, false }, transitions.ToArray());
        }
        finally
        {
            releaseServer.TrySetResult();
            File.Delete(noncePath);
        }
    }

    [Fact]
    public async Task CancellationAndDisposeInterruptConnectedRead()
    {
        string noncePath = WriteNonce();
        try
        {
            string cancelPipe = UniquePipeName();
            var cancelConnected = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            Task cancelServer = RunServerAsync(cancelPipe, async pipe =>
            {
                await ReadMessageAsync(pipe);
                await WriteEnvelopeAsync(pipe, CombatMessageKind.Hello, "test-4.0"u8.ToArray());
                cancelConnected.TrySetResult();
                await ReadUntilClosedAsync(pipe);
            });
            await using (var client = new CitadelCombatClient(cancelPipe, noncePath))
            {
                using var cancellation = new CancellationTokenSource();
                Task<CombatConnectResult> attempt = client.ConnectOnceAsync(cancellation.Token);
                await cancelConnected.Task.WaitAsync(TimeSpan.FromSeconds(2));
                cancellation.Cancel();
                Assert.Equal(CombatConnectionStatus.Cancelled, (await attempt.WaitAsync(TimeSpan.FromSeconds(2))).Status);
            }
            await cancelServer.WaitAsync(TimeSpan.FromSeconds(2));

            string disposePipe = UniquePipeName();
            var disposeConnected = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            Task disposeServer = RunServerAsync(disposePipe, async pipe =>
            {
                await ReadMessageAsync(pipe);
                await WriteEnvelopeAsync(pipe, CombatMessageKind.Hello, "test-4.0"u8.ToArray());
                disposeConnected.TrySetResult();
                await ReadUntilClosedAsync(pipe);
            });
            var disposableClient = new CitadelCombatClient(disposePipe, noncePath);
            Task<CombatConnectResult> disposeAttempt = disposableClient.ConnectOnceAsync(CancellationToken.None);
            await disposeConnected.Task.WaitAsync(TimeSpan.FromSeconds(2));
            await disposableClient.DisposeAsync().AsTask().WaitAsync(TimeSpan.FromSeconds(2));
            Assert.Equal(CombatConnectionStatus.Cancelled, (await disposeAttempt.WaitAsync(TimeSpan.FromSeconds(2))).Status);
            Assert.Equal(
                CombatConnectionStatus.Cancelled,
                (await disposableClient.ConnectOnceAsync(CancellationToken.None)).Status);
            await disposeServer.WaitAsync(TimeSpan.FromSeconds(2));
        }
        finally
        {
            File.Delete(noncePath);
        }
    }

    private static string UniquePipeName() => $"GW2Citadel.Combat.v2.test.{Guid.NewGuid():N}";

    private static string WriteNonce()
    {
        string path = Path.Combine(Path.GetTempPath(), $"gw2citadel-{Guid.NewGuid():N}.nonce");
        File.WriteAllBytes(path, Enumerable.Range(0, 32).Select(value => (byte)value).ToArray());
        return path;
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

    private static async Task ReadUntilClosedAsync(PipeStream pipe)
    {
        byte[] buffer = new byte[1];
        try
        {
            while (await pipe.ReadAsync(buffer) != 0) { }
        }
        catch (IOException) { }
    }

    private static Task WriteEnvelopeAsync(
        PipeStream pipe,
        CombatMessageKind kind,
        byte[] payload,
        ulong? sequence = null)
    {
        ulong actual = sequence ?? ServerSequences.GetOrCreateValue(pipe).Next++;
        return WriteMessageAsync(pipe, CombatFrameCodec.Encode(new CombatEnvelope(2, actual, kind, payload)));
    }

    private static async Task WriteMessageAsync(PipeStream pipe, byte[] bytes)
    {
        await pipe.WriteAsync(bytes);
        await pipe.FlushAsync();
    }

    private static CombatEnvelope Decode(byte[] frame)
    {
        Assert.True(CombatFrameCodec.TryDecode(frame, out CombatEnvelope value, out string reason), reason);
        return value;
    }

    private static byte[] DamagePayload(long amount = 9001)
    {
        using var stream = new MemoryStream();
        using var writer = new BinaryWriter(stream, Encoding.UTF8, leaveOpen: true);
        writer.Write((byte)2); // payload format
        writer.Write((byte)1); // ConvertedEventKind::Damage
        writer.Write((byte)0); // ContextKind::None
        writer.Write((byte)0); // AgentChangeKind::None
        writer.Write((byte)0); // state change
        writer.Write((ulong)42);
        writer.Write((ulong)0);
        writer.Write((uint)1234);
        writer.Write(amount);
        writer.Write((long)0);
        writer.Write((uint)77);
        writer.Write((ulong)42); // arcDPS callback id
        writer.Write((ulong)1); // cbtevent revision
        WriteActor(writer, 11, 12, "Actor", "", subgroup: 2);
        WriteActor(writer, 21, 0, "Target", "", subgroup: 0);
        WriteString(writer, "Skill");
        return stream.ToArray();
    }

    private static void WriteActor(
        BinaryWriter writer, ulong eventId, ulong callbackId, string name, string account, ushort subgroup)
    {
        writer.Write(eventId);
        writer.Write(callbackId);
        writer.Write((uint)4);
        writer.Write((uint)5);
        writer.Write((ushort)6);
        writer.Write(subgroup);
        writer.Write((ushort)7);
        writer.Write((ushort)8);
        writer.Write((byte)1);
        WriteString(writer, name);
        WriteString(writer, account);
    }

    private static void WriteString(BinaryWriter writer, string value)
    {
        byte[] bytes = Encoding.UTF8.GetBytes(value);
        writer.Write((ushort)bytes.Length);
        writer.Write(bytes);
    }

    private sealed class SequenceState
    {
        public ulong Next;
    }
}
