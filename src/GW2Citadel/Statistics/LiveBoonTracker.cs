using System;
using System.Collections.Generic;
using System.Linq;

namespace GW2Citadel.Statistics;

/// <summary>
/// Which boons each player has right now. Players show up when they gain a boon and
/// drop off as soon as their last boon runs out or is stripped. Duration boons report
/// seconds left; Might and Stability report stacks. Not cleared between encounters,
/// because boons don't stop when a fight ends.
/// </summary>
public sealed class LiveBoonTracker
{
    public static readonly IReadOnlyList<string> Names = new[]
    {
        "Quickness", "Alacrity", "Might", "Protection", "Fury", "Regeneration",
        "Resolution", "Vigor", "Stability", "Aegis", "Swiftness", "Resistance"
    };

    private static readonly HashSet<string> Intensity = new(StringComparer.OrdinalIgnoreCase) { "Might", "Stability" };
    private const int MaxIntensityStacks = 25;

    // arcDPS is_buffremove values.
    public const long RemoveAll = 1;
    public const long RemoveSingle = 2;

    private readonly Dictionary<(ulong Agent, string Boon), List<DateTimeOffset>> _stacks = new();
    private readonly Dictionary<(ulong Agent, string Boon), DateTimeOffset> _expires = new();
    private readonly Dictionary<ulong, (string Name, string Profession)> _players = new();

    // Game skill ids of the 12 boons. arcDPS often sends boon events without a name,
    // and names depend on the game language, so the id is checked first.
    private static readonly Dictionary<uint, string> Ids = new()
    {
        [1187] = "Quickness", [30328] = "Alacrity", [740] = "Might", [717] = "Protection",
        [725] = "Fury", [718] = "Regeneration", [873] = "Resolution", [726] = "Vigor",
        [1122] = "Stability", [743] = "Aegis", [719] = "Swiftness", [26980] = "Resistance"
    };

    public static string? Canonical(uint skillId, string skillName) =>
        Ids.TryGetValue(skillId, out string? byId)
            ? byId
            : Names.FirstOrDefault(x => x.Equals(skillName, StringComparison.OrdinalIgnoreCase));

    public void Apply(ulong agent, string name, string profession, uint skillId, string boon, TimeSpan duration, DateTimeOffset at)
    {
        string? canonical = Canonical(skillId, boon);
        if (agent == 0 || canonical is null || duration <= TimeSpan.Zero) return;
        _players[agent] = (name, profession);
        var key = (agent, canonical);
        if (Intensity.Contains(canonical))
        {
            var stacks = Stacks(key, at);
            stacks.Add(at + duration);
            if (stacks.Count > MaxIntensityStacks)
            {
                stacks.Sort();
                stacks.RemoveAt(0);
            }
        }
        else
        {
            DateTimeOffset current = _expires.GetValueOrDefault(key);
            _expires[key] = (current > at ? current : at) + duration;
        }
    }

    public void Remove(ulong agent, uint skillId, string boon, long removeKind, TimeSpan removed, DateTimeOffset at)
    {
        string? canonical = Canonical(skillId, boon);
        if (agent == 0 || canonical is null) return;
        var key = (agent, canonical);
        if (removeKind == RemoveAll)
        {
            _stacks.Remove(key);
            _expires.Remove(key);
            return;
        }
        if (removeKind != RemoveSingle) return;
        if (Intensity.Contains(canonical))
        {
            var stacks = Stacks(key, at);
            if (stacks.Count > 0)
            {
                stacks.Sort();
                stacks.RemoveAt(0);
            }
        }
        else if (_expires.TryGetValue(key, out DateTimeOffset expires))
        {
            DateTimeOffset left = expires - (removed > TimeSpan.Zero ? removed : expires - at);
            if (left <= at) _expires.Remove(key);
            else _expires[key] = left;
        }
    }

    public IReadOnlyList<BoonStat> Snapshot(DateTimeOffset now)
    {
        var rows = new List<BoonStat>();
        foreach ((ulong agent, (string name, string profession)) in _players.ToArray())
        {
            double Value(string boon)
            {
                var key = (agent, boon);
                if (Intensity.Contains(boon)) return Stacks(key, now).Count;
                if (!_expires.TryGetValue(key, out DateTimeOffset expires)) return 0;
                if (expires <= now)
                {
                    _expires.Remove(key);
                    return 0;
                }
                return Math.Ceiling((expires - now).TotalSeconds);
            }
            double[] v = Names.Select(Value).ToArray();
            if (v.All(x => x <= 0))
            {
                _players.Remove(agent);
                continue;
            }
            rows.Add(new BoonStat(agent, name, profession,
                v[0], v[1], v[2], v[3], v[4], v[5], v[6], v[7], v[8], v[9], v[10], v[11]));
        }
        return rows.OrderBy(x => x.Player, StringComparer.OrdinalIgnoreCase).ToArray();
    }

    private List<DateTimeOffset> Stacks((ulong, string) key, DateTimeOffset now)
    {
        if (!_stacks.TryGetValue(key, out var stacks))
            _stacks[key] = stacks = new List<DateTimeOffset>();
        stacks.RemoveAll(x => x <= now);
        return stacks;
    }
}
