using System;
using GW2Citadel.Core;

namespace GW2Citadel.MarkerMirror;

public readonly record struct PixelRect(int X, int Y, int Width, int Height)
{
    public bool IsValid => Width > 0 && Height > 0;
}

public static class MinimapGeometry
{
    private const int EdgeInset = 10;
    private const int CompassChromeGutter = 10;
    private const int MinimumCompassDimension = 100;

    public static PixelRect Locate(PixelRect client, MumbleState state)
    {
        int width = state.CompassWidth;
        int height = state.CompassHeight;
        if (!client.IsValid ||
            width < MinimumCompassDimension ||
            height < MinimumCompassDimension ||
            width > client.Width ||
            height > client.Height)
        {
            return default;
        }

        long clientRight = (long)client.X + client.Width;
        long clientBottom = (long)client.Y + client.Height;
        long x = Math.Clamp(
            clientRight - EdgeInset - CompassChromeGutter - width,
            client.X,
            clientRight - width);
        long desiredY = state.IsCompassTopRight
            ? (long)client.Y + EdgeInset
            : clientBottom - EdgeInset - height;
        long y = Math.Clamp(desiredY, client.Y, clientBottom - height);

        if (x < int.MinValue || x > int.MaxValue || y < int.MinValue || y > int.MaxValue)
        {
            return default;
        }

        return new PixelRect((int)x, (int)y, width, height);
    }
}
