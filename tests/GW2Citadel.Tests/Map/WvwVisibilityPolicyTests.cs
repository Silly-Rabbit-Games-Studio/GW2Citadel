using GW2Citadel.Map;
using Xunit;

namespace GW2Citadel.Tests.Map;

public sealed class WvwVisibilityPolicyTests
{
    [Theory]
    [InlineData(WvwRevealSource.Watchtower, true, true)]
    [InlineData(WvwRevealSource.Sentry, true, true)]
    [InlineData(WvwRevealSource.MistSentryTurret, true, true)]
    [InlineData(WvwRevealSource.TargetPainterTrap, true, true)]
    [InlineData(WvwRevealSource.Sniff, true, true)]
    [InlineData(WvwRevealSource.Watchtower, false, false)]
    [InlineData(WvwRevealSource.Sentry, false, false)]
    [InlineData(WvwRevealSource.MistSentryTurret, false, false)]
    [InlineData(WvwRevealSource.TargetPainterTrap, false, false)]
    [InlineData(WvwRevealSource.Sniff, false, false)]
    [InlineData(WvwRevealSource.None, true, false)]
    public void EnemyVisibilityRequiresAnOwnedDocumentedReveal(WvwRevealSource source, bool viewerOwnsSource, bool expected)
    {
        Assert.Equal(expected, WvwVisibilityPolicy.CanShowEnemy(source, viewerOwnsSource, hasDocumentedPosition: true));
    }

    [Fact]
    public void RevealWithoutDocumentedPositionIsNotShown()
    {
        Assert.False(WvwVisibilityPolicy.CanShowEnemy(WvwRevealSource.Sentry, viewerOwnsSource: true, hasDocumentedPosition: false));
    }

    [Fact]
    public void SniffDoesNotShowStealthedEnemies()
    {
        Assert.False(WvwVisibilityPolicy.CanShowEnemy(WvwRevealSource.Sniff, viewerOwnsSource: true, hasDocumentedPosition: true, targetIsStealthed: true));
    }
}
