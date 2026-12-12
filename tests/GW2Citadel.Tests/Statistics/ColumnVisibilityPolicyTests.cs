using GW2Citadel.Statistics;
using Xunit;

namespace GW2Citadel.Tests.Statistics;

public sealed class ColumnVisibilityPolicyTests
{
    [Theory]
    [InlineData(StatisticsTab.Combat, "Player", ColumnDetailLevel.Essential, true)]
    [InlineData(StatisticsTab.Combat, "Target", ColumnDetailLevel.Essential, false)]
    [InlineData(StatisticsTab.Combat, "Target", ColumnDetailLevel.Standard, true)]
    [InlineData(StatisticsTab.Healing, "Profession", ColumnDetailLevel.Essential, false)]
    [InlineData(StatisticsTab.Healing, "Profession", ColumnDetailLevel.Standard, true)]
    [InlineData(StatisticsTab.Boons, "Protection", ColumnDetailLevel.Standard, true)]
    [InlineData(StatisticsTab.Boons, "Resistance", ColumnDetailLevel.Standard, true)]
    [InlineData(StatisticsTab.Boons, "Resistance", ColumnDetailLevel.Essential, false)]
    [InlineData(StatisticsTab.Boons, "Resistance", ColumnDetailLevel.Detailed, true)]
    [InlineData(StatisticsTab.RealTime, "Summary", ColumnDetailLevel.Essential, true)]
    [InlineData(StatisticsTab.RealTime, "Source", ColumnDetailLevel.Essential, false)]
    [InlineData(StatisticsTab.RealTime, "Source", ColumnDetailLevel.Standard, true)]
    [InlineData(StatisticsTab.RealTime, "Status", ColumnDetailLevel.Detailed, true)]
    public void VisibilityMatchesApprovedMatrix(
        StatisticsTab tab,
        string property,
        ColumnDetailLevel level,
        bool expected)
    {
        Assert.Equal(expected, ColumnVisibilityPolicy.IsVisible(tab, property, level));
    }

    [Theory]
    [InlineData(ColumnDetailLevel.Essential, 540)]
    [InlineData(ColumnDetailLevel.Standard, 650)]
    [InlineData(ColumnDetailLevel.Detailed, 760)]
    public void PreferredWidthIncreasesWithDetail(ColumnDetailLevel level, double expected)
    {
        Assert.Equal(expected, ColumnVisibilityPolicy.PreferredWidth(level));
    }
}
