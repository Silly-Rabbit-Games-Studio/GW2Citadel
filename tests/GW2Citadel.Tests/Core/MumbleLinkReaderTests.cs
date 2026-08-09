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

    private static void WriteSingle(byte[] buffer, int offset, float value) =>
        Buffer.BlockCopy(BitConverter.GetBytes(value), 0, buffer, offset, sizeof(float));
}
