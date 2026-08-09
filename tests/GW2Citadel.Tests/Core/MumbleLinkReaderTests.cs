using System;
using System.IO.MemoryMappedFiles;
using System.Text;
using GW2Citadel.Core;
using Xunit;

namespace GW2Citadel.Tests.Core;

public sealed class MumbleLinkReaderTests
{
    private const int SnapshotLength = 1364;
    private const int ContextLengthOffset = 1104;
    private const int ContextOffset = 1108;
    private const int UiStateContextOffset = 48;
    private const int CompassWidthContextOffset = 52;
    private const int CompassHeightContextOffset = 54;
    private const int CompassRotationContextOffset = 56;
    private const int PlayerContinentXContextOffset = 60;
    private const int PlayerContinentYContextOffset = 64;
    private const int MapCenterXContextOffset = 68;
    private const int MapCenterYContextOffset = 72;
    private const int MapScaleContextOffset = 76;
    private const int ProcessIdContextOffset = 80;
    private const int MapTypeContextOffset = 32;
    private const int ShardIdContextOffset = 36;
    private const int InstanceIdContextOffset = 40;
    private const int BuildIdContextOffset = 44;

    [Fact]
    public void TryReadCreatesAndRetainsCompleteMappingWithoutAnotherConsumer()
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        string mappingName = $"GW2Citadel-MumbleLink-{Guid.NewGuid():N}";
        using var reader = new MumbleLinkReader(mappingName);

        Assert.False(reader.TryRead().IsConnected);

        using MemoryMappedFile publisher = MemoryMappedFile.OpenExisting(
            mappingName,
            MemoryMappedFileRights.ReadWrite);
        using MemoryMappedViewAccessor tail = publisher.CreateViewAccessor(
            MumbleLinkReader.CompleteMappingLength - 1,
            1,
            MemoryMappedFileAccess.ReadWrite);
        tail.Write(0, (byte)0x5a);

