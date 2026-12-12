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

    // arcDPS buff skill ids, so boons are recognized even when no (or a non-English) skill name arrives.
    private static readonly IReadOnlyDictionary<uint, string> BoonIds = new Dictionary<uint, string>
    {
        [1187] = "Quickness", [30328] = "Alacrity", [740] = "Might", [717] = "Protection",
        [725] = "Fury", [718] = "Regeneration", [873] = "Resolution", [726] = "Vigor",
        [1122] = "Stability", [743] = "Aegis", [719] = "Swiftness", [26980] = "Resistance"
    };

    private readonly ActorIdentityResolver _identityResolver = new();
    private readonly Dictionary<ulong, NormalizedActor> _observations = new();
    private readonly Dictionary<ulong, ActorIdentity> _identities = new();
    private readonly Dictionary<ushort, ulong> _instances = new();
    private readonly Dictionary<ulong, (long Amount, string Target)> _damage = new();
    private readonly Dictionary<(ulong Healer, ulong Target), (long Amount, string Skill)> _healing = new();
    private readonly Dictionary<(ulong Agent, string Boon), long> _boons = new();
    // Boons up right now: per character and boon, when each stack runs out.
    // Might and Stability stack in intensity (parallel stacks); the others queue their duration.
    private readonly Dictionary<(ulong Agent, string Boon), List<DateTimeOffset>> _liveBoons = new();
    // Your party/squad, as arcDPS reports it (agent additions). Kept across fights; someone who
    // leaves stays on the meters until the fight they were in is reset.
    private readonly HashSet<ulong> _squad = new();
    private readonly HashSet<ulong> _leftSquad = new();
    private const byte AgentRemoval = 2;
    private const byte AgentTargetChange = 3;
    private static readonly HashSet<string> IntensityBoons = new(StringComparer.Ordinal) { "Might", "Stability" };
    public const byte BuffRemoveSingle = 71;
    public const byte BuffRemoveAll = 72;
    private readonly Dictionary<ulong, long> _npcDamage = new();
    private readonly RealTimeFeed _realTime = new();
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
        if (record.Kind == NormalizedEventKind.Agent && record.Actor is { Id: not 0 } member)
        {
            if (record.AgentChangeKind == AgentRemoval) _leftSquad.Add(member.Id);
            else if (record.AgentChangeKind != AgentTargetChange) { _squad.Add(member.Id); _leftSquad.Remove(member.Id); }
        }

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
            case NormalizedEventKind.Boon when record.StateChange is BuffRemoveSingle or BuffRemoveAll && record.Target is not null:
                RemoveBoon(record);
                break;
            case NormalizedEventKind.Boon when record.DurationMilliseconds > 0 && record.Target is not null:
                AddBoon(record);
                Touch(record);
                break;
        }
    }

    public bool ShouldReset(DateTimeOffset now, TimeSpan timeout) =>
        LastActivityAt is not null && now - LastActivityAt.Value >= timeout;

    public void Reset(DateTimeOffset at)
    {
        _squad.ExceptWith(_leftSquad);
        _leftSquad.Clear();
        _observations.Clear();
        _identities.Clear();
        _instances.Clear();
        _damage.Clear();
        _healing.Clear();
        _boons.Clear();
        _liveBoons.Clear();
        _npcDamage.Clear();
        _realTime.Clear();
        _firstProviderTime = null;
        _lastProviderTime = null;
        StartedAt = null;
        LastActivityAt = null;
    }

    public void ClearRealTime() => _realTime.Clear();

    public EncounterSnapshot CreateSnapshot()
    {
        double seconds = Math.Max(1, Duration.TotalSeconds);
        // ARC DAMAGE works like arcDPS: a pet's or summon's damage is added to its owner's row,
        // and players are listed (you, allies and enemy players; enemy summons fold into their enemy). NPCs and siege are not.
        var combat = _damage
            .GroupBy(pair => DamageOwner(pair.Key))
            .Where(group => IsListedOnDamageMeter(group.Key))
            .Select(group =>
            {
                ActorIdentity identity = Identity(group.Key);
                long amount = group.Sum(pair => pair.Value.Amount);
                string target = group.FirstOrDefault(pair => pair.Key == group.Key).Value.Target
                    ?? group.OrderByDescending(pair => pair.Value.Amount).First().Value.Target;
                return new CombatStat(
                    group.Key,
                    NameFor(group.Key, identity),
                    ProfessionFor(group.Key, identity),
                    target,
                    amount,
                    amount / seconds);
            })
            .OrderByDescending(x => x.Damage)
            .ToArray();
        var healing = _healing
            .Where(pair => pair.Key.Healer == 0 || IsInYourSquad(DamageOwner(pair.Key.Healer)))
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
        var boonAgents = _boons.Keys.Select(x => x.Agent).Distinct().Where(IsInYourSquad).ToArray();
        var boons = boonAgents.Select(id =>
        {
            ActorIdentity identity = Identity(id);
            // Uptime boons: % of the fight. Stacking boons (Might, Stability): average stacks.
            double Value(string name, double cap) =>
                Math.Min(cap, _boons.GetValueOrDefault((id, name)) / (seconds * (cap == 25 ? 1000d : 10d)));
            return new BoonStat(
                id, NameFor(id, identity), ProfessionFor(id, identity),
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
            ActiveBoons = ActiveBoonsAt(DateTimeOffset.UtcNow),
            LiveBoons = LiveBoonsAt(DateTimeOffset.UtcNow),
            SummonCombat = _damage
                .Where(pair => DamageOwner(pair.Key) != pair.Key && IsListedOnDamageMeter(DamageOwner(pair.Key)))
                .Select(pair =>
                {
                    ActorIdentity identity = Identity(pair.Key);
                    return new SummonCombatStat(
                        DamageOwner(pair.Key),
                        new CombatStat(pair.Key, NameFor(pair.Key, identity), ProfessionFor(pair.Key, identity),
                            pair.Value.Target, pair.Value.Amount, pair.Value.Amount / seconds));
                })
                .OrderByDescending(x => x.Stat.Damage)
                .ToArray()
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
        string? canonical = Canonical(record);
        if (canonical is null)
            return;
        var key = (record.Target!.Id, canonical);
        _boons[key] = _boons.GetValueOrDefault(key) + record.DurationMilliseconds;
        DateTimeOffset now = record.ReceivedAt;
        List<DateTimeOffset> stacks = LiveStacks(key, now);
        if (IntensityBoons.Contains(canonical) || stacks.Count == 0)
            stacks.Add(now.AddMilliseconds(record.DurationMilliseconds));
        else
            stacks[0] = (stacks[0] > now ? stacks[0] : now).AddMilliseconds(record.DurationMilliseconds);
    }

    // A boon was stripped or cleansed: take it off at once, and stop counting the time it no longer had.
    private void RemoveBoon(NormalizedCombatEvent record)
    {
        string? canonical = Canonical(record);
        if (canonical is null)
            return;
        var key = (record.Target!.Id, canonical);
        DateTimeOffset now = record.ReceivedAt;
        List<DateTimeOffset> stacks = LiveStacks(key, now);
        if (stacks.Count == 0)
            return;
        long lostMs = 0;
        if (record.StateChange == BuffRemoveAll)
        {
            lostMs = (long)stacks.Sum(x => (x - now).TotalMilliseconds);
            stacks.Clear();
        }
        else if (IntensityBoons.Contains(canonical))
        {
            DateTimeOffset first = stacks.Min();
            lostMs = (long)(first - now).TotalMilliseconds;
            stacks.Remove(first);
        }
        else
        {
            long remaining = (long)(stacks[0] - now).TotalMilliseconds;
            lostMs = record.DurationMilliseconds > 0 ? Math.Min(record.DurationMilliseconds, remaining) : remaining;
            stacks[0] = stacks[0].AddMilliseconds(-lostMs);
            if (stacks[0] <= now) stacks.Clear();
        }
        if (stacks.Count == 0) _liveBoons.Remove(key);
        _boons[key] = Math.Max(0, _boons.GetValueOrDefault(key) - Math.Max(0, lostMs));
    }

    private static string? Canonical(NormalizedCombatEvent record) =>
        BoonIds.TryGetValue(record.SkillId, out string? byId)
            ? byId
            : BoonNames.FirstOrDefault(x => x.Equals(record.SkillName, StringComparison.OrdinalIgnoreCase));

    private List<DateTimeOffset> LiveStacks((ulong Agent, string Boon) key, DateTimeOffset now)
    {
        if (!_liveBoons.TryGetValue(key, out List<DateTimeOffset>? stacks))
            _liveBoons[key] = stacks = new List<DateTimeOffset>();
        stacks.RemoveAll(x => x <= now);
        return stacks;
    }

    public IReadOnlySet<string> ActiveBoonsAt(DateTimeOffset now) =>
        _liveBoons.Where(pair => pair.Value.Any(x => x > now)).Select(pair => pair.Key.Boon).ToHashSet(StringComparer.Ordinal);

    // Who has which boon right now: stacks for Might/Stability, seconds left for the rest.
    public IReadOnlyList<LiveBoonStat> LiveBoonsAt(DateTimeOffset now) =>
        _liveBoons
            .Where(pair => pair.Value.Any(x => x > now) && IsInYourSquad(pair.Key.Agent))
            .GroupBy(pair => pair.Key.Agent)
            .Select(group =>
            {
                ActorIdentity identity = Identity(group.Key);
                var values = new Dictionary<string, double>(StringComparer.Ordinal);
                foreach (var pair in group)
                {
                    var up = pair.Value.Where(x => x > now).ToArray();
                    values[pair.Key.Boon] = IntensityBoons.Contains(pair.Key.Boon)
                        ? up.Length
                        : Math.Round((up.Max() - now).TotalSeconds, 1);
                }
                return new LiveBoonStat(group.Key, NameFor(group.Key, identity), ProfessionFor(group.Key, identity), values);
            })
            .OrderBy(x => x.Player)
            .ToArray();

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

    // Pets and summons of every profession (ranger pets, minions, clones, turrets, mechs, spirits...)
    // are tied to the player who owns them through arcDPS's master instance id.
    // Anything a player creates or uses counts: pets, minions, clones, spirits, turrets, mechs, gadgets
    // and player-manned siege. Summons of summons are followed up to the player at the top.
    private ActorIdentity? OwnerOf(ulong id, ActorIdentity identity)
    {
        ActorIdentity? owner = null;
        ulong current = id;
        for (int depth = 0; depth < 5; depth++)
        {
            ActorIdentity currentIdentity = depth == 0 ? identity : Identity(current);
            if (currentIdentity.Kind is ActorKind.Player or ActorKind.Enemy) break;
            if (!_observations.TryGetValue(current, out NormalizedActor? actor) || actor.MasterInstanceId == 0 ||
                !_instances.TryGetValue(actor.MasterInstanceId, out ulong ownerId) || ownerId == current || ownerId == id)
                break;
            owner = Identity(ownerId);
            current = ownerId;
        }
        return owner;
    }

    // A summon row names its owner, e.g. "Juvenile Bear (Brightwing)", so pets of different players never blur together.
    private string NameFor(ulong id, ActorIdentity identity) =>
        OwnerOf(id, identity) is { } owner ? $"{identity.DisplayName} ({owner.DisplayName})" : identity.DisplayName;

    // Summon damage goes to its owner, ally or enemy.
    private ulong DamageOwner(ulong id) =>
        OwnerOf(id, Identity(id)) is { } owner ? owner.AgentId : id;

    // The meters list you, your party/squad and enemy players. Other players on your side who aren't
    // in your party/squad (and their summons) are left out, like arcDPS.
    private bool IsListedOnDamageMeter(ulong id)
    {
        ActorIdentity identity = Identity(id);
        return identity.Kind == ActorKind.Enemy || IsInYourSquad(id);
    }

    private bool IsInYourSquad(ulong id) =>
        _squad.Contains(id) || (_observations.TryGetValue(id, out NormalizedActor? actor) && actor.IsSelf);

    private string ProfessionFor(ulong id, ActorIdentity identity) =>
        OwnerOf(id, identity) is { } owner ? $"NPC Pet/Summon - {owner.Profession}" : identity.Profession;
}
