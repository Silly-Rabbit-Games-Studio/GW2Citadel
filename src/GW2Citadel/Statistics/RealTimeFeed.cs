using System;
using System.Collections.Generic;
using System.Globalization;
using System.Threading;

namespace GW2Citadel.Statistics;

public sealed class RealTimeFeed
{
    private readonly object _sync = new();
    private readonly int _capacity;
    private readonly List<RealTimeEntry> _entries;
    private long _sequence;

    public RealTimeFeed(int capacity = 500)
    {
        if (capacity < 1)
            throw new ArgumentOutOfRangeException(nameof(capacity));
        _capacity = capacity;
        _entries = new List<RealTimeEntry>(capacity);
    }

    public int Count
    {
        get { lock (_sync) return _entries.Count; }
    }

    public void Append(NormalizedCombatEvent record)
    {
        RealTimeEntry entry = ToEntry(record, Interlocked.Increment(ref _sequence));
        lock (_sync)
        {
            if (record.Kind == NormalizedEventKind.Connection &&
                _entries.Count > 0 &&
                EquivalentConnection(_entries[^1], entry))
                return;
            _entries.Add(entry);
            int excess = _entries.Count - _capacity;
            if (excess > 0)
                _entries.RemoveRange(0, excess);
        }
    }

    public IReadOnlyList<RealTimeEntry> Snapshot()
    {
        lock (_sync)
            return _entries.ToArray();
    }

    public void Clear()
    {
        lock (_sync)
            _entries.Clear();
    }

    private static bool EquivalentConnection(RealTimeEntry left, RealTimeEntry right) =>
        left.Source == right.Source &&
        left.Category == right.Category &&
        left.Status == right.Status;

    private static RealTimeEntry ToEntry(NormalizedCombatEvent record, long sequence)
    {
        string actor = record.Actor?.DisplayName ?? string.Empty;
        string target = record.Target?.DisplayName ?? string.Empty;
        string summary = record.Kind switch
        {
            NormalizedEventKind.Damage => $"{record.Amount.ToString("N0", CultureInfo.InvariantCulture)} damage",
            NormalizedEventKind.Healing => $"{record.Amount.ToString("N0", CultureInfo.InvariantCulture)} healing",
            NormalizedEventKind.Boon => $"{LiveBoonTracker.Canonical(record.SkillId, record.SkillName) ?? record.SkillName}: {record.DurationMilliseconds.ToString("N0", CultureInfo.InvariantCulture)} ms",
            NormalizedEventKind.BoonRemove => $"{LiveBoonTracker.Canonical(record.SkillId, record.SkillName) ?? record.SkillName} removed",
            NormalizedEventKind.Agent => $"Observed {actor}",
            NormalizedEventKind.GroupJoin => $"{actor} joined",
            NormalizedEventKind.GroupUpdate => $"{actor} updated",
            NormalizedEventKind.GroupLeave => $"{actor} left",
            _ => string.IsNullOrWhiteSpace(record.Status) ? record.Kind.ToString() : record.Status
        };
        return new RealTimeEntry(
            sequence,
            record.ReceivedAt,
            record.Source,
            record.Kind.ToString(),
            actor,
            target,
            summary,
            record.Status);
    }
}
