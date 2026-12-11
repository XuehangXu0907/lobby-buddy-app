using System.Diagnostics;
using LobbyBuddy.Core.Screen;
using Vortice.Direct3D;
using Vortice.Direct3D11;
using Vortice.DXGI;
using Box = Vortice.Mathematics.Box;
using Rect = LobbyBuddy.Core.Screen.Rect;

namespace LobbyBuddy.Windows.Capture;

/// <summary>
/// Captures screen pixels with DXGI desktop duplication: no capture border on Windows 10 or 11, and windows
/// excluded with <see cref="CaptureExclusion"/> do not appear. Only the requested rectangle is copied to the CPU.
/// A rectangle that is not on one monitor is refused before any device is built, and a failed duplication (or a
/// second failed frame in a row) is not tried again for <see cref="RetryDelay"/>, so none rebuilds the device on
/// every call.
/// </summary>
public sealed class DesktopDuplicationSource : IFrameSource
{
    private const int AcquireTimeoutMs = 50;
    private static readonly TimeSpan RetryDelay = TimeSpan.FromSeconds(2);
    private static readonly Vortice.Direct3D.FeatureLevel[] Levels = [Vortice.Direct3D.FeatureLevel.Level_11_0];

    private readonly Stopwatch _clock = Stopwatch.StartNew();
    private IDXGIFactory1? _factory;
    private ID3D11Device? _device;
    private ID3D11DeviceContext? _context;
    private IDXGIOutputDuplication? _duplication;
    private Rect _outputBounds;
    private ID3D11Texture2D? _staging;
    private int _stagingWidth, _stagingHeight;
    private CapturedFrame? _last;
    private Rect _lastRect;
    private TimeSpan _retryAt = TimeSpan.MinValue;
    private int _acquireFailures; // in a row, since the last frame
    private bool _disposed;

    /// <summary>Why the last null capture happened (with the HRESULT where there is one); for the log only.</summary>
    public string? LastError { get; private set; }

    /// <summary>Test hook: how many times a D3D device was built for duplication.</summary>
    internal int DeviceCreations { get; private set; }

    /// <summary>Test hook: drops the device and duplication so the next capture recreates them.</summary>
    internal void ForceRecreate() => ReleaseDevice();

    public CapturedFrame? Capture(Rect screenRect)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (screenRect.Width <= 0 || screenRect.Height <= 0) return Fail("the window has no client area");

        if (!EnsureDuplication(screenRect)) return null;
        var local = new Rect(screenRect.X - _outputBounds.X, screenRect.Y - _outputBounds.Y, screenRect.Width, screenRect.Height);

        var result = _duplication!.AcquireNextFrame(AcquireTimeoutMs, out _, out var resource);
        if (result.Failure)
        {
            if (result == Vortice.DXGI.ResultCode.WaitTimeout) return CopyOfLast(screenRect);
            LastError = $"AcquireNextFrame failed: 0x{result.Code:X8}";
            ReleaseDevice(); // Includes AccessLost: recreate everything on the next call.
            // One failure (a mode switch) is retried at once; a failure that persists is not rebuilt on every call.
            if (++_acquireFailures >= 2) _retryAt = _clock.Elapsed + RetryDelay;
            return null;
        }
        _acquireFailures = 0;

        try
        {
            using var texture = resource.QueryInterface<ID3D11Texture2D>();
            EnsureStaging(local.Width, local.Height);
            var box = new Box(local.X, local.Y, 0, local.X + local.Width, local.Y + local.Height, 1);
            _context!.CopySubresourceRegion(_staging!, 0, 0, 0, 0, texture, 0, box);
        }
        finally
        {
            resource.Dispose();
            _duplication.ReleaseFrame();
        }

        var frame = new CapturedFrame(screenRect.Width, screenRect.Height, _clock.Elapsed);
        var mapped = _context!.Map(_staging!, 0, MapMode.Read);
        try
        {
            unsafe
            {
                var src = (byte*)mapped.DataPointer;
                var dst = frame.Pixels;
                for (var y = 0; y < frame.Height; y++)
                    new ReadOnlySpan<byte>(src + (long)y * mapped.RowPitch, frame.Stride).CopyTo(dst.Slice(y * frame.Stride, frame.Stride));
            }
        }
        finally { _context.Unmap(_staging!, 0); }

