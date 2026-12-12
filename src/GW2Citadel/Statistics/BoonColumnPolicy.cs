using System.Collections.Generic;

namespace GW2Citadel.Statistics;

public static class BoonColumnPolicy
{
    // Player and Profession always show; a boon column only while that boon is up on someone.
    public static bool IsVisible(string property, IReadOnlySet<string> activeBoons) =>
        property is "Player" or "Profession" || activeBoons.Contains(property);
}
