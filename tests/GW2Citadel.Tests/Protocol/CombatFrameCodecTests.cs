using GW2Citadel.Protocol;
using Xunit;

namespace GW2Citadel.Tests.Protocol;

public sealed class CombatFrameCodecTests
{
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

    [Theory]
    [InlineData((byte)1)]
    [InlineData(byte.MaxValue)]
    public void EncodeRejectsUnsupportedProtocolVersions(byte protocolVersion)
    {
        var input = new CombatEnvelope(protocolVersion, 42, CombatMessageKind.CombatEvent, Array.Empty<byte>());

        Assert.Throws<ArgumentOutOfRangeException>(() => CombatFrameCodec.Encode(input));
    }

    [Theory]
    [InlineData((byte)1)]
    [InlineData(byte.MaxValue)]
    public void DecodeRejectsUnsupportedProtocolVersions(byte protocolVersion)
    {
        byte[] frame = CombatFrameCodec.Encode(
            new CombatEnvelope(2, 42, CombatMessageKind.CombatEvent, Array.Empty<byte>()));
        frame[4] = protocolVersion;

        Assert.False(CombatFrameCodec.TryDecode(frame, out _, out var reason));
        Assert.Equal("unsupported protocol version", reason);
    }
}
