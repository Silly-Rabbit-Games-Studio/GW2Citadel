using System;
using System.Collections.Generic;
using System.Linq;

namespace GW2Citadel.Statistics;

public static class StatisticsProjection
{
    public static IReadOnlyList<CombatRow> Combat(EncounterSnapshot snapshot) =>
        snapshot.Combat.Select(x => new CombatRow(
            x.Player, x.Profession, x.Target, Clamp(x.Damage), x.Dps)).ToArray();

    public static IReadOnlyList<HealingRow> Healing(EncounterSnapshot snapshot) =>
        snapshot.Healing.Select(x => new HealingRow(
            x.Player, x.Target, x.Profession, x.Skill, Clamp(x.Healing), x.Hps, x.Revives)).ToArray();

    public static IReadOnlyList<BoonRow> Boons(EncounterSnapshot snapshot) =>
        snapshot.Boons.Select(x => new BoonRow(
            x.Player, x.Profession, x.Quickness, x.Alacrity, x.Might, x.Protection,
            x.Fury, x.Regeneration, x.Resolution, x.Vigor, x.Stability, x.Aegis,
            x.Swiftness, x.Resistance)).ToArray();

    public static IReadOnlyList<NpcRow> Npcs(EncounterSnapshot snapshot) =>
        snapshot.Npcs.Select(x => new NpcRow(x.Name, string.Empty, x.Type, Clamp(x.DamageTaken))).ToArray();

    public static IReadOnlyList<NpcRow> Siege(EncounterSnapshot snapshot) =>
        snapshot.Siege.Select(x => new NpcRow(x.Name, string.Empty, x.Type, Clamp(x.DamageTaken))).ToArray();

    private static int Clamp(long value) => (int)Math.Clamp(value, 0, int.MaxValue);
}
