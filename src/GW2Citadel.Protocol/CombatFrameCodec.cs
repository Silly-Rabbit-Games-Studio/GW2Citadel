using System.Buffers.Binary;

namespace GW2Citadel.Protocol;

public static class CombatFrameCodec
{
    public const int MaximumFrameBytes = 65_536;
    private const int HeaderBytes = 18;
    private const byte SupportedProtocolVersion = 2;

    public static byte[] Encode(CombatEnvelope value)
    {
        if (value.ProtocolVersion != SupportedProtocolVersion)
            throw new ArgumentOutOfRangeException(nameof(value));

        int length = checked(HeaderBytes + value.Payload.Length);
        if (length > MaximumFrameBytes)
            throw new ArgumentOutOfRangeException(nameof(value));

        byte[] frame = new byte[length];
        "GWC2"u8.CopyTo(frame);
        frame[4] = value.ProtocolVersion;
        frame[5] = (byte)value.Kind;
        BinaryPrimitives.WriteUInt64LittleEndian(frame.AsSpan(6, 8), value.Sequence);
        BinaryPrimitives.WriteUInt32LittleEndian(frame.AsSpan(14, 4), (uint)value.Payload.Length);
        value.Payload.Span.CopyTo(frame.AsSpan(HeaderBytes));
        return frame;
    }

    public static bool TryDecode(ReadOnlySpan<byte> frame, out CombatEnvelope value, out string reason)
    {
        value = new(0, 0, 0, ReadOnlyMemory<byte>.Empty);
        reason = "";
        if (frame.Length > MaximumFrameBytes)
        {
            reason = "frame exceeds 65536 bytes";
            return false;
        }

        if (frame.Length < 4 || !frame[..4].SequenceEqual("GWC2"u8))
        {
            reason = "invalid frame magic";
            return false;
        }

        if (frame.Length < HeaderBytes)
        {
            reason = "truncated frame header";
            return false;
        }

        if (frame[4] != SupportedProtocolVersion)
        {
            reason = "unsupported protocol version";
            return false;
        }

        var kind = (CombatMessageKind)frame[5];
        if (!Enum.IsDefined(kind))
        {
            reason = "unknown message kind";
            return false;
        }

        uint payloadLength = BinaryPrimitives.ReadUInt32LittleEndian(frame.Slice(14, 4));
        if (payloadLength != frame.Length - HeaderBytes)
        {
            reason = "payload length mismatch";
            return false;
        }

        value = new(
            frame[4],
            BinaryPrimitives.ReadUInt64LittleEndian(frame.Slice(6, 8)),
            kind,
            frame[HeaderBytes..].ToArray());
        return true;
    }
}
