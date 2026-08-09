using System;
using GW2Citadel.Core;
using Xunit;

namespace GW2Citadel.Tests.Core;

public sealed class MumbleLinkReaderTests
{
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
    public void ParseSnapshotReadsCompassContext()
    {
        var snapshot = new byte[1364];
        WriteUInt32(snapshot, 0, 2);
        WriteUInt32(snapshot, 4, 99);
        WriteUInt32(snapshot, 1104, 84);
        WriteUInt32(snapshot, 1108 + 48, 4);
        WriteUInt16(snapshot, 1108 + 52, 300);
        WriteUInt16(snapshot, 1108 + 54, 250);
        WriteSingle(snapshot, 1108 + 56, 1.25f);
        WriteSingle(snapshot, 1108 + 68, 204489f);
        WriteUInt32(snapshot, 1108 + 80, 42);

        MumbleState state = MumbleLinkReader.ParseSnapshot(snapshot);

        Assert.Equal((ushort)300, state.CompassWidth);
        Assert.Equal((ushort)250, state.CompassHeight);
        Assert.Equal(1.25f, state.CompassRotation);
        Assert.Equal(204489f, state.MapCenterX);
        Assert.Equal(42u, state.ProcessId);
        Assert.True(state.IsCompassTopRight);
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

    private static void WriteUInt32(byte[] buffer, int offset, uint value) =>
        Buffer.BlockCopy(BitConverter.GetBytes(value), 0, buffer, offset, sizeof(uint));

    private static void WriteInt32(byte[] buffer, int offset, int value) =>
        Buffer.BlockCopy(BitConverter.GetBytes(value), 0, buffer, offset, sizeof(int));

    private static void WriteUInt16(byte[] buffer, int offset, ushort value) =>
        Buffer.BlockCopy(BitConverter.GetBytes(value), 0, buffer, offset, sizeof(ushort));

    private static void WriteSingle(byte[] buffer, int offset, float value) =>
        Buffer.BlockCopy(BitConverter.GetBytes(value), 0, buffer, offset, sizeof(float));
}
