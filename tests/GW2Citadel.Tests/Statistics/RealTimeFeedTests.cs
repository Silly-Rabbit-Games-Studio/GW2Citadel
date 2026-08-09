using GW2Citadel.Statistics;
using Xunit;

namespace GW2Citadel.Tests.Statistics;

public sealed class RealTimeFeedTests
{
    private static readonly DateTimeOffset Instant =
        new(2026, 8, 9, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public void FeedKeepsOnlyNewestFiveHundredInSequenceOrder()
    {
        var feed = new RealTimeFeed(capacity: 500);
        for (var i = 0; i < 510; i++) feed.Append(Status($"event-{i}"));

        var rows = feed.Snapshot();

        Assert.Equal(500, rows.Count);
        Assert.Equal("event-10", rows[0].Summary);
        Assert.Equal("event-509", rows[^1].Summary);
        Assert.True(rows.Zip(rows.Skip(1), (left, right) => left.Sequence < right.Sequence).All(x => x));
    }

    [Fact]
    public void EquivalentConsecutiveConnectionStatesAreCoalesced()
    {
        var feed = new RealTimeFeed();
        feed.Append(Connection("ArcDPS", "connected"));
        feed.Append(Connection("ArcDPS", "connected"));

        Assert.Single(feed.Snapshot());
    }

    [Fact]
    public void DifferentConnectionStateIsNotCoalesced()
    {
        var feed = new RealTimeFeed();
        feed.Append(Connection("ArcDPS", "connected"));
        feed.Append(Connection("ArcDPS", "disconnected"));

        Assert.Equal(2, feed.Count);
    }

    [Fact]
    public void DamageSummaryIncludesActorTargetAndSource()
    {
        var feed = new RealTimeFeed();
        feed.Append(new NormalizedCombatEvent(
            NormalizedEventKind.Damage,
            "ArcDPS",
            Instant,
            1000,
            new NormalizedActor(1, "Semimira", 4, 55, 1, true, 1, 0),
            new NormalizedActor(2, "Veteran Wolf", 0, 0, 0, false, 2, 0),
            Amount: 1840));

        var row = Assert.Single(feed.Snapshot());
        Assert.Equal("ArcDPS", row.Source);
        Assert.Equal("Damage", row.Category);
        Assert.Equal("Semimira", row.Actor);
        Assert.Equal("Veteran Wolf", row.Target);
        Assert.Equal("1,840 damage", row.Summary);
    }

    [Fact]
    public void ClearRemovesRowsButSequenceRemainsMonotonic()
    {
        var feed = new RealTimeFeed();
        feed.Append(Status("before"));
        long first = Assert.Single(feed.Snapshot()).Sequence;
        feed.Clear();
        feed.Append(Status("after"));

        Assert.True(Assert.Single(feed.Snapshot()).Sequence > first);
    }

    private static NormalizedCombatEvent Status(string value) =>
        new(NormalizedEventKind.Context, "test", Instant, 0, Status: value);

    private static NormalizedCombatEvent Connection(string source, string status) =>
        new(NormalizedEventKind.Connection, source, Instant, 0, Status: status);
}
