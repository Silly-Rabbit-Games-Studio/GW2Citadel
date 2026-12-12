namespace GW2Citadel.Statistics;

public enum ActorKind
{
    Player,
    Enemy,
    Npc,
    Pet,
    Siege
}

public sealed record ActorIdentity(
    ulong AgentId,
    string DisplayName,
    string Profession,
    ActorKind Kind,
    bool IsFriendly);

public sealed record AgentObservation(
    ulong AgentId,
    ushort InstanceId,
    string? Name,
    uint Profession,
    uint Elite,
    uint Team,
    bool IsSelf,
    bool IsNpc,
    ushort MasterInstanceId)
{
    public static AgentObservation Player(ulong id, string? name, uint team = 0, uint profession = 1, uint elite = 0, bool isSelf = false) =>
        new(id, 0, name, profession, elite, team, isSelf, false, 0);
}
