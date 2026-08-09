using GW2Citadel.Statistics;
using Xunit;

namespace GW2Citadel.Tests.Statistics;

public sealed class StatisticsGridPaletteTests
{
    [Fact]
    public void ColumnHeadersUseLightBackgroundAndBlackText()
    {
        Assert.Equal((byte)245, StatisticsGridPalette.HeaderRed);
        Assert.Equal((byte)247, StatisticsGridPalette.HeaderGreen);
        Assert.Equal((byte)250, StatisticsGridPalette.HeaderBlue);
        Assert.Equal((byte)0, StatisticsGridPalette.HeaderTextRed);
        Assert.Equal((byte)0, StatisticsGridPalette.HeaderTextGreen);
        Assert.Equal((byte)0, StatisticsGridPalette.HeaderTextBlue);
    }
}
