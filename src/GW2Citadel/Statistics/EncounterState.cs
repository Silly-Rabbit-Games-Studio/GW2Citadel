using System;
using System.Collections.Generic;
using System.Linq;
using GW2Citadel.Core;

namespace GW2Citadel.Statistics;

public sealed class EncounterState
{
    private static readonly string[] BoonNames =
    {
        "Quickness", "Alacrity", "Might", "Protection", "Fury", "Regeneration",
        "Resolution", "Vigor", "Stability", "Aegis", "Swiftness", "Resistance"
    };

    private readonly ActorIdentityResolver _identityResolver = new();
    private readonly Dictionary<ulong, NormalizedActor> _observations = new();
    private readonly Dictionary<ulong, ActorIdentity> _identities = new();
    private readonly Dictionary<ushort, ulong> _instances = new();
    private readonly Dictionary<ulong, (long Amount, string Target)> _damage = new();
    private readonly Dictionary<(ulong Healer, ulong Target), (long Amount, string Skill)> _healing = new();
    private readonly Dictionary<(ulong Agent, string Boon), long> _boons = new();
    private readonly Dictionary<ulong, long> _npcDamage = new();
    private readonly RealTimeFeed _realTime = new();
    private readonly LiveBoonTracker _liveBoons = new();
    private long? _firstProviderTime;
    private long? _lastProviderTime;

    public DateTimeOffset? StartedAt { get; private set; }
    public DateTimeOffset? LastActivityAt { get; private set; }

    public void Apply(NormalizedCombatEvent record)
    {
        if (record.Kind == NormalizedEventKind.Reset)
        {
            Reset(record.ReceivedAt);
            return;
        }

        _realTime.Append(record);

        Register(record.Actor);
        Register(record.Target);

        switch (record.Kind)
        {
            case NormalizedEventKind.Damage when record.Amount > 0 && record.Actor is not null:
                AddDamage(record);
                Touch(record);
                break;
            case NormalizedEventKind.Healing when record.Amount > 0:
                AddHealing(record);
                Touch(record);
                break;
            case NormalizedEventKind.Boon when record.DurationMilliseconds > 0 && record.Target is not null:
                AddBoon(record);
                ActorIdentity boonTarget = Identity(record.Target.Id);
                _liveBoons.Apply(record.Target.Id, boonTarget.DisplayName,
                    ProfessionFor(record.Target.Id, boonTarget), record.SkillId, record.SkillName,
                    TimeSpan.FromMilliseconds(record.DurationMilliseconds), record.ReceivedAt);
                Touch(record);
                break;
            case NormalizedEventKind.BoonRemove when record.Target is not null:
                _liveBoons.Remove(record.Target.Id, record.SkillId, record.SkillName, record.Amount,
                    TimeSpan.FromMilliseconds(Math.Max(0, record.DurationMilliseconds)), record.ReceivedAt);
                break;
        }
    }

    public bool ShouldReset(DateTimeOffset now, TimeSpan timeout) =>
        LastActivityAt is not null && now - LastActivityAt.Value >= timeout;

    public void Reset(DateTimeOffset at)
    {
        _observations.Clear();
        _identities.Clear();
        _instances.Clear();
        _damage.Clear();
        _healing.Clear();
        _boons.Clear();
        _npcDamage.Clear();
        _realTime.Clear();
        _firstProviderTime = null;
        _lastProviderTime = null;
        StartedAt = null;
        LastActivityAt = null;
    }

    public void ClearRealTime() => _realTime.Clear();

    public EncounterSnapshot CreateSnapshot(DateTimeOffset? now = null)
    {
        double seconds = Math.Max(1, Duration.TotalSeconds);
        var combat = _damage
            .Select(pair =>
            {
                ActorIdentity identity = Identity(pair.Key);
                return new CombatStat(
                    pair.Key,
                    identity.DisplayName,
                    ProfessionFor(pair.Key, identity),
                    pair.Value.Target,
                    pair.Value.Amount,
                    pair.Value.Amount / seconds);
            })
            .OrderByDescending(x => x.Damage)
            .ToArray();
        var healing = _healing
            .Select(pair =>
            {
                // Healer 0 = an older add-on that only reports the local player's own heals.
                ActorIdentity healer = Identity(pair.Key.Healer);
                return new HealingStat(
                    pair.Key.Healer,
                    pair.Key.Healer == 0 ? "You" : healer.DisplayName,
                    Identity(pair.Key.Target).DisplayName,
                    pair.Key.Healer == 0 ? string.Empty : ProfessionFor(pair.Key.Healer, healer),
                    pair.Value.Skill,
                    pair.Value.Amount,
                    pair.Value.Amount / seconds,
                    0);
            })
            .OrderByDescending(x => x.Healing)
            .ToArray();
        var boonAgents = _boons.Keys.Select(x => x.Agent).Distinct().ToArray();
        var boons = boonAgents.Select(id =>
        {
            ActorIdentity identity = Identity(id);
            double Value(string name, double cap) =>
                Math.Min(cap, _boons.GetValueOrDefault((id, name)) / (seconds * 10d));
            return new BoonStat(
                id, identity.DisplayName, ProfessionFor(id, identity),
                Value(BoonNames[0], 100), Value(BoonNames[1], 100), Value(BoonNames[2], 25),
                Value(BoonNames[3], 100), Value(BoonNames[4], 100), Value(BoonNames[5], 100),
                Value(BoonNames[6], 100), Value(BoonNames[7], 100), Value(BoonNames[8], 25),
                Value(BoonNames[9], 100), Value(BoonNames[10], 100), Value(BoonNames[11], 100));
        }).OrderBy(x => x.Player).ToArray();
        var npcs = _npcDamage.Select(pair =>
        {
            ActorIdentity identity = Identity(pair.Key);
            return new NpcStat(pair.Key, identity.DisplayName, identity.Profession, pair.Value);
        }).ToArray();

        return new EncounterSnapshot(
            _identities.Values.OrderBy(x => x.DisplayName).ToArray(),
            combat,
            healing,
            boons,
            npcs.Where(x => x.Type != "WvW Siege").OrderByDescending(x => x.DamageTaken).ToArray(),
            npcs.Where(x => x.Type == "WvW Siege").OrderByDescending(x => x.DamageTaken).ToArray(),
            StartedAt,
            LastActivityAt,
            Duration)
        {
            RealTime = _realTime.Snapshot(),
            LiveBoons = _liveBoons.Snapshot(now ?? DateTimeOffset.UtcNow)
        };
    }

