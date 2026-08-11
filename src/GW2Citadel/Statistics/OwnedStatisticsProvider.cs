using System;
using System.Collections.Generic;

namespace GW2Citadel.Statistics;

public enum OwnedProviderStatus
{
    Connected,
    WaitingForExtension,
    CompatibilityPending,
    ProtocolMismatch
}

public sealed record OwnedStatisticsSnapshot(
    EncounterSnapshot Encounter,
    IReadOnlyList<RealTimeEntry> RealTime)
{
    public IReadOnlyList<CombatStat> Combat => Encounter.Combat;
    public IReadOnlyList<HealingStat> Healing => Encounter.Healing;
    public IReadOnlyList<BoonStat> Boons => Encounter.Boons;
    public IReadOnlyList<NpcStat> Npcs => Encounter.Npcs;
    public IReadOnlyList<NpcStat> Siege => Encounter.Siege;
}

/// <summary>
/// Owns the one encounter state used by every statistics view.
/// </summary>
public sealed class OwnedStatisticsProvider
{
    private readonly object _sync = new();
    private readonly EncounterState _encounter = new();
    private readonly RealTimeFeed _realTime = new();
    private OwnedProviderStatus _status = OwnedProviderStatus.WaitingForExtension;

    public event Action<OwnedStatisticsSnapshot>? SnapshotChanged;
    public event Action<OwnedProviderStatus>? StatusChanged;

    public OwnedProviderStatus Status
    {
        get { lock (_sync) return _status; }
    }

    public string StatusText => StatusTextFor(Status);

    public void Apply(NormalizedCombatEvent record)
    {
        ArgumentNullException.ThrowIfNull(record);
        OwnedStatisticsSnapshot snapshot;
        lock (_sync)
        {
            if (record.Kind == NormalizedEventKind.Reset)
            {
                ResetCore(record.ReceivedAt);
            }
            else
            {
                _encounter.Apply(record);
                _realTime.Append(record);
            }
            snapshot = CreateSnapshotCore();
        }
        SnapshotChanged?.Invoke(snapshot);
    }

    public void Reset(DateTimeOffset at)
    {
        OwnedStatisticsSnapshot snapshot;
        lock (_sync)
        {
            ResetCore(at);
            snapshot = CreateSnapshotCore();
        }
        SnapshotChanged?.Invoke(snapshot);
    }

    public void ClearRealTime()
    {
        OwnedStatisticsSnapshot snapshot;
        lock (_sync)
        {
            _realTime.Clear();
            snapshot = CreateSnapshotCore();
        }
        SnapshotChanged?.Invoke(snapshot);
    }

    public bool ShouldReset(DateTimeOffset now, TimeSpan timeout)
    {
        lock (_sync) return _encounter.ShouldReset(now, timeout);
    }

    public OwnedStatisticsSnapshot CreateSnapshot()
    {
        lock (_sync) return CreateSnapshotCore();
    }

    public void SetStatus(OwnedProviderStatus status)
    {
        bool changed;
        lock (_sync)
        {
            changed = _status != status;
            _status = status;
        }
        if (changed) StatusChanged?.Invoke(status);
    }

    public static string StatusTextFor(OwnedProviderStatus status) => status switch
    {
        OwnedProviderStatus.Connected => "Connected",
        OwnedProviderStatus.WaitingForExtension => "Waiting for GW2Citadel extension",
        OwnedProviderStatus.CompatibilityPending => "Compatibility pending",
        OwnedProviderStatus.ProtocolMismatch => "Protocol mismatch",
        _ => "Compatibility pending"
    };

    private void ResetCore(DateTimeOffset at)
    {
        _encounter.Reset(at);
        _realTime.Clear();
    }

    private OwnedStatisticsSnapshot CreateSnapshotCore() =>
        new(_encounter.CreateSnapshot(), _realTime.Snapshot());
}
