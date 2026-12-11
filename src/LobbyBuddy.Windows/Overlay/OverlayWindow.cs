using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using LobbyBuddy.Core.Engine;
using LobbyBuddy.Core.Localization;
using LobbyBuddy.Core.Screen;
using LobbyBuddy.Windows.Capture;
using Rect = LobbyBuddy.Core.Screen.Rect;

namespace LobbyBuddy.Windows.Overlay;

/// <summary>
/// Click-through, never-focused layered window over the game client area, hidden from screen capture.
/// Create and drive it on one STA UI thread.
/// </summary>
public sealed class OverlayWindow : IDisposable
{
    private readonly Surface _surface = new();
    private bool _disposed;

    public OverlayWindow()
    {
        _surface.CreateControl();
        _ = _surface.Handle;
        CaptureExclusion.Exclude(_surface.Handle);
    }

    public void Show(Rect clientOnScreen, int layout, IReadOnlyList<LabelTexts?> labels, Lang lang)
    {
        if (_disposed || clientOnScreen.Width <= 0 || clientOnScreen.Height <= 0) return;
        try
        {
            using var bitmap = new Bitmap(clientOnScreen.Width, clientOnScreen.Height, PixelFormat.Format32bppPArgb);
            using (var g = Graphics.FromImage(bitmap))
            {
                g.Clear(Color.Transparent);
                LabelRenderer.Draw(g, new ScreenMap(clientOnScreen.Width, clientOnScreen.Height), layout, labels, lang);
            }
            Present(bitmap, clientOnScreen);
        }
        catch
        {
            Hide(); // never leave the previous labels up when these could not be drawn
            throw;  // reported by the UI thread's exception handler
        }
    }

    public void Hide()
    {
        if (!_disposed) Native.ShowWindow(_surface.Handle, Native.SwHide);
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _surface.Dispose();
    }

    private void Present(Bitmap bitmap, Rect at)
    {
        var data = bitmap.LockBits(new Rectangle(0, 0, bitmap.Width, bitmap.Height),
            ImageLockMode.ReadOnly, PixelFormat.Format32bppPArgb);
        var screenDc = Native.GetDC(IntPtr.Zero);
        var memDc = IntPtr.Zero;
        var dib = IntPtr.Zero;
        var old = IntPtr.Zero;
        try
        {
            memDc = Native.CreateCompatibleDC(screenDc);
            if (memDc == IntPtr.Zero) throw new ExternalException("CreateCompatibleDC failed: the labels could not be drawn");
            var info = new Native.BITMAPINFO
            {
                biSize = Marshal.SizeOf<Native.BITMAPINFO>(), biWidth = bitmap.Width, biHeight = -bitmap.Height,
                biPlanes = 1, biBitCount = 32,
            };
            // Fails when GDI is out of resources; copying to a null pointer would end the process.
            dib = Native.CreateDIBSection(memDc, ref info, 0, out var bits, IntPtr.Zero, 0);
            if (dib == IntPtr.Zero || bits == IntPtr.Zero) throw new ExternalException("CreateDIBSection failed: the labels could not be drawn");
            old = Native.SelectObject(memDc, dib);

            var bytes = Math.Abs(data.Stride) * bitmap.Height;
            unsafe { Buffer.MemoryCopy((void*)data.Scan0, (void*)bits, bytes, bytes); }
            Native.SetWindowPos(_surface.Handle, Native.HwndTopmost, at.X, at.Y, at.Width, at.Height,
                Native.SwpNoActivate | Native.SwpShowWindow);
            var pos = new Native.POINT { X = at.X, Y = at.Y };
            var size = new Native.SIZE { cx = at.Width, cy = at.Height };
            var src = new Native.POINT();
            var blend = new Native.BLENDFUNCTION { BlendOp = 0, SourceConstantAlpha = 255, AlphaFormat = 1 };
            Native.UpdateLayeredWindow(_surface.Handle, screenDc, ref pos, ref size, memDc, ref src, 0, ref blend, 2);
        }
        finally
        {
            if (old != IntPtr.Zero) Native.SelectObject(memDc, old);
            if (dib != IntPtr.Zero) Native.DeleteObject(dib);
            if (memDc != IntPtr.Zero) Native.DeleteDC(memDc);
            Native.ReleaseDC(IntPtr.Zero, screenDc);
            bitmap.UnlockBits(data);
        }
    }

