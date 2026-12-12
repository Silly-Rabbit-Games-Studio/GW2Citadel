using System.Runtime.InteropServices;

namespace GW2Citadel.Core;

internal static class NativeMethods
{
	internal const uint DibRgbColors = 0;
	internal const uint BiRgb = 0;
	internal const uint SourceCopy = 0x00CC0020;
	internal const uint CaptureLayeredWindows = 0x40000000;

	[DllImport("user32.dll", EntryPoint = "GetWindowLongW", ExactSpelling = true)]
	internal static extern int GetWindowLong(nint window, int index);

	[DllImport("user32.dll", EntryPoint = "SetWindowLongW", ExactSpelling = true)]
	internal static extern int SetWindowLong(nint window, int index, int value);

	[DllImport("user32.dll", ExactSpelling = true)]
	internal static extern nint GetForegroundWindow();

	[DllImport("user32.dll", ExactSpelling = true, SetLastError = true)]
	[return: MarshalAs(UnmanagedType.Bool)]
	internal static extern bool GetClientRect(nint window, out NativeRect rectangle);

	[DllImport("user32.dll", ExactSpelling = true, SetLastError = true)]
	[return: MarshalAs(UnmanagedType.Bool)]
	internal static extern bool ClientToScreen(nint window, ref NativePoint point);

	[DllImport("user32.dll", ExactSpelling = true)]
	[return: MarshalAs(UnmanagedType.Bool)]
	internal static extern bool IsIconic(nint window);

	[DllImport("user32.dll", ExactSpelling = true)]
	internal static extern uint GetWindowThreadProcessId(nint window, out uint processId);

	[DllImport("user32.dll", ExactSpelling = true, SetLastError = true)]
	internal static extern nint GetDC(nint window);

	[DllImport("user32.dll", ExactSpelling = true)]
	internal static extern int ReleaseDC(nint window, nint deviceContext);

	[DllImport("gdi32.dll", ExactSpelling = true, SetLastError = true)]
	internal static extern nint CreateCompatibleDC(nint deviceContext);

	[DllImport("gdi32.dll", ExactSpelling = true, SetLastError = true)]
	[return: MarshalAs(UnmanagedType.Bool)]
	internal static extern bool DeleteDC(nint deviceContext);

	[DllImport("gdi32.dll", ExactSpelling = true, SetLastError = true)]
	internal static extern nint CreateDIBSection(
		nint deviceContext,
		ref BitmapInfo bitmapInfo,
		uint usage,
		out nint bits,
		nint section,
		uint offset);

	[DllImport("gdi32.dll", ExactSpelling = true, SetLastError = true)]
	internal static extern nint SelectObject(nint deviceContext, nint graphicObject);

	[DllImport("gdi32.dll", ExactSpelling = true, SetLastError = true)]
	[return: MarshalAs(UnmanagedType.Bool)]
	internal static extern bool DeleteObject(nint graphicObject);

	[DllImport("gdi32.dll", ExactSpelling = true, SetLastError = true)]
	[return: MarshalAs(UnmanagedType.Bool)]
	internal static extern bool BitBlt(
		nint destination,
		int destinationX,
		int destinationY,
		int width,
		int height,
		nint source,
		int sourceX,
		int sourceY,
		uint rasterOperation);

	[StructLayout(LayoutKind.Sequential)]
	internal struct NativePoint
	{
		internal int X;
		internal int Y;
	}

	[StructLayout(LayoutKind.Sequential)]
	internal struct NativeRect
	{
		internal int Left;
		internal int Top;
		internal int Right;
		internal int Bottom;
	}

	[StructLayout(LayoutKind.Sequential)]
	internal struct BitmapInfoHeader
	{
		internal uint Size;
		internal int Width;
		internal int Height;
		internal ushort Planes;
		internal ushort BitCount;
		internal uint Compression;
		internal uint SizeImage;
		internal int XPixelsPerMeter;
		internal int YPixelsPerMeter;
		internal uint ColorsUsed;
		internal uint ColorsImportant;
	}

	[StructLayout(LayoutKind.Sequential)]
	internal struct BitmapInfo
	{
		internal BitmapInfoHeader Header;
	}
}
