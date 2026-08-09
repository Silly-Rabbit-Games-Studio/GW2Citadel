using GW2Citadel.Statistics;
using Xunit;

namespace GW2Citadel.Tests.Statistics;

public sealed class SiegeClassifierTests
{
    [Theory]
    [InlineData("Superior Arrow Cart")]
    [InlineData("Guild Catapult")]
    [InlineData("Omega Siege Golem")]
    [InlineData("Burning Oil")]
    public void KnownWvwWeaponsAreSiege(string name) => Assert.True(SiegeClassifier.IsSiege(name));

    [Theory]
    [InlineData("Juvenile Rock Gazelle")]
    [InlineData("Veteran Wolf")]
    public void CreaturesAreNotSiege(string name) => Assert.False(SiegeClassifier.IsSiege(name));
}
