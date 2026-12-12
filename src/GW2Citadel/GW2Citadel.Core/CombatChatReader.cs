using System;
using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Win32.SafeHandles;

namespace GW2Citadel.Core;

public readonly record struct CombatChatRegion(int X, int Y, int Width, int Height)
{
    public bool IsValid => X >= 0 && Y >= 0 && Width is >= 32 and <= 3072 && Height is >= 12 and <= 1536;
}

public sealed class CombatChatReader : IDisposable
{
    private CaptureHandle? _capture;
    private nint _window;
    private long _retryAt;
    private int _missingFrames;
    private int _captureError;
    private CombatChatRegion _lastRegion;
    private string[]? _lastLines;

    // Do not window-match on titles. Other applications can display the game's name.
    public static bool TryGetForegroundGameWindow(out nint window)
    {
        window = NativeMethods.GetForegroundWindow();
        if (window == 0 || NativeMethods.IsIconic(window) || !IsWindowVisible(window) ||
            NativeMethods.GetWindowThreadProcessId(window, out uint id) == 0) return false;
        try
        {
            using var process = Process.GetProcessById(checked((int)id));
            // The launcher and the rendered game can have different top-level
            // windows in the same process. Check who owns the foreground HWND.
            return process.ProcessName.Equals("Gw2-64", StringComparison.OrdinalIgnoreCase) ||
                   process.ProcessName.Equals("Gw2", StringComparison.OrdinalIgnoreCase);
        }
        catch (Exception e) when (e is ArgumentException or InvalidOperationException or Win32Exception or OverflowException)
        {
            return false;
        }
    }

    public static Task<string[]> ReadAsync(CombatChatRegion region, CancellationToken token) =>
        Task.Run(() =>
        {
            using var reader = new CombatChatReader();
            return reader.Read(region, token);
        }, token);

    public Task<string[]> ReadFrameAsync(CombatChatRegion region, CancellationToken token) =>
        Task.Run(() => Read(region, token), token);

    public void Dispose()
    {
        _capture?.Dispose();
        _capture = null;
        _lastLines = null;
        _window = 0;
        _retryAt = 0;
        _missingFrames = 0;
        _captureError = 0;
    }

