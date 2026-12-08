using GW2Citadel.Map;
using Xunit;

namespace GW2Citadel.Tests.Map;

public sealed class CompetitiveMapStateTests
{
    [Theory]
    [InlineData(1001, CompetitiveTeam.Red)]
    [InlineData(2002, CompetitiveTeam.Green)]
    [InlineData(3003, CompetitiveTeam.Blue)]
    [InlineData(9999, CompetitiveTeam.None)]
    public void ResolverFindsAccountWorldTeamWithoutAssumingGreen(int worldId, CompetitiveTeam expected)
    {
        var document = new WvwMatchDocument(
            "1-1", new WvwTeamWorlds([1001], [2002], [3003]),
            new WvwTeamScores(120, 230, 340), []);

        CompetitiveMapState state = WvwMatchResolver.Resolve(worldId, document, DateTimeOffset.UnixEpoch);

        Assert.Equal(expected, state.AssignedTeam);
        if (expected == CompetitiveTeam.None)
        {
            Assert.Empty(state.MatchId);
            Assert.Equal(new WvwTeamScores(0, 0, 0), state.Scores);
        }
        else
        {
            Assert.Equal(document.Id, state.MatchId);
            Assert.Equal(document.Scores, state.Scores);
        }
    }

    [Fact]
    public void PvpPaletteRejectsGreen()
    {
        Assert.True(CompetitiveTeamRules.IsValid(MapMode.Pvp, CompetitiveTeam.Red));
        Assert.True(CompetitiveTeamRules.IsValid(MapMode.Pvp, CompetitiveTeam.Blue));
        Assert.False(CompetitiveTeamRules.IsValid(MapMode.Pvp, CompetitiveTeam.Green));
    }
}
