namespace GW2Citadel.Protocol;

public enum CombatMessageKind : byte
{
    Hello = 1,
    Agent = 2,
    CombatEvent = 3,
    Reset = 4,
    Closing = 5
}

public sealed record CombatEnvelope(
    byte ProtocolVersion,
    ulong Sequence,
    CombatMessageKind Kind,
    ReadOnlyMemory<byte> Payload);
