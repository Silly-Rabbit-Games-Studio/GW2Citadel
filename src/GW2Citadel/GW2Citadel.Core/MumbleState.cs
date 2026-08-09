using System.Numerics;

namespace GW2Citadel.Core;

public readonly record struct MumbleLocationKey(
    uint ProcessId,
    int MapId,
    uint ShardId,
    uint InstanceId);

public readonly record struct MumbleState(
    bool IsConnected,
    uint UiTick,
    int MapId,
    Vector3 AvatarPosition,
    Vector3 AvatarFront,
    uint UiState = 0,
    ushort CompassWidth = 0,
    ushort CompassHeight = 0,
    float CompassRotation = 0,
    float PlayerContinentX = 0,
    float PlayerContinentY = 0,
    float MapCenterX = 0,
    float MapCenterY = 0,
    float MapScale = 0,
    uint ProcessId = 0,
    uint MapType = 0,
    uint ShardId = 0,
    uint InstanceId = 0,
    uint BuildId = 0,
    bool IsCommander = false)
{
    public float X => AvatarPosition.X;
    public float Y => AvatarPosition.Y;
    public float Z => AvatarPosition.Z;
    public bool IsCompassTopRight => (UiState & 4) != 0;
    public bool GameHasFocus => (UiState & 16) != 0;
    public MumbleLocationKey LocationKey => new(ProcessId, MapId, ShardId, InstanceId);

    // ArenaNet's documented Mumble map types. Competitive continent fields
    // are stale in PvP/WvW, so unknown types also fail closed unless verified
    // map metadata supplies an AvatarPosition conversion.
    public bool IsCompetitiveMap => MapType is 2 or 3 or 6 or 8 or >= 9 and <= 15;
    public bool HasReliableContinentCoordinates => MapType is 4 or 5 or 7;

    public MumbleState RequireRunningGame(bool gameRunning) => gameRunning ? this : default;
}
