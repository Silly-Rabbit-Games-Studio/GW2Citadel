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
    string GuildId = "")
{
    public int MapId { get; init; }
    public string Name { get; init; } = Id;
    public MapPoint? Position { get; init; }
    public bool IsLabelPosition { get; init; }
}

public sealed record WvwMatchMap(int Id, IReadOnlyList<WvwObjectiveState> Objectives)
{
    public int HomeTeamId { get; init; }
}

public sealed record WvwMatchDocument(
    string Id,
    WvwTeamWorlds Worlds,
    WvwTeamScores Scores,
    IReadOnlyList<WvwMatchMap> Maps);

public sealed record CompetitiveMapState(
    MapMode Mode,
    string MatchId,
    CompetitiveTeam AssignedTeam,
    WvwTeamScores Scores,
    IReadOnlyList<WvwObjectiveState> Objectives,
    DateTimeOffset LastUpdated,
    string Status)
{
    public int MapId { get; init; }
    public bool HasLiveOwnership { get; init; }
    public int FollowedTeamId { get; init; }
    public int HomeTeamId { get; init; }
}
