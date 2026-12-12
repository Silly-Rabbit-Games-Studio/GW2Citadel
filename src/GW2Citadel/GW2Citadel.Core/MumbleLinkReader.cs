using System;
using System.Buffers.Binary;
using System.Diagnostics;
using System.IO;
using System.IO.MemoryMappedFiles;
using System.Numerics;
using System.Text;
using System.Text.Json;

namespace GW2Citadel.Core;

public sealed class MumbleLinkReader : IDisposable
{
    public const int CompleteMappingLength = 5460;
    private const int SnapshotLength = 1364;
    private const int ContextLengthOffset = 1104;
    private const int ContextOffset = 1108;
    private const int MapIdContextOffset = 28;
    private const int IdentityOffset = 592;
    private const int IdentityByteLength = 512;

    private readonly string _mappingName;
    private readonly TimeProvider _timeProvider;
    private readonly TimeSpan _staleAfter;
    private readonly Func<uint, bool> _processIsAlive;
    private readonly byte[] _snapshot = new byte[SnapshotLength];
    private MemoryMappedFile? _mapping;
    private MemoryMappedViewAccessor? _view;
    private uint? _lastProcessId;
    private uint? _lastUiTick;
    private DateTimeOffset _lastTickChangedAt;
    private uint? _rejectedProcessId;
    private uint? _rejectedUiTick;

    public MumbleLinkReader(
        string mappingName = "MumbleLink",
        TimeProvider? timeProvider = null,
        TimeSpan? staleAfter = null,
        Func<uint, bool>? processIsAlive = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(mappingName);
        _mappingName = mappingName;
        _timeProvider = timeProvider ?? TimeProvider.System;
        _staleAfter = staleAfter ?? TimeSpan.FromSeconds(2);
        if (_staleAfter <= TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(nameof(staleAfter));
        }

        _processIsAlive = processIsAlive ?? IsProcessAlive;
    }

    public MumbleState TryRead()
    {
        try
        {
            EnsureOpen();
            if (_view is null)
            {
                return default;
            }

            Array.Clear(_snapshot);
            _view.ReadArray(0, _snapshot, 0, _snapshot.Length);
            MumbleState state = ParseSnapshot(_snapshot);
            return ValidateLiveness(state);
        }
        catch (FileNotFoundException)
        {
            CloseMapping();
            return default;
        }
        catch (IOException)
        {
            CloseMapping();
            return default;
        }
    }

    /// <summary>
    /// Re-reads the shared memory without the process and staleness checks, for per-frame
    /// map following between full <see cref="TryRead"/> calls. Only returns a state for the
    /// game process that the last full read accepted.
    /// </summary>
    public MumbleState PeekPosition()
    {
        if (_view is null || _lastProcessId is not { } processId) return default;
        try
        {
            _view.ReadArray(0, _snapshot, 0, _snapshot.Length);
        }
        catch (IOException)
        {
            return default;
        }
        catch (ObjectDisposedException)
        {
            return default;
        }
        MumbleState state = ParseSnapshot(_snapshot);
        return state.IsConnected && state.ProcessId == processId ? state : default;
    }

    public static MumbleState ParseSnapshot(ReadOnlySpan<byte> snapshot)
    {
        if (snapshot.Length < SnapshotLength)
        {
            return default;
        }

        var uiVersion = ReadUInt32(snapshot, 0);
        var uiTick = ReadUInt32(snapshot, 4);
        if (uiVersion == 0 || uiTick == 0)
        {
            return default;
        }

        var position = new Vector3(ReadSingle(snapshot, 8), ReadSingle(snapshot, 12), ReadSingle(snapshot, 16));
        var front = new Vector3(ReadSingle(snapshot, 20), ReadSingle(snapshot, 24), ReadSingle(snapshot, 28));
        var contextLength = Math.Min(ReadUInt32(snapshot, ContextLengthOffset), 256u);
        var mapId = contextLength >= MapIdContextOffset + sizeof(int)
            ? BinaryPrimitives.ReadInt32LittleEndian(snapshot.Slice(ContextOffset + MapIdContextOffset, sizeof(int)))
            : 0;
        var mapType = ReadContextUInt32(snapshot, contextLength, 32);
        var shardId = ReadContextUInt32(snapshot, contextLength, 36);
        var instanceId = ReadContextUInt32(snapshot, contextLength, 40);
        var buildId = ReadContextUInt32(snapshot, contextLength, 44);
        // Guild Wars 2 keeps context_len at the 48-byte base-context size while
        // publishing its fixed compass extension in the remaining context buffer.
        // The length is an instance-comparison prefix, not a readable-byte limit.
        var hasGw2BaseContext = contextLength >= 48;
        var uiState = hasGw2BaseContext ? ReadUInt32(snapshot, ContextOffset + 48) : 0;
        var rawCompassWidth = hasGw2BaseContext ? ReadUInt16(snapshot, ContextOffset + 52) : (ushort)0;
        var rawCompassHeight = hasGw2BaseContext ? ReadUInt16(snapshot, ContextOffset + 54) : (ushort)0;
        var compassWidth = IsPlausibleCompassDimension(rawCompassWidth) ? rawCompassWidth : (ushort)0;
        var compassHeight = IsPlausibleCompassDimension(rawCompassHeight) ? rawCompassHeight : (ushort)0;
        var rawCompassRotation = hasGw2BaseContext ? ReadSingle(snapshot, ContextOffset + 56) : 0;
        var compassRotation = float.IsFinite(rawCompassRotation) ? rawCompassRotation : 0;
        var playerContinentX = ReadFiniteSingle(snapshot, ContextOffset + 60, hasGw2BaseContext);
        var playerContinentY = ReadFiniteSingle(snapshot, ContextOffset + 64, hasGw2BaseContext);
        var mapCenterX = ReadFiniteSingle(snapshot, ContextOffset + 68, hasGw2BaseContext);
        var mapCenterY = ReadFiniteSingle(snapshot, ContextOffset + 72, hasGw2BaseContext);
        var rawMapScale = hasGw2BaseContext ? ReadSingle(snapshot, ContextOffset + 76) : 0;
        var mapScale = float.IsFinite(rawMapScale) && rawMapScale > 0 ? rawMapScale : 0;
        var rawProcessId = hasGw2BaseContext ? ReadUInt32(snapshot, ContextOffset + 80) : 0;
        var processId = rawProcessId <= int.MaxValue ? rawProcessId : 0;
        bool isCommander = ReadCommanderIdentity(snapshot);

        return new MumbleState(
            true,
            uiTick,
            mapId,
            position,
            front,
            uiState,
            compassWidth,
            compassHeight,
            compassRotation,
            playerContinentX,
            playerContinentY,
            mapCenterX,
            mapCenterY,
            mapScale,
            processId,
            mapType,
            shardId,
            instanceId,
            buildId,
            isCommander);
    }