    private string[] Read(CombatChatRegion region, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        var originalDpi = SetThreadDpiAwarenessContext(new nint(-4)); // per-monitor v2
        if (originalDpi == 0)
            throw new InvalidOperationException("Windows could not verify the display scale for the selected chat area.");
        byte[] pixels;
        bool fromGameSurface;
        try
        {
            if (!TryGetForegroundGameWindow(out var window))
            {
                Dispose();
                throw new InvalidOperationException("Focus the Guild Wars 2 window to read combat chat.");
            }
            if (window != _window)
            {
                Dispose();
                _window = window;
            }
            if (!region.IsValid || !NativeMethods.GetClientRect(window, out var bounds) ||
                (long)region.X + region.Width > bounds.Right || (long)region.Y + region.Height > bounds.Bottom)
            {
                Dispose();
                throw new InvalidOperationException("Select a combat-chat area inside the current game window.");
            }
            if (_lastRegion != region) _lastLines = null;
            _lastRegion = region;
            byte[]? crop = null;
            try
            {
                if (_capture == null && Environment.TickCount64 >= _retryAt)
                {
                    int hr = OpenGameCapture(window, out var opened);
                    _captureError = hr;
                    if (hr == 0) { _capture = opened; _missingFrames = 0; }
                    else { opened.Dispose(); _retryAt = Environment.TickCount64 + 15000; }
                }
                if (_capture != null)
                {
                    crop = new byte[checked(region.Width * region.Height * 4)];
                    int hr = ReadGameCapture(_capture, region.X, region.Y, region.Width, region.Height, crop, _lastLines == null ? 1 : 0);
                    if (hr == 1 && _lastLines != null && NativeMethods.GetForegroundWindow() == window) return _lastLines;
                    if (hr == unchecked((int)0x800704D5)) // ERROR_RETRY after a resize
                    {
                        _lastLines = null;
                        throw new InvalidOperationException("Resizing the capture to the game window.");
                    }
                    if (hr != 0)
                    {
                        crop = null;
                        _lastLines = null;
                        if (hr == 1 && ++_missingFrames < 3)
                            throw new InvalidOperationException("Waiting for a game frame. Keep the combat tab visible in the focused game.");
                        _captureError = hr;
                        _capture.Dispose();
                        _capture = null;
                        _retryAt = Environment.TickCount64 + 15000;
                    }
                }
            }
            catch (Exception e) when (e is DllNotFoundException or BadImageFormatException or EntryPointNotFoundException)
            {
                crop = null;
                _lastLines = null;
                _retryAt = Environment.TickCount64 + 15000;
            }
            fromGameSurface = crop != null;
            token.ThrowIfCancellationRequested();
            if (NativeMethods.GetForegroundWindow() != window)
            {
                Dispose();
                throw new InvalidOperationException("Focus the Guild Wars 2 window to read combat chat.");
            }
            pixels = crop ?? CopyVisibleRegion(window, region);
            if (!TryGetForegroundGameWindow(out var current) || current != window)
            {
                Dispose();
                throw new InvalidOperationException("Focus the Guild Wars 2 window to read combat chat.");
            }
            if (IsUniform(pixels))
            {
                _lastLines = null;
                if (_captureError == unchecked((int)0x80070005))
                    throw new InvalidOperationException("Windows denied game-window capture and the fallback sees a blank area. Check screenshot permissions and show the combat tab in windowed or borderless mode.");
                throw new InvalidOperationException("The selected chat area is blank. Show the combat messages and select their lines in windowed or borderless mode.");
            }
        }
        finally
        {
            SetThreadDpiAwarenessContext(originalDpi);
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
            var lines = Marshal.PtrToStringBSTR(result).Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            _lastLines = fromGameSurface ? lines : null;
            if (fromGameSurface) _missingFrames = 0;
            return lines;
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

    private static bool IsUniform(byte[] pixels)
    {
        for (var i = 4; i < pixels.Length; i += 4)
            if (pixels[i] != pixels[0] || pixels[i + 1] != pixels[1] || pixels[i + 2] != pixels[2]) return false;
        return true;
    }

    // A DirectX window DC can contain only its blank GDI background. Read back
    // the composed rectangle only when the game owns every part of that area.
    private static byte[] CopyVisibleRegion(nint window, CombatChatRegion region)
    {
        var before = GetUncoveredCrop(window, region);
        nint source = NativeMethods.GetDC(0);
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
                !NativeMethods.BitBlt(memory, 0, 0, region.Width, region.Height, source, before.X, before.Y, NativeMethods.SourceCopy) ||
                !GdiFlush())
                throw new InvalidOperationException("Cannot read combat chat. Try windowed or borderless mode.");
            if (GetUncoveredCrop(window, region) != before)
                throw new InvalidOperationException("The game window moved. Waiting for its new position.");
            byte[] pixels = new byte[checked(region.Width * region.Height * 4)];
            Marshal.Copy(bits, pixels, 0, pixels.Length);
            return pixels;
        }
        finally
        {
            if (previous != 0 && previous != -1) NativeMethods.SelectObject(memory, previous);
            if (bitmap != 0) NativeMethods.DeleteObject(bitmap);
            if (memory != 0) NativeMethods.DeleteDC(memory);
            if (source != 0) NativeMethods.ReleaseDC(0, source);
        }
    }

