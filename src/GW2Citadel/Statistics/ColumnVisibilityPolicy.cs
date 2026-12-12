using System.Collections.Generic;

namespace GW2Citadel.Statistics;

public static class ColumnVisibilityPolicy
{
    private static readonly IReadOnlyDictionary<StatisticsTab, HashSet<string>> Essential =
        new Dictionary<StatisticsTab, HashSet<string>>
        {
            [StatisticsTab.Combat] = Set("Player", "Profession", "Damage", "Dps"),
            [StatisticsTab.Healing] = Set("Player", "Healing", "Hps"),
            [StatisticsTab.Boons] = Set("Player", "Quickness", "Alacrity", "Might"),
            [StatisticsTab.Npcs] = Set("Npc", "Type", "DamageTaken"),
            [StatisticsTab.Siege] = Set("Npc", "Type", "DamageTaken"),
            [StatisticsTab.RealTime] = Set("Time", "Category", "Summary")
        };

    private static readonly IReadOnlyDictionary<StatisticsTab, HashSet<string>> Standard =
        new Dictionary<StatisticsTab, HashSet<string>>
        {
            [StatisticsTab.Combat] = Set("Player", "Profession", "Target", "Damage", "Dps"),
            [StatisticsTab.Healing] = Set("Player", "Target", "Profession", "Healing", "Hps"),
            // All 12 GW2 boons; profession is left for Detailed so the boons fit.
            [StatisticsTab.Boons] = Set("Player", "Quickness", "Alacrity", "Might", "Protection", "Fury",
                "Regeneration", "Resolution", "Vigor", "Stability", "Aegis", "Swiftness", "Resistance"),
            [StatisticsTab.Npcs] = Set("Npc", "Target", "Type", "DamageTaken"),
            [StatisticsTab.Siege] = Set("Npc", "Target", "Type", "DamageTaken"),
            [StatisticsTab.RealTime] = Set("Time", "Source", "Category", "Actor", "Target", "Summary")
        };

    public static bool IsVisible(StatisticsTab tab, string property, ColumnDetailLevel level)
    {
        if (level == ColumnDetailLevel.Detailed)
            return true;
        var matrix = level == ColumnDetailLevel.Standard ? Standard : Essential;
        return matrix.TryGetValue(tab, out HashSet<string>? visible) && visible.Contains(property);
    }

    public static double PreferredWidth(ColumnDetailLevel level) => level switch
    {
        ColumnDetailLevel.Standard => 650,
        ColumnDetailLevel.Detailed => 760,
        _ => 540
    };

    private static HashSet<string> Set(params string[] values) => new(values);
}
