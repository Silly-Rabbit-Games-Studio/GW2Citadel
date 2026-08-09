using GW2Citadel.Map;
using Xunit;

namespace GW2Citadel.Tests.Map;

public sealed class WizardVaultDailyTests
{
    [Fact]
    public void ParsesDailyObjectivesAndProgress()
    {
        const string json = """
        {"meta_progress_current":2,"meta_progress_complete":4,"objectives":[
          {"id":164,"title":"Catch 5 Fish","track":"PvE","acclaim":10,"progress_current":2,"progress_complete":5,"claimed":false},
          {"id":187,"title":"Defeat 5 Enemy Guards","track":"WvW","acclaim":10,"progress_current":5,"progress_complete":5,"claimed":true}
        ]}
        """;

        WizardVaultDaily daily = WizardVaultDailyClient.Parse(json);

        Assert.Equal(2, daily.MetaCurrent);
        Assert.Equal(4, daily.MetaComplete);
        Assert.Equal(2, daily.Objectives.Count);
        Assert.Equal("Catch 5 Fish", daily.Objectives[0].Title);
        Assert.True(daily.Objectives[1].Claimed);
    }
}