    private static (int X, int Y, int ClientWidth, int ClientHeight) GetUncoveredCrop(nint window, CombatChatRegion region)
    {
        var origin = new NativeMethods.NativePoint { X = region.X, Y = region.Y };
        if (!TryGetForegroundGameWindow(out var current) || current != window || !NativeMethods.ClientToScreen(window, ref origin))
            throw new InvalidOperationException("Focus the Guild Wars 2 window to read combat chat.");
        if (!NativeMethods.GetClientRect(window, out var client) || region.X > client.Right - region.Width ||
            region.Y > client.Bottom - region.Height)
            throw new InvalidOperationException("Select a combat-chat area inside the current game window.");
        var rect = new NativeMethods.NativeRect { Left = origin.X, Top = origin.Y,
            Right = checked(origin.X + region.Width), Bottom = checked(origin.Y + region.Height) };
        nint monitor = MonitorFromRect(ref rect, 0);
        var info = new MonitorInfo { Size = Marshal.SizeOf<MonitorInfo>() };
        if (monitor == 0 || !GetMonitorInfoW(monitor, ref info) || rect.Left < info.Monitor.Left ||
            rect.Top < info.Monitor.Top || rect.Right > info.Monitor.Right || rect.Bottom > info.Monitor.Bottom)
            throw new InvalidOperationException("Keep the entire selected combat-chat area visible on one monitor.");

        bool intersects(NativeMethods.NativeRect other) =>
            other.Left < rect.Right && other.Right > rect.Left && other.Top < rect.Bottom && other.Bottom > rect.Top;
        NativeMethods.GetWindowThreadProcessId(window, out uint gameProcess);
        bool coveredByChild = false;
        EnumChildWindows(window, (child, _) =>
        {
            if (IsWindowVisible(child) && NativeMethods.GetWindowThreadProcessId(child, out uint process) != 0 &&
                process != gameProcess && (!GetWindowRect(child, out var other) || intersects(other)))
                coveredByChild = true;
            return !coveredByChild;
        }, 0);
        if (coveredByChild)
            throw new InvalidOperationException("Uncover the selected combat messages so the window reader can see them.");
        nint above = window;
        // Even a small topmost popup can cover text inside the rectangle.
        // Check whole window bounds, including transparent regions, on both sides of the GDI copy.
        for (int count = 0; count < 512; count++)
        {
            above = GetWindow(above, 3); // GW_HWNDPREV
            if (above == 0) return (origin.X, origin.Y, client.Right, client.Bottom);
            if (!IsWindowVisible(above) || NativeMethods.IsIconic(above)) continue;
            if (DwmGetWindowAttribute(above, 14, out int cloaked, sizeof(int)) == 0 && cloaked != 0) continue;
            if (!GetWindowRect(above, out var other)) break;
            if (intersects(other)) break;
        }
        throw new InvalidOperationException("Uncover the selected combat messages so the window reader can see them.");
    }

    [DllImport("user32.dll", ExactSpelling = true)]
    private static extern nint SetThreadDpiAwarenessContext(nint context);

    [DllImport("user32.dll", ExactSpelling = true)]
    private static extern bool IsWindowVisible(nint window);

    [DllImport("user32.dll", ExactSpelling = true)]
    private static extern nint GetWindow(nint window, uint command);

    [DllImport("user32.dll", ExactSpelling = true)]
    private static extern bool GetWindowRect(nint window, out NativeMethods.NativeRect rectangle);

    private delegate bool EnumWindow(nint window, nint parameter);

    [DllImport("user32.dll", ExactSpelling = true)]
    private static extern bool EnumChildWindows(nint parent, EnumWindow callback, nint parameter);

    [StructLayout(LayoutKind.Sequential)]
    private struct MonitorInfo
    {
        internal int Size;
        internal NativeMethods.NativeRect Monitor;
        internal NativeMethods.NativeRect WorkArea;
        internal uint Flags;
    }

    [DllImport("user32.dll", ExactSpelling = true)]
    private static extern nint MonitorFromRect(ref NativeMethods.NativeRect rect, uint flags);

    [DllImport("user32.dll", ExactSpelling = true)]
    private static extern bool GetMonitorInfoW(nint monitor, ref MonitorInfo info);

    [DllImport("dwmapi.dll", ExactSpelling = true)]
    private static extern int DwmGetWindowAttribute(nint window, uint attribute, out int value, int size);

    private sealed class CaptureHandle : SafeHandleZeroOrMinusOneIsInvalid
    {
        public CaptureHandle() : base(true) {}
        protected override bool ReleaseHandle() { CloseGameCapture(handle); return true; }
    }

    [DllImport("GW2Citadel.Ocr.dll", ExactSpelling = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.AssemblyDirectory | DllImportSearchPath.System32)]
    private static extern int OpenGameCapture(nint window, out CaptureHandle capture);

    [DllImport("GW2Citadel.Ocr.dll", ExactSpelling = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.AssemblyDirectory | DllImportSearchPath.System32)]
    private static extern int ReadGameCapture(CaptureHandle capture, int x, int y, int width, int height, [Out] byte[] pixels, int firstFrame);

    [DllImport("GW2Citadel.Ocr.dll", ExactSpelling = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.AssemblyDirectory | DllImportSearchPath.System32)]
    private static extern void CloseGameCapture(nint capture);

    [DllImport("gdi32.dll", ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GdiFlush();

    [DllImport("GW2Citadel.Ocr.dll", ExactSpelling = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.AssemblyDirectory | DllImportSearchPath.System32)]
    private static extern int RecognizeCombatChat([In] byte[] pixels, int width, int height, out nint lines);
}
