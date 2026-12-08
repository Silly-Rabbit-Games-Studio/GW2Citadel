using GW2Citadel.Statistics;
using Xunit;

namespace GW2Citadel.Tests.Statistics;

public sealed class PersonalCombatTotalsTests
{
    [Fact]
    public void CountsNewVisibleHitsAndExcludesThePausedIntervalFromObservedDps()
    {
        var parser = new VisibleCombatChatParser();
        var meter = new PersonalCombatTotals();
        const string old = "You hit Veteran Wolf for 999 using Slash.";
        const string outgoing = "You hit Veteran Wolf for 80 using Slash.";
        const string incoming = "Veteran Wolf hits you for 12 using Bite.";

        meter.Observe(parser.Observe([old]), TimeSpan.Zero);
        Assert.Null(meter.DamagePerSecond);
        meter.Observe(parser.Observe([old, outgoing, incoming]), TimeSpan.FromSeconds(2));
        meter.Observe(parser.Observe([outgoing, incoming]), TimeSpan.FromSeconds(3));
        meter.Pause();
        parser.Reset();
        meter.Observe(parser.Observe([outgoing, incoming]), TimeSpan.FromSeconds(23));
        meter.Observe(parser.Observe([incoming, outgoing]), TimeSpan.FromSeconds(24));

        Assert.Equal(160, meter.DamageDealt);
        Assert.Equal(12, meter.DamageTaken);
        Assert.Equal(2, meter.OutgoingHitCount);
        Assert.Equal(TimeSpan.FromSeconds(4), meter.ReadingTime);
        Assert.Equal(40d, meter.DamagePerSecond);
    }

    [Fact]
    public void SelfHealingDoesNotIncreaseDamageHitCountsOrLargestHit()
    {
        var parser = new VisibleCombatChatParser();
        var meter = new PersonalCombatTotals();
        const string outgoing = "You critically hit Veteran Wolf for 80 using Slash.";
        const string incoming = "Veteran Wolf hits you for 12 using Bite.";
        const string heal = "You heal yourself for 4,646 using [Shelter].";
        meter.Observe(parser.Observe(["Combat"]), TimeSpan.Zero);
        meter.Observe(parser.Observe([outgoing, incoming, heal]), TimeSpan.FromSeconds(2));
        meter.Observe(parser.Observe([incoming, heal]), TimeSpan.FromSeconds(4));

        Assert.Equal(4646, meter.SelfHealing);
        Assert.Equal(80, meter.DamageDealt);
        Assert.Equal(12, meter.DamageTaken);
        Assert.Equal(1, meter.OutgoingHitCount);
        Assert.Equal(1, meter.CriticalHitCount);
        Assert.Equal(80, meter.LargestHit!.Amount);
        Assert.Equal(20d, meter.DamagePerSecond);
    }
}
