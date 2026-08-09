namespace GW2Citadel.Core;

public readonly record struct MumbleState(bool IsConnected, uint UiTick, int MapId, float X, float Y, float Z);
