using GW2Citadel.Core;
using GW2Citadel.Statistics;
using Xunit;

namespace GW2Citadel.Tests.Statistics;

public sealed class LiveBoonTrackerTests
{
    private static readonly DateTimeOffset T0 = new(2026, 12, 12, 17, 0, 0, TimeSpan.Zero);

    [Fact]
    public void PlayerAppearsWithABoonAndDisappearsWhenItRunsOut()
    {
        var live = new LiveBoonTracker();
        live.Apply(7, "Ally", "Guardian", 1187, "", TimeSpan.FromSeconds(5), T0);

        var row = Assert.Single(live.Snapshot(T0.AddSeconds(1)));
        Assert.Equal("Ally", row.Player);
        Assert.Equal(4, row.Quickness);

        Assert.Empty(live.Snapshot(T0.AddSeconds(6)));
    }

    [Fact]
    public void BoonsAreRecognisedByIdWhenArcDpsSendsNoName()
    {
        Assert.Equal("Alacrity", LiveBoonTracker.Canonical(30328, ""));
        Assert.Equal("Might", LiveBoonTracker.Canonical(740, ""));
        Assert.Equal("Quickness", LiveBoonTracker.Canonical(0, "quickness"));
        Assert.Null(LiveBoonTracker.Canonical(12345, "Spotter"));
    }

    [Fact]
    public void DurationStacksAndMightCountsStacks()
    {
        var live = new LiveBoonTracker();
        live.Apply(7, "Me", "Ranger", 725, "", TimeSpan.FromSeconds(5), T0);
        live.Apply(7, "Me", "Ranger", 725, "", TimeSpan.FromSeconds(5), T0);
        for (int i = 0; i < 30; i++)
            live.Apply(7, "Me", "Ranger", 740, "", TimeSpan.FromSeconds(10), T0);
        live.Apply(7, "Me", "Ranger", 740, "", TimeSpan.FromSeconds(2), T0);

        var row = Assert.Single(live.Snapshot(T0));
        Assert.Equal(10, row.Fury);
        Assert.Equal(25, row.Might);
    }

    [Fact]
    public void StripsAndCleansesRemoveBoonsRightAway()
    {
        var live = new LiveBoonTracker();
        live.Apply(7, "Me", "Ranger", 717, "", TimeSpan.FromSeconds(10), T0);
        live.Apply(7, "Me", "Ranger", 740, "", TimeSpan.FromSeconds(10), T0);
        live.Apply(7, "Me", "Ranger", 740, "", TimeSpan.FromSeconds(10), T0);

        live.Remove(7, 740, "", LiveBoonTracker.RemoveSingle, TimeSpan.FromSeconds(10), T0.AddSeconds(1));
        Assert.Equal(1, Assert.Single(live.Snapshot(T0.AddSeconds(1))).Might);

        live.Remove(7, 717, "", LiveBoonTracker.RemoveAll, TimeSpan.Zero, T0.AddSeconds(1));
        live.Remove(7, 740, "", LiveBoonTracker.RemoveAll, TimeSpan.Zero, T0.AddSeconds(1));
        Assert.Empty(live.Snapshot(T0.AddSeconds(1)));
    }

    [Fact]
    public void EncounterSnapshotCarriesLiveBoonsFromPluginEvents()
    {
        var state = new EncounterState();
        var me = new NormalizedActor(10, "Semimira", 4, 0, 1, true, 0, 0);
        var ally = new NormalizedActor(11, "Ally", 1, 0, 1, false, 0, 0);
        state.Apply(new NormalizedCombatEvent(NormalizedEventKind.Boon, "test", T0, 1, me, ally,
            SkillId: 1187, DurationMilliseconds: 3_000));
        state.Apply(new NormalizedCombatEvent(NormalizedEventKind.Boon, "test", T0, 2, ally, me,
            SkillId: 30328, DurationMilliseconds: 8_000));

        var now = state.CreateSnapshot(T0.AddSeconds(1));
        Assert.Equal(2, now.LiveBoons.Count);
        Assert.Contains(now.LiveBoons, x => x.Player == "Ally" && x.Quickness == 2);
        Assert.Contains(now.LiveBoons, x => x.Player == "Semimira" && x.Alacrity == 7);
        var rows = StatisticsProjection.Boons(now);
        Assert.Null(rows.Single(x => x.Player == "Ally").Alacrity);

        state.Apply(new NormalizedCombatEvent(NormalizedEventKind.BoonRemove, "test", T0.AddSeconds(2), 3, ally, me,
            SkillId: 30328, Amount: LiveBoonTracker.RemoveAll));
        Assert.Single(state.CreateSnapshot(T0.AddSeconds(2)).LiveBoons);
        Assert.Empty(state.CreateSnapshot(T0.AddSeconds(4)).LiveBoons);
    }
}