        Assert.Equal((byte)0x5a, tail.ReadByte(0));
    }

    [Fact]
    public void TryReadDisconnectsImmediatelyWhenPublishedProcessExits()
    {
        string mappingName = $"GW2Citadel-MumbleLink-{Guid.NewGuid():N}";
        bool processAlive = true;
        using var reader = new MumbleLinkReader(
            mappingName,
            processIsAlive: _ => processAlive);
        Assert.False(reader.TryRead().IsConnected);
        using MemoryMappedFile publisher = MemoryMappedFile.OpenExisting(
            mappingName,
            MemoryMappedFileRights.ReadWrite);
        using MemoryMappedViewAccessor view = publisher.CreateViewAccessor(
            0,
            SnapshotLength,
            MemoryMappedFileAccess.ReadWrite);
        byte[] snapshot = LiveSnapshot(uiTick: 10, processId: 4242);
        view.WriteArray(0, snapshot, 0, snapshot.Length);

        Assert.True(reader.TryRead().IsConnected);
        processAlive = false;

        Assert.False(reader.TryRead().IsConnected);
    }

    [Fact]
    public void TryReadDisconnectsFrozenTickUntilPublisherAdvancesIt()
    {
        string mappingName = $"GW2Citadel-MumbleLink-{Guid.NewGuid():N}";
        var time = new ManualTimeProvider();
        using var reader = new MumbleLinkReader(
            mappingName,
            time,
            staleAfter: TimeSpan.FromSeconds(1),
            processIsAlive: _ => true);
        Assert.False(reader.TryRead().IsConnected);
        using MemoryMappedFile publisher = MemoryMappedFile.OpenExisting(
            mappingName,
            MemoryMappedFileRights.ReadWrite);
        using MemoryMappedViewAccessor view = publisher.CreateViewAccessor(
            0,
            SnapshotLength,
            MemoryMappedFileAccess.ReadWrite);
        byte[] snapshot = LiveSnapshot(uiTick: 10, processId: 4242);
        view.WriteArray(0, snapshot, 0, snapshot.Length);
        Assert.True(reader.TryRead().IsConnected);

        time.Advance(TimeSpan.FromSeconds(1));
        Assert.False(reader.TryRead().IsConnected);
        Assert.False(reader.TryRead().IsConnected);

        WriteUInt32(snapshot, 4, 11);
        view.WriteArray(0, snapshot, 0, snapshot.Length);
        Assert.True(reader.TryRead().IsConnected);
    }

    [Fact]
    public void ParseSnapshotReadsPositionFacingTickAndMap()
    {
        var snapshot = new byte[1364];
        WriteUInt32(snapshot, 0, 2);
        WriteUInt32(snapshot, 4, 99);
        WriteSingle(snapshot, 8, 1f);
        WriteSingle(snapshot, 12, 2f);
        WriteSingle(snapshot, 16, 3f);
        WriteSingle(snapshot, 20, 0f);
        WriteSingle(snapshot, 24, 0f);
        WriteSingle(snapshot, 28, 1f);
        WriteUInt32(snapshot, 1104, 32);
        WriteInt32(snapshot, 1108 + 28, 38);

        var state = MumbleLinkReader.ParseSnapshot(snapshot);

        Assert.True(state.IsConnected);
        Assert.Equal((uint)99, state.UiTick);
        Assert.Equal(38, state.MapId);
        Assert.Equal(1f, state.AvatarPosition.X);
        Assert.Equal(2f, state.AvatarPosition.Y);
        Assert.Equal(3f, state.AvatarPosition.Z);
        Assert.Equal(0f, state.AvatarFront.X);
        Assert.Equal(0f, state.AvatarFront.Y);
        Assert.Equal(1f, state.AvatarFront.Z);
    }

    [Fact]
    public void ParseSnapshotReadsCompleteBaseLocationIdentity()
    {
        var snapshot = new byte[SnapshotLength];
        WriteUInt32(snapshot, 0, 2);
        WriteUInt32(snapshot, 4, 99);
        WriteUInt32(snapshot, ContextLengthOffset, 48);
        WriteInt32(snapshot, ContextOffset + 28, 38);
        WriteUInt32(snapshot, ContextOffset + MapTypeContextOffset, 11);
        WriteUInt32(snapshot, ContextOffset + ShardIdContextOffset, 7001);
        WriteUInt32(snapshot, ContextOffset + InstanceIdContextOffset, 91);
        WriteUInt32(snapshot, ContextOffset + BuildIdContextOffset, 160000);
        WriteUInt32(snapshot, ContextOffset + ProcessIdContextOffset, 4242);

        MumbleState state = MumbleLinkReader.ParseSnapshot(snapshot);

        Assert.Equal(11u, state.MapType);
        Assert.Equal(7001u, state.ShardId);
        Assert.Equal(91u, state.InstanceId);
        Assert.Equal(160000u, state.BuildId);
        Assert.True(state.IsCompetitiveMap);
        Assert.Equal(new MumbleLocationKey(4242, 38, 7001, 91), state.LocationKey);
    }

    [Fact]
    public void ParseSnapshotReadsActiveCommanderFromIdentityJson()
    {
        byte[] snapshot = LiveSnapshot(uiTick: 99, processId: 4242);
        byte[] identity = Encoding.Unicode.GetBytes(
            "{\"name\":\"Semimira\",\"commander\":true}\0");
        Buffer.BlockCopy(identity, 0, snapshot, 592, identity.Length);

        MumbleState state = MumbleLinkReader.ParseSnapshot(snapshot);

        Assert.True(state.IsCommander);
    }

    [Fact]
    public void ParseSnapshotReadsCompassContext()
    {
        var snapshot = new byte[SnapshotLength];
        WriteUInt32(snapshot, 0, 2);
        WriteUInt32(snapshot, 4, 99);
        WriteUInt32(snapshot, ContextLengthOffset, 84);
        WriteUInt32(snapshot, ContextOffset + UiStateContextOffset, 20);
        WriteUInt16(snapshot, ContextOffset + CompassWidthContextOffset, 300);
        WriteUInt16(snapshot, ContextOffset + CompassHeightContextOffset, 250);
        WriteSingle(snapshot, ContextOffset + CompassRotationContextOffset, 1.25f);
        WriteSingle(snapshot, ContextOffset + PlayerContinentXContextOffset, 123.5f);
        WriteSingle(snapshot, ContextOffset + PlayerContinentYContextOffset, -45.25f);
        WriteSingle(snapshot, ContextOffset + MapCenterXContextOffset, 204489f);
        WriteSingle(snapshot, ContextOffset + MapCenterYContextOffset, 98765f);
        WriteSingle(snapshot, ContextOffset + MapScaleContextOffset, 1.5f);
        WriteUInt32(snapshot, ContextOffset + ProcessIdContextOffset, 42);

        MumbleState state = MumbleLinkReader.ParseSnapshot(snapshot);

        Assert.Equal((ushort)300, state.CompassWidth);
        Assert.Equal((ushort)250, state.CompassHeight);
        Assert.Equal(1.25f, state.CompassRotation);
        Assert.Equal(123.5f, state.PlayerContinentX);
        Assert.Equal(-45.25f, state.PlayerContinentY);
        Assert.Equal(204489f, state.MapCenterX);
        Assert.Equal(98765f, state.MapCenterY);
        Assert.Equal(1.5f, state.MapScale);
        Assert.Equal(42u, state.ProcessId);
        Assert.True(state.IsCompassTopRight);
        Assert.True(state.GameHasFocus);
    }

    [Fact]
    public void ParseSnapshotReadsFixedCompassExtensionWhenContextPrefixIs48Bytes()
    {
        var snapshot = new byte[SnapshotLength];
        WriteUInt32(snapshot, 0, 2);
        WriteUInt32(snapshot, 4, 99);
        WriteUInt32(snapshot, ContextLengthOffset, 48);
        WriteUInt32(snapshot, ContextOffset + UiStateContextOffset, 20);
        WriteUInt16(snapshot, ContextOffset + CompassWidthContextOffset, 300);
        WriteUInt16(snapshot, ContextOffset + CompassHeightContextOffset, 250);
        WriteSingle(snapshot, ContextOffset + CompassRotationContextOffset, 1.25f);
        WriteSingle(snapshot, ContextOffset + PlayerContinentXContextOffset, 123.5f);
        WriteSingle(snapshot, ContextOffset + PlayerContinentYContextOffset, -45.25f);
        WriteSingle(snapshot, ContextOffset + MapCenterXContextOffset, 204489f);
        WriteSingle(snapshot, ContextOffset + MapCenterYContextOffset, 98765f);
        WriteSingle(snapshot, ContextOffset + MapScaleContextOffset, 1.5f);
        WriteUInt32(snapshot, ContextOffset + ProcessIdContextOffset, 42);

        MumbleState state = MumbleLinkReader.ParseSnapshot(snapshot);

        Assert.Equal(20u, state.UiState);
        Assert.Equal((ushort)300, state.CompassWidth);
        Assert.Equal((ushort)250, state.CompassHeight);
        Assert.Equal(1.25f, state.CompassRotation);
        Assert.Equal(123.5f, state.PlayerContinentX);
        Assert.Equal(-45.25f, state.PlayerContinentY);
        Assert.Equal(204489f, state.MapCenterX);
        Assert.Equal(98765f, state.MapCenterY);
        Assert.Equal(1.5f, state.MapScale);
        Assert.Equal(42u, state.ProcessId);
        Assert.True(state.IsCompassTopRight);
        Assert.True(state.GameHasFocus);
    }

    [Fact]
    public void ParseSnapshotRejectsImplausibleFixedExtensionValues()
    {
        var snapshot = new byte[SnapshotLength];
        WriteUInt32(snapshot, 0, 2);
        WriteUInt32(snapshot, 4, 99);
        WriteUInt32(snapshot, ContextLengthOffset, 84);
        WriteUInt16(snapshot, ContextOffset + CompassWidthContextOffset, ushort.MaxValue);
        WriteUInt16(snapshot, ContextOffset + CompassHeightContextOffset, 99);
        WriteSingle(snapshot, ContextOffset + CompassRotationContextOffset, float.NaN);
        WriteSingle(snapshot, ContextOffset + PlayerContinentXContextOffset, float.PositiveInfinity);
        WriteSingle(snapshot, ContextOffset + PlayerContinentYContextOffset, float.NegativeInfinity);
        WriteSingle(snapshot, ContextOffset + MapCenterXContextOffset, float.NaN);
        WriteSingle(snapshot, ContextOffset + MapCenterYContextOffset, float.PositiveInfinity);
        WriteSingle(snapshot, ContextOffset + MapScaleContextOffset, -1f);
        WriteUInt32(snapshot, ContextOffset + ProcessIdContextOffset, uint.MaxValue);

        MumbleState state = MumbleLinkReader.ParseSnapshot(snapshot);

        Assert.Equal((ushort)0, state.CompassWidth);
        Assert.Equal((ushort)0, state.CompassHeight);
        Assert.Equal(0f, state.CompassRotation);
        Assert.Equal(0f, state.PlayerContinentX);
        Assert.Equal(0f, state.PlayerContinentY);
        Assert.Equal(0f, state.MapCenterX);
        Assert.Equal(0f, state.MapCenterY);
        Assert.Equal(0f, state.MapScale);
        Assert.Equal(0u, state.ProcessId);
    }

    [Fact]
    public void ParseSnapshotRejectsMapIdWhenContextIsTooShort()
    {
        var snapshot = new byte[1364];
        WriteUInt32(snapshot, 0, 2);
        WriteUInt32(snapshot, 4, 1);
        WriteUInt32(snapshot, 1104, 31);
        WriteInt32(snapshot, 1108 + 28, 38);

        Assert.Equal(0, MumbleLinkReader.ParseSnapshot(snapshot).MapId);
    }

    [Fact]
    public void ParseSnapshotReturnsDisconnectedForTruncatedData()
    {
        Assert.False(MumbleLinkReader.ParseSnapshot(new byte[32]).IsConnected);
    }

    [Fact]
    public void ConnectedSnapshotFailsClosedWhenGameProcessIsNotRunning()
    {
        MumbleState connected = MumbleLinkReader.ParseSnapshot(LiveSnapshot(10, 4242));

        MumbleState stopped = connected.RequireRunningGame(gameRunning: false);

        Assert.True(connected.IsConnected);
        Assert.False(stopped.IsConnected);
    }

    private static void WriteUInt32(byte[] buffer, int offset, uint value) =>
        Buffer.BlockCopy(BitConverter.GetBytes(value), 0, buffer, offset, sizeof(uint));

    private static void WriteInt32(byte[] buffer, int offset, int value) =>
        Buffer.BlockCopy(BitConverter.GetBytes(value), 0, buffer, offset, sizeof(int));

    private static void WriteUInt16(byte[] buffer, int offset, ushort value) =>
        Buffer.BlockCopy(BitConverter.GetBytes(value), 0, buffer, offset, sizeof(ushort));

    private static void WriteSingle(byte[] buffer, int offset, float value) =>
        Buffer.BlockCopy(BitConverter.GetBytes(value), 0, buffer, offset, sizeof(float));

    private static byte[] LiveSnapshot(uint uiTick, uint processId)
    {
        var snapshot = new byte[SnapshotLength];
        WriteUInt32(snapshot, 0, 2);
        WriteUInt32(snapshot, 4, uiTick);
        WriteUInt32(snapshot, ContextLengthOffset, 48);
        WriteInt32(snapshot, ContextOffset + 28, 38);
        WriteUInt32(snapshot, ContextOffset + MapTypeContextOffset, 5);
        WriteUInt16(snapshot, ContextOffset + CompassWidthContextOffset, 300);
        WriteUInt16(snapshot, ContextOffset + CompassHeightContextOffset, 250);
        WriteSingle(snapshot, ContextOffset + MapScaleContextOffset, 1f);
        WriteUInt32(snapshot, ContextOffset + ProcessIdContextOffset, processId);
        return snapshot;
    }

    private sealed class ManualTimeProvider : TimeProvider
    {
        private DateTimeOffset _now = new(2026, 8, 9, 12, 0, 0, TimeSpan.Zero);

        public override DateTimeOffset GetUtcNow() => _now;

        public void Advance(TimeSpan amount) => _now += amount;
    }
}
