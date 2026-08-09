using System;
using System.Buffers.Binary;
using System.IO;
using System.IO.MemoryMappedFiles;
using System.Numerics;

namespace GW2Citadel.Core;

public sealed class MumbleLinkReader : IDisposable
{
    private const int SnapshotLength = 1364;
    private const int ContextLengthOffset = 1104;
    private const int ContextOffset = 1108;
    private const int MapIdContextOffset = 28;

    private readonly byte[] _snapshot = new byte[SnapshotLength];
    private MemoryMappedFile? _mapping;
    private MemoryMappedViewAccessor? _view;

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
            return ParseSnapshot(_snapshot);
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
        var hasCompassContext = contextLength >= 84;
        var uiState = hasCompassContext ? ReadUInt32(snapshot, ContextOffset + 48) : 0;
        var compassWidth = hasCompassContext ? ReadUInt16(snapshot, ContextOffset + 52) : (ushort)0;
        var compassHeight = hasCompassContext ? ReadUInt16(snapshot, ContextOffset + 54) : (ushort)0;
        var compassRotation = hasCompassContext ? ReadSingle(snapshot, ContextOffset + 56) : 0;
        var playerContinentX = hasCompassContext ? ReadSingle(snapshot, ContextOffset + 60) : 0;
        var playerContinentY = hasCompassContext ? ReadSingle(snapshot, ContextOffset + 64) : 0;
        var mapCenterX = hasCompassContext ? ReadSingle(snapshot, ContextOffset + 68) : 0;
        var mapCenterY = hasCompassContext ? ReadSingle(snapshot, ContextOffset + 72) : 0;
        var mapScale = hasCompassContext ? ReadSingle(snapshot, ContextOffset + 76) : 0;
        var processId = hasCompassContext ? ReadUInt32(snapshot, ContextOffset + 80) : 0;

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
            processId);
    }

    private static uint ReadUInt32(ReadOnlySpan<byte> source, int offset) =>
        BinaryPrimitives.ReadUInt32LittleEndian(source.Slice(offset, sizeof(uint)));

    private static ushort ReadUInt16(ReadOnlySpan<byte> source, int offset) =>
        BinaryPrimitives.ReadUInt16LittleEndian(source.Slice(offset, sizeof(ushort)));

    private static float ReadSingle(ReadOnlySpan<byte> source, int offset) =>
        BitConverter.Int32BitsToSingle(BinaryPrimitives.ReadInt32LittleEndian(source.Slice(offset, sizeof(float))));

    private void EnsureOpen()
    {
        if (_mapping is not null)
        {
            return;
        }

        _mapping = MemoryMappedFile.OpenExisting("MumbleLink", MemoryMappedFileRights.Read);
        _view = _mapping.CreateViewAccessor(0, 0, MemoryMappedFileAccess.Read);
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
