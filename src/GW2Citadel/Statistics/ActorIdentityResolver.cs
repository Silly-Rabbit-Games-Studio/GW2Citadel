using System;
using GW2Citadel.Core;

namespace GW2Citadel.Statistics;

public sealed class ActorIdentityResolver
{
    private uint? _localTeam;

    public void SetLocalTeam(uint team) => _localTeam = team == 0 ? null : team;

    public ActorIdentity Resolve(AgentObservation observation)
    {
        var isPlayer = observation.Profession is >= 1 and <= 9 && !observation.IsNpc;
        var friendly = observation.IsSelf || (observation.Team != 0 && _localTeam == observation.Team);
        var suppliedName = IsPlaceholder(observation.Name) ? null : observation.Name!.Trim();

        if (isPlayer)
        {
            var kind = friendly ? ActorKind.Player : ActorKind.Enemy;
            var display = friendly ? suppliedName ?? (observation.IsSelf ? "Player" : "Ally") : "Enemy";
            return new ActorIdentity(observation.AgentId, display, ProfessionCatalog.Display(observation.Profession, observation.Elite), kind, friendly);
        }

        var name = suppliedName ?? "NPC";
        var npcKind = SiegeClassifier.IsSiege(name) ? ActorKind.Siege : observation.MasterInstanceId != 0 ? ActorKind.Pet : ActorKind.Npc;
        var type = npcKind switch
        {
            ActorKind.Siege => "WvW Siege",
            ActorKind.Pet => "NPC Pet/Summon",
            _ => "NPC/Creature"
        };
        return new ActorIdentity(observation.AgentId, name, type, npcKind, friendly);
    }

    public static bool IsPlaceholder(string? name) =>
        string.IsNullOrWhiteSpace(name) ||
        string.Equals(name.Trim(), "0", StringComparison.OrdinalIgnoreCase) ||
        string.Equals(name.Trim(), "Area", StringComparison.OrdinalIgnoreCase);
}
