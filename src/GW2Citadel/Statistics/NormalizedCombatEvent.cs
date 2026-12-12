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
    Reset,
    // A boon was stripped, cleansed or ran out (Amount = arcDPS is_buffremove kind).
    BoonRemove
}

public sealed record NormalizedActor(
    ulong Id,
    string DisplayName,
    uint Profession,
    uint Elite,
    uint Team,
    bool IsSelf,
    ushort InstanceId,
    ushort MasterInstanceId)
{
    public ulong EventAgentId { get; init; }
    public ulong CallbackId { get; init; }
    public string AccountName { get; init; } = "";
    public ushort Subgroup { get; init; }
}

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
    string Status = "")
{
    public ulong CallbackId { get; init; }
    public ulong CallbackRevision { get; init; }
    public byte ContextKind { get; init; }
    public byte AgentChangeKind { get; init; }
    public ulong ContextSubgroup { get; init; }
    public uint BarrierDamage { get; init; }
    public long Sequence { get; init; }
}
