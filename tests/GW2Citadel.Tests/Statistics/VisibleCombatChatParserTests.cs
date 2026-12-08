using GW2Citadel.Statistics;
using Xunit;

namespace GW2Citadel.Tests.Statistics;

public sealed class VisibleCombatChatParserTests
{
    // GW2 ranger combat log, March 2015: forum-en.gw2archive.eu/en/uploads/forum_attachment/file/184610/Screen_Shot_2015-03-13_at_5.24.48_pm.png
    private const string Outgoing = "You critically hit Rabbit for 181,798 using [Ricochet].";
    private const string Repeated = "You hit Crimson Moa for 141 using [Hunter’s Call].";
    private const string Incoming = "Crimson Moa hits you for 1,315 using Peck.";

    [Fact]
    public void RecognizesOutgoingAndIncomingEnglishStrikesSeparately()
    {
        var parser = new VisibleCombatChatParser();
        parser.Observe(["Combat"]);
        var hits = parser.Observe([Outgoing, Repeated, Incoming]);
        Assert.Equal(new VisibleCombatEntry("Ricochet", "Rabbit", 181798) { IsCritical = true }, hits[0]);
        Assert.Equal(new VisibleCombatEntry("Hunter's Call", "Crimson Moa", 141), hits[1]);
        Assert.Equal(new VisibleCombatEntry("Peck", "Crimson Moa", 1315) { IsIncoming = true }, hits[2]);
    }

    [Fact]
    public void RecordsSelfHealingTicksAndBurstOnceAcrossOverlappingFrames()
    {
        // Player combat log: forum-en.gw2archive.eu/en/uploads/forum_attachment/file/216269/Boons.PNG
        const string tick = "[13:23] You heal yourself for 133 using [Regeneration].";
        const string burst = "[13:24] You heal yourself for 4,646 using [Shelter].";
        var parser = new VisibleCombatChatParser();
        parser.Observe([Outgoing]);
        var healing = parser.Observe([Outgoing, tick, tick, burst]);
        var expectedTick = new VisibleCombatEntry("Regeneration", "yourself", 133) { IsSelfHeal = true };
        Assert.Equal(expectedTick, healing[0]);
        Assert.Equal(expectedTick, healing[1]);
        Assert.Equal(new VisibleCombatEntry("Shelter", "yourself", 4646) { IsSelfHeal = true }, healing[2]);
        Assert.Empty(parser.Observe([tick, tick, burst]));
        Assert.True(Assert.Single(parser.Observe([burst, Incoming])).IsIncoming);
    }

    [Fact]
    public void TracksScrollWithoutCountingStationaryRepeatedOrTemporarilyObscuredRowsTwice()
    {
        var parser = new VisibleCombatChatParser();
        Assert.Empty(parser.Observe([Outgoing, Repeated]));
        Assert.Single(parser.Observe([Outgoing, Repeated, Repeated]));
        Assert.Empty(parser.Observe([Outgoing, Repeated, Repeated]));
        Assert.Empty(parser.Observe([]));
        Assert.Empty(parser.Observe([Outgoing]));
        Assert.Empty(parser.Observe([Outgoing, Repeated, Repeated]));
        Assert.True(Assert.Single(parser.Observe([Repeated, Repeated, Incoming])).IsIncoming);
    }

    [Fact]
    public void UnrelatedNewViewAndFirstViewAfterResetEstablishBaselines()
    {
        var parser = new VisibleCombatChatParser();
        parser.Observe([Outgoing]);
        Assert.Empty(parser.Observe([Incoming]));
        Assert.Single(parser.Observe([Incoming, Repeated]));
        parser.Reset();
        Assert.Empty(parser.Observe([]));
        Assert.Empty(parser.Observe([Incoming, Repeated]));
    }

    [Fact]
    public void WrapAndTypographyChangesPreserveTheSameHit()
    {
        var parser = new VisibleCombatChatParser();
        parser.Observe(["[11:58 PM] " + Repeated]);
        var appended = parser.Observe(["[11:58 PM] You hit Crimson Moa for 141",
            "using [Hunter's Call] .", "[11:59 PM] Your [Hunter's Call] critically hits Crimson Moa for 282."]);
        var hit = Assert.Single(appended);
        Assert.True(hit.IsCritical);
        Assert.Equal(282, hit.Amount);
        Assert.Empty(parser.Observe(["[11:59 PM] Your [Hunter's Call] critically", "hits Crimson Moa for 282."]));
    }

    [Theory]
    [InlineData("You hit Crimson Moa for 12,34 using [Ricochet].")]
    [InlineData("You hit Crimson Moa for 0 using [Ricochet].")]
    [InlineData("You hit Crimson Moa for 9999999999999999999999999 using [Ricochet].")]
    [InlineData("[Map] Player: You hit Crimson Moa for 141 using [Ricochet].")]
    [InlineData("Player: Crimson Moa hits you for 300 using Peck.")]
    [InlineData("Crimson Moa hits Rabbit for 300 using Peck.")]
    [InlineData("You heal Crimson Moa for 300 using [Mend].")]
    [InlineData("[Say] Player: You heal yourself for 133 using [Regeneration].")]
    [InlineData("You heal yourself for 4,64 using [Shelter].")]
    [InlineData("You heal yourself for 0 using [Shelter].")]
    [InlineData("You hit Crimson Moa for 141 using [Hunter's")]
    public void IgnoresUnrecognizedOrIncompleteLines(string line)
    {
        var parser = new VisibleCombatChatParser();
        parser.Observe(["Combat"]);
        Assert.Empty(parser.Observe([line]));
    }
}
