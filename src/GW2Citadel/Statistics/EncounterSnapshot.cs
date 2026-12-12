using System;
using System.Collections.Generic;

namespace GW2Citadel.Statistics;

public sealed record CombatStat(
    ulong AgentId, string Player, string Profession, string Target, long Damage, double Dps);

public sealed record HealingStat(
    ulong AgentId, string Player, string Target, string Profession, string Skill, long Healing, double Hps, int Revives);

public sealed record BoonStat(
    ulong AgentId, string Player, string Profession,
    double Quickness, double Alacrity, double Might, double Protection,
    double Fury, double Regeneration, double Resolution, double Vigor,
    double Stability, double Aegis, double Swiftness, double Resistance);

public sealed record NpcStat(ulong AgentId, string Name, string Type, long DamageTaken);

public sealed record EncounterSnapshot(
    IReadOnlyList<ActorIdentity> Agents,
    IReadOnlyList<CombatStat> Combat,
    IReadOnlyList<HealingStat> Healing,
    IReadOnlyList<BoonStat> Boons,
    IReadOnlyList<NpcStat> Npcs,
    IReadOnlyList<NpcStat> Siege,
    DateTimeOffset? StartedAt,
    DateTimeOffset? LastActivityAt,
    TimeSpan Duration)
{
    public IReadOnlyList<RealTimeEntry> RealTime { get; init; } = Array.Empty<RealTimeEntry>();

    /// <summary>Boons players have right now (seconds left, or stacks for Might/Stability).</summary>
    public IReadOnlyList<BoonStat> LiveBoons { get; init; } = Array.Empty<BoonStat>();
}
