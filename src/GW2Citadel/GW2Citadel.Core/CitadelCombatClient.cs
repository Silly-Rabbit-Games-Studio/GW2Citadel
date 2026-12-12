using System;
using System.Buffers.Binary;
using System.Diagnostics;
using System.IO;
using System.IO.Pipes;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using GW2Citadel.Protocol;
using GW2Citadel.Statistics;

namespace GW2Citadel.Core;

public enum CombatConnectionStatus
{
    Connected,
    Missing,
    Rejected,
    ProtocolMismatch,
    Disconnected,
    Cancelled,
    NormalClose
}

public sealed record CombatConnectResult(
    CombatConnectionStatus Status,
    string Message,
    string ExtensionVersion = "");

public sealed class CitadelCombatClient : IAsyncDisposable
{
    private const byte ProtocolVersion = 2;
    private const int NonceBytes = 32;
    private const int PayloadHeaderBytes = 61;

    private readonly CancellationTokenSource _lifetime = new();
    private readonly SemaphoreSlim _connectGate = new(1, 1);
    private readonly object _lifecycleLock = new();
    private readonly object _pipeLock = new();
    private readonly object _publicationLock = new();
    private readonly string _pipeName;
    private readonly string _noncePath;
    private readonly TimeSpan _connectTimeout;

    private NamedPipeClientStream? _activePipe;
    private bool? _publishedConnectionState;
    private int _disposed;

    public CitadelCombatClient()
        : this(DefaultPipeName(), DefaultNoncePath())
    {
    }

    public CitadelCombatClient(
        string pipeName,
        string noncePath,
        TimeSpan? connectTimeout = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(pipeName);
        ArgumentException.ThrowIfNullOrWhiteSpace(noncePath);
        if (connectTimeout is { } timeout && timeout <= TimeSpan.Zero)
            throw new ArgumentOutOfRangeException(nameof(connectTimeout));

        _pipeName = pipeName;
        _noncePath = noncePath;
        _connectTimeout = connectTimeout ?? TimeSpan.FromMilliseconds(750);
    }

    public event Action<bool, string>? ConnectionChanged;
    public event Action<NormalizedCombatEvent>? EventReceived;

    public static string DefaultPipeName() =>
        $"GW2Citadel.Combat.v2.{Process.GetCurrentProcess().SessionId}";

