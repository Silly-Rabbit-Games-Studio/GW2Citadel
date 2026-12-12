using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using GW2Citadel.Core;

namespace GW2Citadel.MarkerMirror;

public sealed class WindowsMinimapCapture : IMinimapCapture
{
    private static readonly nint InvalidGraphicObject = new(-1);

    private readonly SemaphoreSlim _captureGate = new(1, 1);
    private nint _memoryDeviceContext;
    private nint _bitmap;
    private nint _previousBitmap;
    private nint _bits;
    private int _width;
    private int _height;
    private uint _targetProcessId;
    private bool _disposed;

    public async Task<MinimapCaptureResult> CaptureAsync(
        MumbleState state,
        CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (!OperatingSystem.IsWindows())
        {
            return MinimapCaptureResult.Unavailable();
        }

        await _captureGate.WaitAsync(token).ConfigureAwait(false);
        try
        {
            ThrowIfDisposed();
            token.ThrowIfCancellationRequested();
            return await Task.Run(() => Capture(state, token), token).ConfigureAwait(false);
        }
        finally
        {
            _captureGate.Release();
        }
    }

    public void Dispose()
    {
        _captureGate.Wait();
        try
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            ReleaseCaptureResources();
        }
        finally
        {
            _captureGate.Release();
        }
    }

    public void ReleaseTarget()
    {
        _captureGate.Wait();
        try
        {
            if (!_disposed)
            {
                ReleaseCaptureResources();
            }
        }
        finally
        {
            _captureGate.Release();
        }
    }

    private unsafe MinimapCaptureResult Capture(
        MumbleState state,
        CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (!state.IsConnected || state.ProcessId == 0)
        {
            ReleaseCaptureResources();
            return MinimapCaptureResult.Unavailable();
        }

        if (_targetProcessId != 0 && _targetProcessId != state.ProcessId)
        {
            ReleaseCaptureResources();
        }

        _targetProcessId = state.ProcessId;

        nint foregroundWindow = NativeMethods.GetForegroundWindow();
        if (foregroundWindow == nint.Zero ||
            NativeMethods.GetWindowThreadProcessId(foregroundWindow, out uint foregroundProcessId) == 0 ||
            !ForegroundCapturePolicy.CanCapture(
                foregroundProcessId,
                state.ProcessId,
                (uint)Environment.ProcessId))
        {
            return MinimapCaptureResult.Unavailable();
        }

        nint window = foregroundProcessId == state.ProcessId
            ? foregroundWindow
            : FindMainWindow(state.ProcessId);
        if (window == nint.Zero ||
            NativeMethods.GetWindowThreadProcessId(window, out uint targetProcessId) == 0 ||
            targetProcessId != state.ProcessId)
        {
            return MinimapCaptureResult.Unavailable();
        }

        if (NativeMethods.IsIconic(window))
        {
            return MinimapCaptureResult.Minimized();
        }

        if (!NativeMethods.GetClientRect(window, out NativeMethods.NativeRect clientBounds))
        {
            return MinimapCaptureResult.Unavailable();
        }

        long clientWidth = (long)clientBounds.Right - clientBounds.Left;
        long clientHeight = (long)clientBounds.Bottom - clientBounds.Top;
        if (clientWidth <= 0 || clientHeight <= 0 ||
            clientWidth > int.MaxValue || clientHeight > int.MaxValue)
        {
            return MinimapCaptureResult.InvalidGeometry();
        }

        var clientOrigin = new NativeMethods.NativePoint
        {
            X = clientBounds.Left,
            Y = clientBounds.Top
        };
        if (!NativeMethods.ClientToScreen(window, ref clientOrigin))
        {
            return MinimapCaptureResult.Unavailable();
        }

        var clientRectangle = new PixelRect(
            clientOrigin.X,
            clientOrigin.Y,
            (int)clientWidth,
            (int)clientHeight);
        PixelRect minimap = MinimapGeometry.Locate(clientRectangle, state);
        long pixelCount = (long)minimap.Width * minimap.Height;
        if (!minimap.IsValid || pixelCount <= 0 || pixelCount > int.MaxValue / sizeof(uint))
        {
            return MinimapCaptureResult.InvalidGeometry();
        }

        nint sourceDeviceContext = NativeMethods.GetDC(window);
        if (sourceDeviceContext == nint.Zero)
        {
            return MinimapCaptureResult.Unavailable();
        }

        try
        {
            if (!EnsureCaptureResources(sourceDeviceContext, minimap.Width, minimap.Height))
            {
                return MinimapCaptureResult.Unavailable();
            }

            int sourceX = minimap.X - clientRectangle.X;
            int sourceY = minimap.Y - clientRectangle.Y;
            if (!NativeMethods.BitBlt(
                    _memoryDeviceContext,
                    0,
                    0,
                    minimap.Width,
                    minimap.Height,
                    sourceDeviceContext,
                    sourceX,
                    sourceY,
                    NativeMethods.SourceCopy | NativeMethods.CaptureLayeredWindows))
            {
                return MinimapCaptureResult.Unavailable();
            }

            token.ThrowIfCancellationRequested();
            var pixels = new uint[(int)pixelCount];
            new ReadOnlySpan<uint>((void*)_bits, pixels.Length).CopyTo(pixels);
            return MinimapCaptureResult.Captured(
                new PixelFrame(
                    minimap.Width,
                    minimap.Height,
                    pixels,
                    clientRectangle,
                    state));
        }
        finally
        {
            NativeMethods.ReleaseDC(window, sourceDeviceContext);
        }
    }

    private bool EnsureCaptureResources(
        nint sourceDeviceContext,
        int width,
        int height)
    {
        if (_memoryDeviceContext != nint.Zero &&
            _bitmap != nint.Zero &&
            _bits != nint.Zero &&
            _width == width &&
            _height == height)
        {
            return true;
        }

        ReleaseCaptureResources();

        nint memoryDeviceContext = NativeMethods.CreateCompatibleDC(sourceDeviceContext);
        if (memoryDeviceContext == nint.Zero)
        {
            return false;
        }

        var bitmapInfo = new NativeMethods.BitmapInfo
        {
            Header = new NativeMethods.BitmapInfoHeader
            {
                Size = (uint)Marshal.SizeOf<NativeMethods.BitmapInfoHeader>(),
                Width = width,
                Height = -height,
                Planes = 1,
                BitCount = 32,
                Compression = NativeMethods.BiRgb,
                SizeImage = checked((uint)(width * height * sizeof(uint)))
            }
        };
        nint bitmap = NativeMethods.CreateDIBSection(
            sourceDeviceContext,
            ref bitmapInfo,
            NativeMethods.DibRgbColors,
            out nint bits,
            nint.Zero,
            0);
        if (bitmap == nint.Zero || bits == nint.Zero)
        {
            if (bitmap != nint.Zero)
            {
                NativeMethods.DeleteObject(bitmap);
            }

            NativeMethods.DeleteDC(memoryDeviceContext);
            return false;
        }

        nint previousBitmap = NativeMethods.SelectObject(memoryDeviceContext, bitmap);
        if (previousBitmap == nint.Zero || previousBitmap == InvalidGraphicObject)
        {
            NativeMethods.DeleteObject(bitmap);
            NativeMethods.DeleteDC(memoryDeviceContext);
            return false;
        }

        _memoryDeviceContext = memoryDeviceContext;
        _bitmap = bitmap;
        _previousBitmap = previousBitmap;
        _bits = bits;
        _width = width;
        _height = height;
        return true;
    }

    private static nint FindMainWindow(uint processId)
    {
        try
        {
            using Process process = Process.GetProcessById(checked((int)processId));
            return process.MainWindowHandle;
        }
        catch (ArgumentException)
        {
            return nint.Zero;
        }
        catch (InvalidOperationException)
        {
            return nint.Zero;
        }
        catch (OverflowException)
        {
            return nint.Zero;
        }
    }

    private void ReleaseCaptureResources()
    {
        if (_memoryDeviceContext != nint.Zero && _previousBitmap != nint.Zero)
        {
            NativeMethods.SelectObject(_memoryDeviceContext, _previousBitmap);
        }

        if (_bitmap != nint.Zero)
        {
            NativeMethods.DeleteObject(_bitmap);
        }

        if (_memoryDeviceContext != nint.Zero)
        {
            NativeMethods.DeleteDC(_memoryDeviceContext);
        }

        _memoryDeviceContext = nint.Zero;
        _bitmap = nint.Zero;
        _previousBitmap = nint.Zero;
        _bits = nint.Zero;
        _width = 0;
        _height = 0;
        _targetProcessId = 0;
    }

    private void ThrowIfDisposed() =>
        ObjectDisposedException.ThrowIf(_disposed, this);
}