    private static bool ReadCommanderIdentity(ReadOnlySpan<byte> snapshot)
    {
        ReadOnlySpan<byte> identityBytes = snapshot.Slice(IdentityOffset, IdentityByteLength);
        int length = 0;
        while (length + 1 < identityBytes.Length &&
               (identityBytes[length] != 0 || identityBytes[length + 1] != 0))
        {
            length += 2;
        }

        if (length == 0)
        {
            return false;
        }

        try
        {
            using JsonDocument identity = JsonDocument.Parse(
                Encoding.Unicode.GetString(identityBytes[..length]));
            return identity.RootElement.TryGetProperty("commander", out JsonElement commander) &&
                   commander.ValueKind is JsonValueKind.True;
        }
        catch (JsonException)
        {
            return false;
        }
    }

    private static uint ReadUInt32(ReadOnlySpan<byte> source, int offset) =>
        BinaryPrimitives.ReadUInt32LittleEndian(source.Slice(offset, sizeof(uint)));

    private static ushort ReadUInt16(ReadOnlySpan<byte> source, int offset) =>
        BinaryPrimitives.ReadUInt16LittleEndian(source.Slice(offset, sizeof(ushort)));

    private static float ReadSingle(ReadOnlySpan<byte> source, int offset) =>
        BitConverter.Int32BitsToSingle(BinaryPrimitives.ReadInt32LittleEndian(source.Slice(offset, sizeof(float))));

    private static float ReadFiniteSingle(ReadOnlySpan<byte> source, int offset, bool available)
    {
        float value = available ? ReadSingle(source, offset) : 0;
        return float.IsFinite(value) ? value : 0;
    }

    private static bool IsPlausibleCompassDimension(ushort value) => value is >= 100 and <= 8192;

    private static uint ReadContextUInt32(
        ReadOnlySpan<byte> snapshot,
        uint contextLength,
        int contextOffset) =>
        contextLength >= contextOffset + sizeof(uint)
            ? ReadUInt32(snapshot, ContextOffset + contextOffset)
            : 0;

    private MumbleState ValidateLiveness(MumbleState state)
    {
        if (!state.IsConnected)
        {
            ResetActiveTick();
            return default;
        }

        if (state.ProcessId != 0 && !_processIsAlive(state.ProcessId))
        {
            return RejectAndReopen(state);
        }

        if (_rejectedProcessId == state.ProcessId && _rejectedUiTick == state.UiTick)
        {
            CloseMapping();
            return default;
        }

        _rejectedProcessId = null;
        _rejectedUiTick = null;
        DateTimeOffset now = _timeProvider.GetUtcNow();
        if (_lastProcessId != state.ProcessId || _lastUiTick != state.UiTick)
        {
            _lastProcessId = state.ProcessId;
            _lastUiTick = state.UiTick;
            _lastTickChangedAt = now;
            return state;
        }

        if (now >= _lastTickChangedAt && now - _lastTickChangedAt >= _staleAfter)
        {
            return RejectAndReopen(state);
        }

        return state;
    }

    private MumbleState RejectAndReopen(MumbleState state)
    {
        _rejectedProcessId = state.ProcessId;
        _rejectedUiTick = state.UiTick;
        ResetActiveTick();
        CloseMapping();
        return default;
    }

    private void ResetActiveTick()
    {
        _lastProcessId = null;
        _lastUiTick = null;
        _lastTickChangedAt = default;
    }

    private static bool IsProcessAlive(uint processId)
    {
        if (processId == 0 || processId > int.MaxValue)
        {
            return false;
        }

        try
        {
            using Process process = Process.GetProcessById((int)processId);
            return !process.HasExited;
        }
        catch (ArgumentException)
        {
            return false;
        }
        catch (InvalidOperationException)
        {
            return false;
        }
    }

    private void EnsureOpen()
    {
        if (_mapping is not null)
        {
            return;
        }

        // GW2 opens the complete named object supplied by a consumer. Retain
        // read/write ownership of the 5,460-byte LinkedMem layout for the
        // lifetime of this reader, but expose only the prefix we parse through
        // a read-only view.
        _mapping = MemoryMappedFile.CreateOrOpen(
            _mappingName,
            CompleteMappingLength,
            MemoryMappedFileAccess.ReadWrite);
        _view = _mapping.CreateViewAccessor(0, SnapshotLength, MemoryMappedFileAccess.Read);
    }

    private void CloseMapping()
    {
        _view?.Dispose();
        _mapping?.Dispose();
        _view = null;
        _mapping = null;
    }

    public void Dispose() => CloseMapping();
}
