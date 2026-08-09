using System;
using System.Linq;

namespace GW2Citadel.Statistics;

public static class SiegeClassifier
{
    private static readonly string[] Names =
    {
        "Arrow Cart", "Ballista", "Catapult", "Trebuchet", "Flame Ram",
        "Siege Golem", "Shield Generator", "Cannon", "Mortar", "Burning Oil"
    };

    public static bool IsSiege(string? actorName) =>
        !string.IsNullOrWhiteSpace(actorName) &&
        Names.Any(name => actorName.Contains(name, StringComparison.OrdinalIgnoreCase));
}
