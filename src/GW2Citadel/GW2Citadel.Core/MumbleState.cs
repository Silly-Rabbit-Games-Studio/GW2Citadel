using System.Numerics;

namespace GW2Citadel.Core;

public readonly record struct MumbleState(
    bool IsConnected,
    uint UiTick,
    int MapId,
    Vector3 AvatarPosition,
    Vector3 AvatarFront)
{
    public float X => AvatarPosition.X;
    public float Y => AvatarPosition.Y;
    public float Z => AvatarPosition.Z;
}