    private TimeSpan Duration =>
        _firstProviderTime is not null && _lastProviderTime is not null
            ? TimeSpan.FromMilliseconds(Math.Max(0, _lastProviderTime.Value - _firstProviderTime.Value))
            : TimeSpan.Zero;

    private void AddDamage(NormalizedCombatEvent record)
    {
        ulong actorId = record.Actor!.Id;
        string target = record.Target is null ? "NPC/Enemy" : Identity(record.Target.Id).DisplayName;
        var previous = _damage.GetValueOrDefault(actorId);
        _damage[actorId] = (previous.Amount + record.Amount, target);
        if (record.Target is not null)
        {
            ActorIdentity targetIdentity = Identity(record.Target.Id);
            if (targetIdentity.Kind is ActorKind.Npc or ActorKind.Siege)
                _npcDamage[record.Target.Id] = _npcDamage.GetValueOrDefault(record.Target.Id) + record.Amount;
        }
    }

    private void AddHealing(NormalizedCombatEvent record)
    {
        ulong target = record.Target?.Id ?? record.Actor?.Id ?? 0;
        if (target == 0)
            return;
        var key = (record.Actor?.Id ?? 0, target);
        var previous = _healing.GetValueOrDefault(key);
        _healing[key] = (
            previous.Amount + record.Amount,
            string.IsNullOrWhiteSpace(record.SkillName) ? previous.Skill ?? "Healing effect" : record.SkillName);
    }

    private void AddBoon(NormalizedCombatEvent record)
    {
        if (LiveBoonTracker.Canonical(record.SkillId, record.SkillName) is not { } canonical)
            return;
        var key = (record.Target!.Id, canonical);
        _boons[key] = _boons.GetValueOrDefault(key) + record.DurationMilliseconds;
    }

    private void Touch(NormalizedCombatEvent record)
    {
        StartedAt ??= record.ReceivedAt;
        LastActivityAt = record.ReceivedAt;
        _firstProviderTime = _firstProviderTime is null
            ? record.ProviderTime
            : Math.Min(_firstProviderTime.Value, record.ProviderTime);
        _lastProviderTime = _lastProviderTime is null
            ? record.ProviderTime
            : Math.Max(_lastProviderTime.Value, record.ProviderTime);
    }

    private void Register(NormalizedActor? actor)
    {
        if (actor is null || actor.Id == 0)
            return;
        _observations[actor.Id] = actor;
        if (actor.IsSelf && actor.Team != 0)
            _identityResolver.SetLocalTeam(actor.Team);
        var observation = new AgentObservation(
            actor.Id,
            actor.InstanceId,
            actor.DisplayName,
            actor.Profession,
            actor.Elite,
            actor.Team,
            actor.IsSelf,
            actor.Profession is < 1 or > 9,
            actor.MasterInstanceId);
        _identities[actor.Id] = _identityResolver.Resolve(observation);
        if (actor.InstanceId != 0)
            _instances[actor.InstanceId] = actor.Id;
    }

    private ActorIdentity Identity(ulong id) =>
        _identities.TryGetValue(id, out ActorIdentity? value)
            ? value
            : new ActorIdentity(id, "Unknown", "Unknown", ActorKind.Npc, false);

    private string ProfessionFor(ulong id, ActorIdentity identity)
    {
        if (identity.Kind != ActorKind.Pet || !_observations.TryGetValue(id, out NormalizedActor? actor))
            return identity.Profession;
        if (actor.MasterInstanceId == 0 || !_instances.TryGetValue(actor.MasterInstanceId, out ulong ownerId))
            return identity.Profession;
        ActorIdentity owner = Identity(ownerId);
        return $"NPC Pet/Summon - {owner.Profession}";
    }
}
