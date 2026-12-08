using System;
using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;

namespace GW2Citadel.Core;

public readonly record struct CombatChatRegion(int X, int Y, int Width, int Height)
{
    public bool IsValid => X >= 0 && Y >= 0 && Width is >= 32 and <= 3072 && Height is >= 12 and <= 1536;
}

public static class CombatChatReader
{
    // Do not window-match on titles. Other applications can display the game's name.
    public static bool TryGetForegroundGameWindow(out nint window)
    {
        window = NativeMethods.GetForegroundWindow();
        if (window == 0 || NativeMethods.IsIconic(window) ||
            NativeMethods.GetWindowThreadProcessId(window, out uint id) == 0) return false;
        try
        {
            using var process = Process.GetProcessById(checked((int)id));
            return process.MainWindowHandle == window &&
                (process.ProcessName.Equals("Gw2-64", StringComparison.OrdinalIgnoreCase) ||
                 process.ProcessName.Equals("Gw2", StringComparison.OrdinalIgnoreCase));
        }
        catch (Exception e) when (e is ArgumentException or InvalidOperationException or Win32Exception or OverflowException)
        {
            return false;
        }
    }

    public static Task<string[]> ReadAsync(CombatChatRegion region, CancellationToken token) =>
        Task.Run(() => Read(region, token), token);

    private static string[] Read(CombatChatRegion region, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        var originalDpi = SetThreadDpiAwarenessContext(new nint(-4)); // per-monitor v2
        byte[] pixels;
        try
        {
            if (!TryGetForegroundGameWindow(out var window))
                throw new InvalidOperationException("Focus the Guild Wars 2 window to read combat chat.");
            if (!region.IsValid || !NativeMethods.GetClientRect(window, out var bounds) ||
                (long)region.X + region.Width > bounds.Right || (long)region.Y + region.Height > bounds.Bottom)
                throw new InvalidOperationException("Select a combat-chat area inside the current game window.");
            pixels = CopyRegion(window, region);
            if (NativeMethods.GetForegroundWindow() != window)
                throw new InvalidOperationException("Focus the Guild Wars 2 window to read combat chat.");
        }
        finally
        {
            if (originalDpi != 0) SetThreadDpiAwarenessContext(originalDpi);
        }
        token.ThrowIfCancellationRequested();
        nint result = 0;
        try
        {
            int hr = RecognizeCombatChat(pixels, region.Width, region.Height, out result);
            if (hr == unchecked((int)0x80070717)) // ERROR_RESOURCE_LANG_NOT_FOUND
                throw new InvalidOperationException("Install English optical character recognition in Windows Language settings.");
            if (hr < 0)
                throw new InvalidOperationException($"Windows text recognition is unavailable (0x{hr:X8}).");
            token.ThrowIfCancellationRequested();
            return Marshal.PtrToStringBSTR(result).Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        }
        catch (Exception e) when (e is DllNotFoundException or BadImageFormatException or EntryPointNotFoundException)
        {
            throw new InvalidOperationException("The Windows x64 text reader is missing. Extract the entire GW2Citadel package.", e);
        }
        finally
        {
            if (result != 0) Marshal.FreeBSTR(result);
        }
    }

    // Window DC + SRCCOPY, without CAPTUREBLT, reads just the selected client rectangle.
    private static byte[] CopyRegion(nint window, CombatChatRegion region)
    {
        nint source = NativeMethods.GetDC(window);
        nint memory = 0, bitmap = 0, previous = 0;
        try
        {
            if (source == 0 || (memory = NativeMethods.CreateCompatibleDC(source)) == 0)
                throw new InvalidOperationException("Cannot read the game window. Try windowed or borderless mode.");
            var info = new NativeMethods.BitmapInfo
            {
                Header = new NativeMethods.BitmapInfoHeader
                {
                    Size = (uint)Marshal.SizeOf<NativeMethods.BitmapInfoHeader>(),
                    Width = region.Width, Height = -region.Height, Planes = 1, BitCount = 32
                }
            };
            bitmap = NativeMethods.CreateDIBSection(source, ref info, NativeMethods.DibRgbColors, out var bits, 0, 0);
            if (bitmap == 0 || bits == 0 || (previous = NativeMethods.SelectObject(memory, bitmap)) is 0 or -1 ||
                !NativeMethods.BitBlt(memory, 0, 0, region.Width, region.Height, source, region.X, region.Y, NativeMethods.SourceCopy) ||
                !GdiFlush())
                throw new InvalidOperationException("Cannot read combat chat. Try windowed or borderless mode.");
            byte[] pixels = new byte[checked(region.Width * region.Height * 4)];
            Marshal.Copy(bits, pixels, 0, pixels.Length);
            return pixels;
        }
        finally
        {
            if (previous != 0 && previous != -1) NativeMethods.SelectObject(memory, previous);
            if (bitmap != 0) NativeMethods.DeleteObject(bitmap);
            if (memory != 0) NativeMethods.DeleteDC(memory);
            if (source != 0) NativeMethods.ReleaseDC(window, source);
        }
    }

    [DllImport("user32.dll", ExactSpelling = true)]
    private static extern nint SetThreadDpiAwarenessContext(nint context);

    [DllImport("gdi32.dll", ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GdiFlush();

    [DllImport("GW2Citadel.Ocr.dll", ExactSpelling = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.AssemblyDirectory | DllImportSearchPath.System32)]
    private static extern int RecognizeCombatChat([In] byte[] pixels, int width, int height, out nint lines);
}
