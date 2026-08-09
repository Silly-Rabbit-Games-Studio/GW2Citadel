using System;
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
    public void ParseSnapshotLeavesCompassContextAtDefaultsWhenContextIs83Bytes()
    {
        var snapshot = new byte[SnapshotLength];
        WriteUInt32(snapshot, 0, 2);
        WriteUInt32(snapshot, 4, 99);
        WriteUInt32(snapshot, ContextLengthOffset, 83);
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

        Assert.Equal(0u, state.UiState);
        Assert.Equal((ushort)0, state.CompassWidth);
        Assert.Equal((ushort)0, state.CompassHeight);
        Assert.Equal(0f, state.CompassRotation);
        Assert.Equal(0f, state.PlayerContinentX);
        Assert.Equal(0f, state.PlayerContinentY);
        Assert.Equal(0f, state.MapCenterX);
        Assert.Equal(0f, state.MapCenterY);
        Assert.Equal(0f, state.MapScale);
        Assert.Equal(0u, state.ProcessId);
        Assert.False(state.IsCompassTopRight);
        Assert.False(state.GameHasFocus);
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
