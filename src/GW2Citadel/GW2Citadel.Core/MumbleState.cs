using System.Numerics;

namespace GW2Citadel.Core;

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
    uint ProcessId = 0)
{
    public float X => AvatarPosition.X;
    public float Y => AvatarPosition.Y;
    public float Z => AvatarPosition.Z;
    public bool IsCompassTopRight => (UiState & 4) != 0;
    public bool GameHasFocus => (UiState & 16) != 0;
}
