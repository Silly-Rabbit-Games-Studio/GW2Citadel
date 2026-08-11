using System;

namespace GW2Citadel.Statistics;

public enum NormalizedEventKind
{
    Connection,
    Agent,
    GroupJoin,
    GroupUpdate,
    GroupLeave,
    Damage,
    Healing,
    Boon,
    Context,
    ParseError,
    Reset
}

public sealed record NormalizedActor(
    ulong Id,
    string DisplayName,
    uint Profession,
    uint Elite,
    uint Team,
    bool IsSelf,
    ushort InstanceId,
    ushort MasterInstanceId);

public sealed record NormalizedCombatEvent(
    NormalizedEventKind Kind,
    string Source,
    DateTimeOffset ReceivedAt,
    long ProviderTime,
    NormalizedActor? Actor = null,
    NormalizedActor? Target = null,
    uint SkillId = 0,
    string SkillName = "",
    long Amount = 0,
    long DurationMilliseconds = 0,
    byte StateChange = 0,
    string Status = "");
