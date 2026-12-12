using GW2Citadel.Map;
using Xunit;

namespace GW2Citadel.Tests.Map;

public sealed class MapMetadataTests
{
    [Theory]
    [InlineData("Public", MapMode.Pve)]
    [InlineData("Pvp", MapMode.Pvp)]
    [InlineData("Center", MapMode.Wvw)]
    [InlineData("RedHome", MapMode.Wvw)]
    [InlineData("FutureType", MapMode.Pve)]
    public void ParsesOfficialMetadataAndClassifiesMode(string type, MapMode expectedMode)
    {
        var json = $$"""
        {
          "id": 38,
          "name": "Test Map",
          "type": "{{type}}",
          "default_floor": 1,
          "continent_id": 1,
          "map_rect": [[-1000,-2000],[1000,2000]],
          "continent_rect": [[10000,20000],[12000,24000]]
        }
        """;

        var map = Gw2MapMetadataClient.Parse(json);

        Assert.NotNull(map);
        Assert.Equal(38, map.Id);
        Assert.Equal("Test Map", map.Name);
        Assert.Equal(-1000, map.MapRect.Min.X);
        Assert.Equal(24000, map.ContinentRect.Max.Y);
        Assert.Equal(expectedMode, MapModeClassifier.Classify(map));
    }
}