    private sealed class Surface : Form
    {
        public Surface()
        {
            FormBorderStyle = FormBorderStyle.None;
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.Manual;
        }

        protected override bool ShowWithoutActivation => true;

        protected override CreateParams CreateParams
        {
            get
            {
                var cp = base.CreateParams;
                cp.ExStyle |= Native.WsExLayered | Native.WsExTransparent | Native.WsExNoActivate
                              | Native.WsExToolWindow | Native.WsExTopmost;
                return cp;
            }
        }

        protected override void WndProc(ref Message m)
        {
            if (m.Msg == Native.WmNcHitTest) { m.Result = Native.HtTransparent; return; }
            if (m.Msg == Native.WmMouseActivate) { m.Result = Native.MaNoActivate; return; }
            base.WndProc(ref m);
        }
    }

    private static class Native
    {
        public const int WsExLayered = 0x80000, WsExTransparent = 0x20, WsExNoActivate = 0x08000000,
            WsExToolWindow = 0x80, WsExTopmost = 0x8;
        public const int WmNcHitTest = 0x84, WmMouseActivate = 0x21;
        public static readonly IntPtr HtTransparent = new(-1), MaNoActivate = new(3), HwndTopmost = new(-1);
        public const int SwHide = 0;
        public const uint SwpNoActivate = 0x10, SwpShowWindow = 0x40;

        [StructLayout(LayoutKind.Sequential)] public struct POINT { public int X, Y; }
        [StructLayout(LayoutKind.Sequential)] public struct SIZE { public int cx, cy; }
        [StructLayout(LayoutKind.Sequential)]
        public struct BLENDFUNCTION { public byte BlendOp, BlendFlags, SourceConstantAlpha, AlphaFormat; }
        [StructLayout(LayoutKind.Sequential)]
        public struct BITMAPINFO
        {
            public int biSize, biWidth, biHeight;
            public short biPlanes, biBitCount;
            public int biCompression, biSizeImage, biXPelsPerMeter, biYPelsPerMeter, biClrUsed, biClrImportant;
        }

        [DllImport("user32.dll")] public static extern bool ShowWindow(IntPtr hwnd, int cmd);
        [DllImport("user32.dll")] public static extern bool SetWindowPos(IntPtr hwnd, IntPtr after, int x, int y, int cx, int cy, uint flags);
        [DllImport("user32.dll")] public static extern IntPtr GetDC(IntPtr hwnd);
        [DllImport("user32.dll")] public static extern int ReleaseDC(IntPtr hwnd, IntPtr dc);
        [DllImport("user32.dll")]
        public static extern bool UpdateLayeredWindow(IntPtr hwnd, IntPtr dstDc, ref POINT dst, ref SIZE size,
            IntPtr srcDc, ref POINT src, int key, ref BLENDFUNCTION blend, int flags);
        [DllImport("gdi32.dll")] public static extern IntPtr CreateCompatibleDC(IntPtr dc);
        [DllImport("gdi32.dll")] public static extern bool DeleteDC(IntPtr dc);
        [DllImport("gdi32.dll")] public static extern IntPtr SelectObject(IntPtr dc, IntPtr obj);
        [DllImport("gdi32.dll")] public static extern bool DeleteObject(IntPtr obj);
        [DllImport("gdi32.dll")]
        public static extern IntPtr CreateDIBSection(IntPtr dc, ref BITMAPINFO info, uint usage, out IntPtr bits, IntPtr section, uint offset);
    }
}
