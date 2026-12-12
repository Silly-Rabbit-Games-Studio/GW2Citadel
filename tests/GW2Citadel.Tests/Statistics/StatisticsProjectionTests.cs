using GW2Citadel.Statistics;
using Xunit;

namespace GW2Citadel.Tests.Statistics;

public sealed class StatisticsProjectionTests
{
    [Fact]
    public void SnapshotProjectionPreservesTargetProfessionAndRates()
    {
        var snapshot = new EncounterSnapshot(
            Array.Empty<ActorIdentity>(),
            new[] { new CombatStat(1, "Semimira", "Ranger", "Veteran Wolf", 1840, 920) },
            new[] { new HealingStat(1, "Semimira", "Ally", "Ranger", "Water Spirit", 900, 450, 0) },
            Array.Empty<BoonStat>(),
            Array.Empty<NpcStat>(),
            Array.Empty<NpcStat>(),
            null,
            null,
            TimeSpan.FromSeconds(2));

        var combat = Assert.Single(StatisticsProjection.Combat(snapshot));
        var healing = Assert.Single(StatisticsProjection.Healing(snapshot));

        Assert.Equal("Semimira", combat.Player);
        Assert.Equal("Ranger", combat.Profession);
        Assert.Equal("Veteran Wolf", combat.Target);
        Assert.Equal(1840, combat.Damage);
        Assert.Equal(920, combat.Dps);
        Assert.Equal("Semimira", healing.Player);
        Assert.Equal("Ally", healing.Target);
        Assert.Equal("Water Spirit", healing.Skill);
        Assert.Equal(450, healing.Hps);
    }

    [Fact]
    public void ProjectionClampsProviderTotalsToUiIntegerRange()
    {
        var snapshot = new EncounterSnapshot(
            Array.Empty<ActorIdentity>(),
            new[] { new CombatStat(1, "Player", "Ranger", "Target", long.MaxValue, 1) },
            Array.Empty<HealingStat>(),
            Array.Empty<BoonStat>(),
            Array.Empty<NpcStat>(),
            Array.Empty<NpcStat>(),
            null,
            null,
            TimeSpan.Zero);

        Assert.Equal(int.MaxValue, Assert.Single(StatisticsProjection.Combat(snapshot)).Damage);
    }
}
