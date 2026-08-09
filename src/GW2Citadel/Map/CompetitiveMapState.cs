using System;
using System.Collections.Generic;

namespace GW2Citadel.Map;

public sealed record WvwTeamWorlds(
    IReadOnlyList<int> Red,
    IReadOnlyList<int> Green,
    IReadOnlyList<int> Blue);

public sealed record WvwTeamScores(int Red, int Green, int Blue);

public sealed record WvwObjectiveState(
    string Id,
    string Type,
    CompetitiveTeam Owner,
    DateTimeOffset? LastFlipped = null,
    string GuildId = "");

public sealed record WvwMatchDocument(
    string Id,
    WvwTeamWorlds Worlds,
    WvwTeamScores Scores,
    IReadOnlyList<WvwObjectiveState> Objectives);

public sealed record CompetitiveMapState(
    MapMode Mode,
    string MatchId,
    CompetitiveTeam AssignedTeam,
    WvwTeamScores Scores,
    IReadOnlyList<WvwObjectiveState> Objectives,
    DateTimeOffset LastUpdated,
    string Status);