        frame.IsFresh = true;
        _last?.Dispose();
        _last = frame.Copy(frame.Time);
        _lastRect = screenRect;
        return frame;
    }

    // IsFresh stays false on a copy: not a new desktop image.
    private CapturedFrame? CopyOfLast(Rect screenRect)
        => _last != null && _lastRect == screenRect ? _last.Copy(_clock.Elapsed) : Fail("no desktop image yet");

    private CapturedFrame? Fail(string why)
    {
        LastError = why;
        return null;
    }

    private bool EnsureDuplication(Rect rect)
    {
        if (_duplication != null)
        {
            // The same monitor still holds the whole rectangle: keep the duplication.
            if (_outputBounds.Contains(rect)) return true;
            ReleaseDevice();
        }
        if (_clock.Elapsed < _retryAt) return false; // LastError still says why the last try failed

        // Monitors plugged in or out since the factory was made are only seen by a new factory.
        if (_factory is null || !_factory.IsCurrent)
        {
            _factory?.Dispose();
            _factory = DXGI.CreateDXGIFactory1<IDXGIFactory1>();
        }

        var cx = rect.X + rect.Width / 2;
        var cy = rect.Y + rect.Height / 2;
        for (uint a = 0; _factory.EnumAdapters1(a, out var adapter).Success; a++)
        {
            using (adapter)
            {
                for (uint o = 0; adapter.EnumOutputs(o, out var output).Success; o++)
                {
                    using (output)
                    {
                        var d = output.Description.DesktopCoordinates;
                        var bounds = new Rect(d.Left, d.Top, d.Right - d.Left, d.Bottom - d.Top);
                        if (cx < bounds.X || cy < bounds.Y || cx >= bounds.X + bounds.Width || cy >= bounds.Y + bounds.Height) continue;
                        if (!bounds.Contains(rect))
                        {
                            LastError = "the window is not fully on one monitor";
                            return false;
                        }
                        if (TryDuplicate(adapter, output, bounds)) return true;
                        _retryAt = _clock.Elapsed + RetryDelay;
                        return false;
                    }
                }
            }
        }
        LastError = "no monitor shows the window's centre";
        return false;
    }

    private bool TryDuplicate(IDXGIAdapter1 adapter, IDXGIOutput output, Rect bounds)
    {
        ReleaseDevice();
        DeviceCreations++;
        var hr = D3D11.D3D11CreateDevice(adapter, DriverType.Unknown, DeviceCreationFlags.BgraSupport, Levels, out _device, out _, out _context);
        if (hr.Failure) { _device = null; _context = null; LastError = $"D3D11CreateDevice failed: 0x{hr.Code:X8}"; return false; }
        using var output1 = output.QueryInterface<IDXGIOutput1>();
        try { _duplication = output1.DuplicateOutput(_device!); }
        catch (SharpGen.Runtime.SharpGenException ex) // e.g. secure desktop, access denied or too many duplications
        {
            ReleaseDevice();
            LastError = $"DuplicateOutput failed: 0x{ex.ResultCode.Code:X8} {ex.Message}";
            return false;
        }
        _outputBounds = bounds;
        return true;
    }

    private void EnsureStaging(int width, int height)
    {
        if (_staging != null && _stagingWidth == width && _stagingHeight == height) return;
        _staging?.Dispose();
        _staging = _device!.CreateTexture2D(new Texture2DDescription
        {
            Width = (uint)width,
            Height = (uint)height,
            MipLevels = 1,
            ArraySize = 1,
            Format = Format.B8G8R8A8_UNorm,
            SampleDescription = new SampleDescription(1, 0),
            Usage = ResourceUsage.Staging,
            BindFlags = BindFlags.None,
            CPUAccessFlags = CpuAccessFlags.Read,
        });
        _stagingWidth = width;
        _stagingHeight = height;
    }

    // The staging texture belongs to the device, so all three go together.
    private void ReleaseDevice()
    {
        _duplication?.Dispose();
        _duplication = null;
        _staging?.Dispose();
        _staging = null;
        _stagingWidth = _stagingHeight = 0;
        _context?.Dispose();
        _context = null;
        _device?.Dispose();
        _device = null;
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _last?.Dispose();
        ReleaseDevice();
        _factory?.Dispose();
    }
}
