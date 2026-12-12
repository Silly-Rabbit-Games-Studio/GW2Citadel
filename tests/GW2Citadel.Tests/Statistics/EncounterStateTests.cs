using GW2Citadel.Statistics;
using Xunit;

namespace GW2Citadel.Tests.Statistics;

public sealed class EncounterStateTests
{
    private static readonly DateTimeOffset ReceivedAt =
        new(2026, 8, 9, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public void OneClockCalculatesDamageHealingAndBoonUptime()
    {
        var state = new EncounterState();
        var player = Actor(10, "Semimira", profession: 4, elite: 55, team: 1, self: true);
        var target = Actor(20, "Veteran Wolf");
        state.Apply(Event(NormalizedEventKind.Damage, 1_000, player, target, amount: 1_000));
        state.Apply(Event(NormalizedEventKind.Healing, 6_000, player, player, amount: 500));
        state.Apply(Event(
            NormalizedEventKind.Boon,
            6_000,
            player,
            player,
            skillName: "Quickness",
            duration: 2_500));

        var snapshot = state.CreateSnapshot();

        Assert.Equal(200, Assert.Single(snapshot.Combat).Dps);
        Assert.Equal(100, Assert.Single(snapshot.Healing).Hps);
        Assert.Equal(50, Assert.Single(snapshot.Boons).Quickness);
        Assert.Equal(TimeSpan.FromSeconds(5), snapshot.Duration);
        Assert.Equal(3, snapshot.RealTime.Count);
    }

    [Fact]
    public void HealingRowsShowWhoHealedWhom()
    {
        var state = new EncounterState();
        var me = Actor(10, "Semimira", profession: 4, team: 1, self: true);
        var ally = Actor(11, "Ally", profession: 2, team: 1);
        state.Apply(Event(NormalizedEventKind.Agent, 0, ally)); // in your squad
        state.Apply(Event(NormalizedEventKind.Healing, 1_000, me, ally, amount: 300));
        state.Apply(Event(NormalizedEventKind.Healing, 2_000, ally, me, amount: 200));
        state.Apply(Event(NormalizedEventKind.Healing, 3_000, me, ally, amount: 100));

        var rows = state.CreateSnapshot().Healing;

        Assert.Equal(2, rows.Count);
        Assert.Contains(rows, x => x.Player == "Semimira" && x.Target == "Ally" && x.Healing == 400);
        Assert.Contains(rows, x => x.Player == "Ally" && x.Target == "Semimira" && x.Healing == 200);
    }

    [Fact]
    public void ResetClearsEveryEncounterTableTogether()
    {
        var state = new EncounterState();
        var player = Actor(10, "Semimira", profession: 4, team: 1, self: true);
        var npc = Actor(20, "Veteran Wolf");
        var siege = Actor(30, "Arrow Cart");
        state.Apply(Event(NormalizedEventKind.Damage, 1_000, player, npc, amount: 100));
        state.Apply(Event(NormalizedEventKind.Damage, 1_500, player, siege, amount: 25));
        state.Apply(Event(NormalizedEventKind.Healing, 2_000, player, player, amount: 50));
        state.Apply(Event(NormalizedEventKind.Boon, 2_000, player, player, skillName: "Might", duration: 1_000));

        var populated = state.CreateSnapshot();
        Assert.Single(populated.Combat);
        Assert.Single(populated.Healing);
        Assert.Single(populated.Boons);
        Assert.Single(populated.Npcs);
        Assert.Single(populated.Siege);
        Assert.Equal(4, populated.RealTime.Count);

        state.Reset(ReceivedAt);
        var snapshot = state.CreateSnapshot();

        Assert.Empty(snapshot.Combat);
        Assert.Empty(snapshot.Healing);
        Assert.Empty(snapshot.Boons);
        Assert.Empty(snapshot.Npcs);
        Assert.Empty(snapshot.Siege);
        Assert.Empty(snapshot.RealTime);
        Assert.Null(snapshot.StartedAt);
        Assert.Null(snapshot.LastActivityAt);
    }

    [Fact]
    public void ResetEventUsesTheSharedEncounterResetPath()
    {
        var state = new EncounterState();
        var player = Actor(10, "Semimira", profession: 4, team: 1, self: true);
        state.Apply(Event(NormalizedEventKind.Damage, 1_000, player, Actor(20, "Wolf"), amount: 100));
        state.Apply(Event(NormalizedEventKind.Healing, 2_000, player, player, amount: 50));
        state.Apply(Event(NormalizedEventKind.Boon, 2_000, player, player, skillName: "Might", duration: 1_000));

        state.Apply(Event(NormalizedEventKind.Reset, 3_000, actor: null));

        var snapshot = state.CreateSnapshot();
        Assert.Empty(snapshot.Combat);
        Assert.Empty(snapshot.Healing);
        Assert.Empty(snapshot.Boons);
        Assert.Empty(snapshot.RealTime);
        Assert.Null(snapshot.StartedAt);
        Assert.Null(snapshot.LastActivityAt);
    }

    [Theory]
    [InlineData("Area")]
    [InlineData("0")]
    [InlineData("")]
    public void HostilePlaceholderNeverBecomesACharacterName(string suppliedName)
    {
        var state = new EncounterState();
        state.Apply(Event(NormalizedEventKind.Agent, 0, Actor(10, "Semimira", team: 1, self: true)));
        state.Apply(Event(NormalizedEventKind.Agent, 0, Actor(20, suppliedName, profession: 2, team: 2)));

        Assert.Contains(state.CreateSnapshot().Agents, x => x.DisplayName == "Enemy" && !x.IsFriendly);
    }

    [Fact]
    public void SummonDamageIsAddedToItsOwnersRowLikeArcDps()
    {
        var state = new EncounterState();
        var ranger = Actor(10, "Semimira", profession: 4, elite: 55, team: 1, self: true, instance: 7);
        var pet = Actor(30, "Juvenile Rock Gazelle", master: 7);
        var enemy = Actor(20, "Enemy", profession: 2, team: 2);
        state.Apply(Event(NormalizedEventKind.Agent, 0, ranger));
        state.Apply(Event(NormalizedEventKind.Agent, 0, pet));
        state.Apply(Event(NormalizedEventKind.Damage, 1_000, pet, enemy, amount: 250));
        state.Apply(Event(NormalizedEventKind.Damage, 1_500, ranger, enemy, amount: 750));
        state.Apply(Event(NormalizedEventKind.Damage, 2_000, enemy, ranger, amount: 400));

        var rows = state.CreateSnapshot().Combat;
        Assert.Equal(2, rows.Count);
        var row = rows.Single(x => x.Player == "Semimira");
        Assert.Equal("Ranger • Soulbeast", row.Profession);
        Assert.Equal(1_000, row.Damage);
        Assert.Contains(rows, x => x.Player == "Enemy" && x.Damage == 400);
    }

    [Fact]
    public void BoonsFromTeammatesAndYourselfAreCountedBySkillIdWithoutNames()
    {
        var state = new EncounterState();
        var me = Actor(10, "Semimira", profession: 4, team: 1, self: true);
        var mate = Actor(11, "Brightwing", profession: 2, team: 1);
        state.Apply(Event(NormalizedEventKind.Damage, 0, me, Actor(20, "Wolf"), amount: 1));
        // Teammate gives you quickness for 5 of 10 s; you give yourself 10 might stacks for 10 s. No names.
        state.Apply(BoonById(1187, 10_000, mate, me, 5_000));
        state.Apply(BoonById(740, 10_000, me, me, 10 * 10_000));

        var row = Assert.Single(state.CreateSnapshot().Boons);
        Assert.Equal("Semimira", row.Player);
        Assert.Equal(50, row.Quickness);
        Assert.Equal(10, row.Might);
    }

    [Fact]
    public void BoonsAppearWhileUpAndDisappearWhenTheyRunOut()
    {
        var state = new EncounterState();
        var me = Actor(10, "Semimira", profession: 4, team: 1, self: true);
        state.Apply(BoonById(1187, 0, me, me, 5_000));    // Quickness for 5 s
        state.Apply(BoonById(740, 0, me, me, 12_000));    // Might for 12 s

        Assert.Equal(new[] { "Might", "Quickness" }, state.ActiveBoonsAt(ReceivedAt.AddSeconds(1)).OrderBy(x => x));
        Assert.Equal(new[] { "Might" }, state.ActiveBoonsAt(ReceivedAt.AddSeconds(6)));
        Assert.Empty(state.ActiveBoonsAt(ReceivedAt.AddSeconds(13)));
        Assert.True(BoonColumnPolicy.IsVisible("Player", new HashSet<string>()));
        Assert.False(BoonColumnPolicy.IsVisible("Quickness", new HashSet<string>()));
        Assert.True(BoonColumnPolicy.IsVisible("Quickness", new HashSet<string> { "Quickness" }));
    }

    [Fact]
    public void CharacterLeavesTheBoonListAsSoonAsTheirBoonsGo()
    {
        var state = new EncounterState();
        var me = Actor(10, "Semimira", profession: 4, team: 1, self: true);
        var mate = Actor(11, "Brightwing", profession: 2, team: 1);
        state.Apply(Event(NormalizedEventKind.Agent, 0, mate)); // in your squad
        state.Apply(BoonById(1187, 0, me, mate, 10_000));   // mate: Quickness 10 s
        state.Apply(BoonById(740, 0, me, me, 8_000));       // me: 2 stacks of Might
        state.Apply(BoonById(740, 0, me, me, 8_000));
        state.Apply(BoonById(1187, 0, me, me, 10_000));     // me: Quickness 10 s

        var before = state.LiveBoonsAt(ReceivedAt.AddSeconds(1));
        Assert.Equal(2, before.Count);
        Assert.Equal(2, before.Single(x => x.Player == "Semimira").Boons["Might"]);
        Assert.Equal(9, before.Single(x => x.Player == "Brightwing").Boons["Quickness"]);

        // An enemy strips the mate's Quickness: they drop off the list at once.
        state.Apply(BoonRemoval(1187, me, mate, EncounterState.BuffRemoveAll));
        var after = state.LiveBoonsAt(ReceivedAt.AddSeconds(1));
        Assert.Equal("Semimira", Assert.Single(after).Player);

        // One Might stack removed; when the rest run out I drop off too.
        state.Apply(BoonRemoval(740, me, me, EncounterState.BuffRemoveSingle));
        Assert.Equal(1, Assert.Single(state.LiveBoonsAt(ReceivedAt.AddSeconds(1))).Boons["Might"]);
        Assert.Empty(state.LiveBoonsAt(ReceivedAt.AddSeconds(11)));
    }

    private static NormalizedCombatEvent BoonRemoval(uint skillId, NormalizedActor source, NormalizedActor target, byte stateChange) =>
        new(NormalizedEventKind.Boon, "test", ReceivedAt, 0, source, target, skillId, StateChange: stateChange);

    private static NormalizedCombatEvent BoonById(uint skillId, long time, NormalizedActor source, NormalizedActor target, long duration) =>
        new(NormalizedEventKind.Boon, "test", ReceivedAt, time, source, target, skillId, DurationMilliseconds: duration);

    [Fact]
    public void SiegeTurretsAndSummonsOfSummonsAllCountForTheirPlayer()
    {
        var state = new EncounterState();
        var engineer = Actor(10, "Gearwright", profession: 3, elite: 70, team: 1, self: true, instance: 7);
        var mech = Actor(30, "Jade Mech", master: 7, instance: 50);
        var mechDrone = Actor(31, "Mech Drone", master: 50);
        var arrowCart = Actor(32, "Arrow Cart", master: 7);
        var enemy = Actor(20, "Enemy", profession: 2, team: 2, instance: 9);
        var enemyPet = Actor(33, "Juvenile Wolf", master: 9);
        state.Apply(Event(NormalizedEventKind.Agent, 0, engineer));
        state.Apply(Event(NormalizedEventKind.Agent, 0, enemy));
        state.Apply(Event(NormalizedEventKind.Agent, 0, mech));
        state.Apply(Event(NormalizedEventKind.Damage, 1_000, mech, enemy, amount: 100));
        state.Apply(Event(NormalizedEventKind.Damage, 1_000, mechDrone, enemy, amount: 20));
        state.Apply(Event(NormalizedEventKind.Damage, 1_000, arrowCart, enemy, amount: 300));
        state.Apply(Event(NormalizedEventKind.Damage, 1_000, enemyPet, engineer, amount: 999));

        var rows = state.CreateSnapshot().Combat;
        Assert.Equal(420, rows.Single(x => x.Player == "Gearwright").Damage);
        Assert.Equal(999, rows.Single(x => x.Player == "Enemy").Damage); // the enemy's pet folds into the enemy
        Assert.Equal(2, rows.Count);
    }

    [Fact]
    public void DetailedViewListsEachPetUnderItsOwnerOtherwiseOnlyTheMergedRow()
    {
        var state = new EncounterState();
        var ranger = Actor(10, "Semimira", profession: 4, elite: 72, team: 1, self: true, instance: 7);
        var jellyfish = Actor(30, "Juvenile Blue Jellyfish", master: 7);
        var enemy = Actor(20, "Enemy", profession: 1, team: 2);
        state.Apply(Event(NormalizedEventKind.Agent, 0, ranger));
        state.Apply(Event(NormalizedEventKind.Damage, 1_000, ranger, enemy, amount: 11_111));
        state.Apply(Event(NormalizedEventKind.Damage, 1_000, jellyfish, enemy, amount: 1_508));
        var snapshot = state.CreateSnapshot();

        var merged = StatisticsProjection.Combat(snapshot);
        Assert.Equal(12_619, Assert.Single(merged).Damage);

        var detailed = StatisticsProjection.Combat(snapshot, showSummons: true);
        Assert.Equal(2, detailed.Count);
        Assert.Equal("Semimira", detailed[0].Player);
        Assert.Equal(12_619, detailed[0].Damage);
        Assert.Equal("   ↳ Juvenile Blue Jellyfish (Semimira)", detailed[1].Player);
        Assert.Equal(1_508, detailed[1].Damage);
    }

    [Fact]
    public void MetersShowYouYourSquadAndEnemiesButNotOtherAlliesOutsideTheSquad()
    {
        var state = new EncounterState();
        var me = Actor(10, "Semimira", profession: 4, elite: 72, team: 1, self: true, instance: 7);
        var squadMate = Actor(11, "Brightwing", profession: 1, team: 1, instance: 8);
        var stranger = Actor(12, "Passerby", profession: 6, team: 1, instance: 9);
        var strangerPet = Actor(31, "Juvenile Wolf", master: 9);
        var enemy = Actor(20, "Enemy", profession: 2, team: 2);
        state.Apply(Event(NormalizedEventKind.Agent, 0, me));
        state.Apply(Event(NormalizedEventKind.Agent, 0, squadMate));
        foreach (var attacker in new[] { me, squadMate, stranger, strangerPet })
            state.Apply(Event(NormalizedEventKind.Damage, 1_000, attacker, enemy, amount: 100));
        state.Apply(Event(NormalizedEventKind.Damage, 1_000, enemy, me, amount: 50));
        state.Apply(Event(NormalizedEventKind.Healing, 1_000, stranger, me, amount: 70));
        state.Apply(BoonById(1187, 1_000, stranger, stranger, 10_000));

        var snapshot = state.CreateSnapshot();
        Assert.Equal(new[] { "Brightwing", "Enemy", "Semimira" }, snapshot.Combat.Select(x => x.Player).OrderBy(x => x));
        Assert.Empty(snapshot.Healing);
        Assert.Empty(snapshot.Boons);

        // Someone who leaves the squad stays for the fight they were in, then drops off.
        state.Apply(Event(NormalizedEventKind.Agent, 0, squadMate) with { AgentChangeKind = 2 });
        Assert.Contains(state.CreateSnapshot().Combat, x => x.Player == "Brightwing");
        state.Reset(ReceivedAt);
        state.Apply(Event(NormalizedEventKind.Damage, 1_000, squadMate, enemy, amount: 100));
        Assert.DoesNotContain(state.CreateSnapshot().Combat, x => x.Player == "Brightwing");
    }

    [Fact]
    public void EachSummonsDamageGoesToItsOwnOwnerAcrossProfessions()
    {
        var state = new EncounterState();
        var druid = Actor(10, "Leafsong", profession: 4, elite: 5, team: 1, self: true, instance: 7);
        var untamed = Actor(11, "Wildheart", profession: 4, elite: 72, team: 1, instance: 8);
        var reaper = Actor(12, "Graveborn", profession: 8, elite: 34, team: 1, instance: 9);
        var bear = Actor(30, "Juvenile Bear", master: 7);
        var cat = Actor(31, "Juvenile Jungle Stalker", master: 8);
        var minion = Actor(32, "Flesh Golem", master: 9);
        var enemy = Actor(20, "Enemy", profession: 2, team: 2);
        foreach (var agent in new[] { druid, untamed, reaper })
            state.Apply(Event(NormalizedEventKind.Agent, 0, agent));
        state.Apply(Event(NormalizedEventKind.Damage, 1_000, bear, enemy, amount: 100));
        state.Apply(Event(NormalizedEventKind.Damage, 1_000, cat, enemy, amount: 200));
        state.Apply(Event(NormalizedEventKind.Damage, 1_000, minion, enemy, amount: 300));
        state.Apply(Event(NormalizedEventKind.Damage, 1_000, enemy, druid, amount: 9_999));
        state.Apply(Event(NormalizedEventKind.Damage, 1_000, Actor(40, "Veteran Wolf"), druid, amount: 50));

        var rows = state.CreateSnapshot().Combat;
        Assert.Equal(4, rows.Count); // three allies plus the enemy player; the NPC wolf is left out
        Assert.Contains(rows, r => r.Player == "Enemy" && r.Damage == 9_999);
        Assert.Contains(rows, r => r.Player == "Leafsong" && r.Profession == "Ranger • Druid" && r.Damage == 100);
        Assert.Contains(rows, r => r.Player == "Wildheart" && r.Profession == "Ranger • Untamed" && r.Damage == 200);
        Assert.Contains(rows, r => r.Player == "Graveborn" && r.Profession == "Necromancer • Reaper" && r.Damage == 300);
    }

    [Fact]
    public void InactivityUsesLastAcceptedCombatActivity()
    {
        var state = new EncounterState();
        var player = Actor(10, "Semimira", profession: 4, self: true);
        state.Apply(Event(NormalizedEventKind.Damage, 1_000, player, Actor(20, "Wolf"), amount: 100));

        Assert.False(state.ShouldReset(ReceivedAt.AddMinutes(4), TimeSpan.FromMinutes(5)));
        Assert.True(state.ShouldReset(ReceivedAt.AddMinutes(5), TimeSpan.FromMinutes(5)));
    }

    private static NormalizedCombatEvent Event(
        NormalizedEventKind kind,
        long time,
        NormalizedActor? actor,
        NormalizedActor? target = null,
        long amount = 0,
        string skillName = "",
        long duration = 0) =>
        new(kind, "test", ReceivedAt, time, actor, target, SkillName: skillName,
            Amount: amount, DurationMilliseconds: duration);

    private static NormalizedActor Actor(
        ulong id,
        string name,
        uint profession = 0,
        uint elite = 0,
        uint team = 0,
        bool self = false,
        ushort instance = 0,
        ushort master = 0) =>
        new(id, name, profession, elite, team, self, instance, master);
}
