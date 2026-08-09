using System;
using GW2Citadel.Core;

namespace GW2Citadel.MarkerMirror;

public sealed class PixelFrame
{
    public PixelFrame(
        int width,
        int height,
        ReadOnlyMemory<uint> pixels,
        PixelRect clientRectangle,
        MumbleState state)
    {
        if (width <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(width));
        }

        if (height <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(height));
        }

        if (pixels.Length != checked(width * height))
        {
            throw new ArgumentException("The pixel buffer must contain exactly width times height pixels.", nameof(pixels));
        }

        Width = width;
        Height = height;
        Pixels = pixels;
        ClientRectangle = clientRectangle;
        State = state;
    }

    public int Width { get; }
    public int Height { get; }
    // Pixels use packed 0xAARRGGBB values, matching a little-endian 32-bit BGRA DIB.
    public ReadOnlyMemory<uint> Pixels { get; }
    public PixelRect ClientRectangle { get; }
    public MumbleState State { get; }

    public uint GetPixel(int x, int y)
    {
        if ((uint)x >= (uint)Width)
        {
            throw new ArgumentOutOfRangeException(nameof(x));
        }

        if ((uint)y >= (uint)Height)
        {
            throw new ArgumentOutOfRangeException(nameof(y));
        }

        return Pixels.Span[(y * Width) + x];
    }
}
