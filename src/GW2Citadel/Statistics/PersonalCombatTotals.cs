using System;
using System.Collections.Generic;

namespace GW2Citadel.Statistics;

public sealed class PersonalCombatTotals
{
    private TimeSpan? _previousRead;
    public long DamageDealt { get; private set; }
    public long DamageTaken { get; private set; }
    public long OutgoingHitCount { get; private set; }
    public long CriticalHitCount { get; private set; }
    public long SelfHealing { get; private set; }
    public VisibleCombatEntry? LargestHit { get; private set; }
    public TimeSpan ReadingTime { get; private set; }
    public double? DamagePerSecond => ReadingTime.TotalSeconds >= 1
        ? DamageDealt / ReadingTime.TotalSeconds : null;

    public void Observe(IEnumerable<VisibleCombatEntry> entries, TimeSpan now)
    {
        if (_previousRead is { } previous && now > previous)
            ReadingTime += now - previous;
        _previousRead = now;
        foreach (var hit in entries)
        {
            if (hit.IsSelfHeal)
                SelfHealing += hit.Amount;
            else if (hit.IsIncoming)
                DamageTaken += hit.Amount;
            else
            {
                DamageDealt += hit.Amount;
                OutgoingHitCount++;
                if (hit.IsCritical) CriticalHitCount++;
                if (LargestHit == null || hit.Amount > LargestHit.Amount) LargestHit = hit;
            }
        }
    }

    public void Pause() => _previousRead = null;
}