    public static string DefaultNoncePath() => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "GW2Citadel",
        $"combat-v2.{Process.GetCurrentProcess().SessionId}.nonce");

    public async Task<CombatConnectResult> ConnectOnceAsync(CancellationToken token)
    {
        CancellationTokenSource? linked;
        lock (_lifecycleLock)
        {
            linked = Volatile.Read(ref _disposed) != 0 || token.IsCancellationRequested
                ? null
                : CancellationTokenSource.CreateLinkedTokenSource(token, _lifetime.Token);
        }
        if (linked is null)
            return new(CombatConnectionStatus.Cancelled, "Combat connection cancelled");

        using (linked)
        {
            return await ConnectOnceCoreAsync(linked).ConfigureAwait(false);
        }
    }

    private async Task<CombatConnectResult> ConnectOnceCoreAsync(CancellationTokenSource linked)
    {
        bool gateHeld = false;
        bool connected = false;
        string extensionVersion = "";
        try
        {
            await _connectGate.WaitAsync(linked.Token).ConfigureAwait(false);
            gateHeld = true;
            if (Volatile.Read(ref _disposed) != 0)
                return Complete(CombatConnectionStatus.Cancelled, "Combat connection cancelled");

            byte[] nonce;
            try
            {
                nonce = await File.ReadAllBytesAsync(_noncePath, linked.Token).ConfigureAwait(false);
            }
            catch (FileNotFoundException)
            {
                return Complete(CombatConnectionStatus.Missing, "Waiting for GW2Citadel combat extension");
            }
            catch (DirectoryNotFoundException)
            {
                return Complete(CombatConnectionStatus.Missing, "Waiting for GW2Citadel combat extension");
            }
            if (nonce.Length != NonceBytes)
                return Complete(CombatConnectionStatus.Rejected, "Combat extension nonce is invalid");

            var pipe = new NamedPipeClientStream(
                ".",
                _pipeName,
                PipeDirection.InOut,
                PipeOptions.Asynchronous,
                System.Security.Principal.TokenImpersonationLevel.Identification);
            lock (_pipeLock) _activePipe = pipe;
            try
            {
                using var connectTimeout = CancellationTokenSource.CreateLinkedTokenSource(linked.Token);
                connectTimeout.CancelAfter(_connectTimeout);
                try
                {
                    await pipe.ConnectAsync(connectTimeout.Token).ConfigureAwait(false);
                }
                catch (OperationCanceledException) when (!linked.IsCancellationRequested)
                {
                    return Complete(CombatConnectionStatus.Missing, "Waiting for GW2Citadel combat extension");
                }

                pipe.ReadMode = PipeTransmissionMode.Message;
                await WriteEnvelopeAsync(
                    pipe,
                    new CombatEnvelope(ProtocolVersion, 0, CombatMessageKind.Hello, nonce),
                    linked.Token).ConfigureAwait(false);

                byte[] helloFrame;
                try
                {
                    helloFrame = await ReadFrameAsync(pipe, linked.Token).ConfigureAwait(false);
                }
                catch (EndOfStreamException)
                {
                    return Complete(CombatConnectionStatus.Rejected, "Combat extension rejected the handshake");
                }
                catch (InvalidDataException exception)
                {
                    return Complete(CombatConnectionStatus.Rejected, exception.Message);
                }

                if (HasProtocolMismatch(helloFrame))
                    return Complete(CombatConnectionStatus.ProtocolMismatch, "Combat protocol mismatch");
                if (!CombatFrameCodec.TryDecode(helloFrame, out CombatEnvelope hello, out string helloReason) ||
                    hello.Kind != CombatMessageKind.Hello || hello.Payload.IsEmpty || hello.Sequence != 0)
                {
                    return Complete(CombatConnectionStatus.Rejected, $"Combat extension rejected the handshake: {helloReason}");
                }

                extensionVersion = Encoding.UTF8.GetString(hello.Payload.Span);
                ulong lastSequence = hello.Sequence;
                connected = true;
                PublishConnection(true, $"GW2Citadel combat extension {extensionVersion} connected");

                while (!linked.IsCancellationRequested)
                {
                    byte[] frame;
                    try
                    {
                        frame = await ReadFrameAsync(pipe, linked.Token).ConfigureAwait(false);
                    }
                    catch (EndOfStreamException)
                    {
                        return Complete(
                            CombatConnectionStatus.Disconnected,
                            "GW2Citadel combat extension disconnected",
                            extensionVersion);
                    }
                    catch (InvalidDataException exception)
                    {
                        return Complete(CombatConnectionStatus.Rejected, exception.Message, extensionVersion);
                    }

                    if (HasProtocolMismatch(frame))
                        return Complete(CombatConnectionStatus.ProtocolMismatch, "Combat protocol mismatch", extensionVersion);
                    if (!CombatFrameCodec.TryDecode(frame, out CombatEnvelope envelope, out string reason))
                        return Complete(CombatConnectionStatus.Rejected, reason, extensionVersion);
                    if (envelope.Sequence <= lastSequence)
                        return Complete(
                            CombatConnectionStatus.Rejected,
                            "Combat frame sequence is not monotonic within this connection",
                            extensionVersion);
                    lastSequence = envelope.Sequence;

                    if (envelope.Kind == CombatMessageKind.Closing)
                        return Complete(CombatConnectionStatus.NormalClose, "GW2Citadel combat extension closed", extensionVersion);

                    if (envelope.Kind is CombatMessageKind.Agent or CombatMessageKind.CombatEvent or CombatMessageKind.Reset)
                    {
                        if (!TryDecodeEvent(envelope, out NormalizedCombatEvent? combatEvent, out string eventReason))
                            return Complete(CombatConnectionStatus.Rejected, eventReason, extensionVersion);

                        PublishEvent(combatEvent with { Sequence = (long)envelope.Sequence });
                    }
                }

                return Complete(CombatConnectionStatus.Cancelled, "Combat connection cancelled", extensionVersion);
            }
            finally
            {
                lock (_pipeLock)
                {
                    if (ReferenceEquals(_activePipe, pipe)) _activePipe = null;
                }
                await pipe.DisposeAsync().ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException) when (linked.IsCancellationRequested)
        {
            return Complete(
                CombatConnectionStatus.Cancelled,
                "Combat connection cancelled",
                extensionVersion,
                publishConnection: gateHeld);
        }
        catch (ObjectDisposedException)
        {
            return Complete(
                CombatConnectionStatus.Cancelled,
                "Combat connection cancelled",
                extensionVersion,
                publishConnection: gateHeld);
        }
        catch (IOException) when (linked.IsCancellationRequested || Volatile.Read(ref _disposed) != 0)
        {
            return Complete(
                CombatConnectionStatus.Cancelled,
                "Combat connection cancelled",
                extensionVersion,
                publishConnection: gateHeld);
        }
        catch (IOException)
        {
            return Complete(
                connected ? CombatConnectionStatus.Disconnected : CombatConnectionStatus.Rejected,
                connected ? "GW2Citadel combat extension disconnected" : "Combat extension rejected the handshake",
                extensionVersion);
        }
        finally
        {
            if (connected) PublishConnection(false, "GW2Citadel combat extension disconnected");
            if (gateHeld) _connectGate.Release();
        }
    }

    public async ValueTask DisposeAsync()
    {
        lock (_lifecycleLock)
        {
            if (Interlocked.Exchange(ref _disposed, 1) != 0) return;
            _lifetime.Cancel();
        }
        lock (_pipeLock)
        {
            try { _activePipe?.Dispose(); }
            catch (ObjectDisposedException) { }
        }

        await _connectGate.WaitAsync().ConfigureAwait(false);
        _connectGate.Release();
        _lifetime.Dispose();
    }

    private CombatConnectResult Complete(
        CombatConnectionStatus status,
        string message,
        string version = "",
        bool publishConnection = true)
    {
        if (publishConnection && status != CombatConnectionStatus.Connected)
            PublishConnection(false, message);
        return new(status, message, version);
    }

    private void PublishConnection(bool connected, string message)
    {
        Action<bool, string>? handlers;
        lock (_publicationLock)
        {
            if (Volatile.Read(ref _disposed) != 0 || _publishedConnectionState == connected) return;
            _publishedConnectionState = connected;
            handlers = ConnectionChanged;
        }
        InvokeSafely(handlers, handler => handler(connected, message));
    }

    private void PublishEvent(NormalizedCombatEvent value)
    {
        Action<NormalizedCombatEvent>? handlers;
        lock (_publicationLock)
        {
            if (Volatile.Read(ref _disposed) != 0) return;
            handlers = EventReceived;
        }
        InvokeSafely(handlers, handler => handler(value));
    }

    private static void InvokeSafely<T>(T? handlers, Action<T> invoke) where T : Delegate
    {
        if (handlers is null) return;
        foreach (T handler in handlers.GetInvocationList())
        {
            try { invoke(handler); }
            catch { }
        }
    }

    private static bool HasProtocolMismatch(ReadOnlySpan<byte> frame) =>
        frame.Length >= 5 && frame[..4].SequenceEqual("GWC2"u8) && frame[4] != ProtocolVersion;

    private static async Task WriteEnvelopeAsync(
        PipeStream pipe,
        CombatEnvelope envelope,
        CancellationToken token)
    {
        byte[] frame = CombatFrameCodec.Encode(envelope);
        await pipe.WriteAsync(frame, token).ConfigureAwait(false);
        await pipe.FlushAsync(token).ConfigureAwait(false);
    }

    private static async Task<byte[]> ReadFrameAsync(PipeStream pipe, CancellationToken token)
    {
        using var buffer = new MemoryStream();
        byte[] chunk = new byte[8192];
        do
        {
            int read = await pipe.ReadAsync(chunk, token).ConfigureAwait(false);
            if (read == 0) throw new EndOfStreamException("Combat extension closed the pipe.");
            if (buffer.Length + read > CombatFrameCodec.MaximumFrameBytes)
                throw new InvalidDataException("Combat frame exceeds 65536 bytes");
            buffer.Write(chunk, 0, read);
        }
        while (!pipe.IsMessageComplete);
        return buffer.ToArray();
    }

    private static bool TryDecodeEvent(
        CombatEnvelope envelope,
        out NormalizedCombatEvent value,
        out string reason)
    {
        value = new(NormalizedEventKind.ParseError, "GW2Citadel", DateTimeOffset.UtcNow, 0);
        reason = "Malformed combat event payload";
        ReadOnlySpan<byte> payload = envelope.Payload.Span;
        int offset = 0;
        if (payload.Length < PayloadHeaderBytes || ReadByte(payload, ref offset) != 2) return false;

        byte convertedKind = ReadByte(payload, ref offset);
        byte contextKind = ReadByte(payload, ref offset);
        byte agentChangeKind = ReadByte(payload, ref offset);
        byte stateChange = ReadByte(payload, ref offset);
        ulong providerTime = ReadUInt64(payload, ref offset);
        ulong contextSubgroup = ReadUInt64(payload, ref offset);
        uint skillId = ReadUInt32(payload, ref offset);
        long amount = ReadInt64(payload, ref offset);
        long duration = ReadInt64(payload, ref offset);
        uint barrierDamage = ReadUInt32(payload, ref offset);
        ulong callbackId = ReadUInt64(payload, ref offset);
        ulong callbackRevision = ReadUInt64(payload, ref offset);
        if (callbackRevision != 1) return false;

        if (!TryReadActor(payload, ref offset, out NormalizedActor? actor) ||
            !TryReadActor(payload, ref offset, out NormalizedActor? target) ||
            !TryReadString(payload, ref offset, out string skillName) || offset != payload.Length)
            return false;

        NormalizedEventKind kind = envelope.Kind == CombatMessageKind.Reset
            ? NormalizedEventKind.Reset
            : convertedKind switch
            {
                0 => NormalizedEventKind.Agent,
                1 => NormalizedEventKind.Damage,
                2 => NormalizedEventKind.Boon,
                3 => NormalizedEventKind.Context,
                4 => NormalizedEventKind.Healing,
                5 => NormalizedEventKind.BoonRemove,
                _ => NormalizedEventKind.ParseError
            };
        if (kind == NormalizedEventKind.ParseError) return false;

        value = new NormalizedCombatEvent(
            kind,
            "GW2Citadel",
            DateTimeOffset.UtcNow,
            providerTime > long.MaxValue ? long.MaxValue : (long)providerTime,
            actor,
            target,
            skillId,
            skillName,
            amount,
            duration,
            stateChange)
        {
            CallbackId = callbackId,
            CallbackRevision = callbackRevision,
            ContextKind = contextKind,
            AgentChangeKind = agentChangeKind,
            ContextSubgroup = contextSubgroup,
            BarrierDamage = barrierDamage
        };
        reason = "";
        return true;
    }

    private static bool TryReadActor(
        ReadOnlySpan<byte> payload,
        ref int offset,
        out NormalizedActor? actor)
    {
        actor = null;
        const int fixedBytes = 37;
        if (payload.Length - offset < fixedBytes) return false;
        ulong eventId = ReadUInt64(payload, ref offset);
        ulong callbackId = ReadUInt64(payload, ref offset);
        uint profession = ReadUInt32(payload, ref offset);
        uint elite = ReadUInt32(payload, ref offset);
        ushort team = ReadUInt16(payload, ref offset);
        ushort subgroup = ReadUInt16(payload, ref offset);
        ushort instance = ReadUInt16(payload, ref offset);
        ushort masterInstance = ReadUInt16(payload, ref offset);
        bool self = ReadByte(payload, ref offset) != 0;
        if (!TryReadString(payload, ref offset, out string name) ||
            !TryReadString(payload, ref offset, out string accountName))
            return false;

        ulong id = eventId != 0 ? eventId : callbackId;
        if (id == 0 && name.Length == 0 && accountName.Length == 0) return true;
        actor = new NormalizedActor(
            id,
            name.Length > 0 ? name : accountName.Length > 0 ? accountName : "Unknown",
            profession,
            elite,
            team,
            self,
            instance,
            masterInstance)
        {
            EventAgentId = eventId,
            CallbackId = callbackId,
            AccountName = accountName,
            Subgroup = subgroup
        };
        return true;
    }

    private static bool TryReadString(ReadOnlySpan<byte> payload, ref int offset, out string value)
    {
        value = "";
        if (payload.Length - offset < 2) return false;
        ushort length = ReadUInt16(payload, ref offset);
        if (payload.Length - offset < length) return false;
        value = Encoding.UTF8.GetString(payload.Slice(offset, length));
        offset += length;
        return true;
    }

    private static byte ReadByte(ReadOnlySpan<byte> value, ref int offset) => value[offset++];

    private static ushort ReadUInt16(ReadOnlySpan<byte> value, ref int offset)
    {
        ushort result = BinaryPrimitives.ReadUInt16LittleEndian(value[offset..]);
        offset += 2;
        return result;
    }

    private static uint ReadUInt32(ReadOnlySpan<byte> value, ref int offset)
    {
        uint result = BinaryPrimitives.ReadUInt32LittleEndian(value[offset..]);
        offset += 4;
        return result;
    }

    private static ulong ReadUInt64(ReadOnlySpan<byte> value, ref int offset)
    {
        ulong result = BinaryPrimitives.ReadUInt64LittleEndian(value[offset..]);
        offset += 8;
        return result;
    }

    private static long ReadInt64(ReadOnlySpan<byte> value, ref int offset)
    {
        long result = BinaryPrimitives.ReadInt64LittleEndian(value[offset..]);
        offset += 8;
        return result;
    }
}
