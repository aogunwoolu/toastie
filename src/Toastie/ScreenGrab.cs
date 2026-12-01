using System;
using System.Runtime.InteropServices;
using static Toastie.Native;

namespace Toastie;

/// <summary>Copies pixels off the screen with GDI. Coordinates are physical pixels on the virtual desktop.</summary>
public static class ScreenGrab
{
    public static Pixels Capture(RECT r, bool cursor = false)
    {
        using var grabber = new FrameGrabber(r);
        grabber.Grab(cursor);
        return grabber.ToPixels();
    }

    /// <summary>
    /// Asks a window to draw itself, so it comes out whole even if other windows cover it.
    /// Returns null if the window refuses (some draw only on the GPU and come back black).
    /// </summary>
    public static Pixels? CaptureWindow(IntPtr hwnd)
    {
        GetWindowRect(hwnd, out var full);
        var frame = FrameOf(hwnd);
        if (full.Width <= 0 || full.Height <= 0) return null;

        var screen = GetDC(IntPtr.Zero);
        var dc = CreateCompatibleDC(screen);
        var bmi = Header(full.Width, full.Height);
        var dib = CreateDIBSection(dc, ref bmi, 0, out var bits, IntPtr.Zero, 0);
        var old = SelectObject(dc, dib);
        try
        {
            if (!PrintWindow(hwnd, dc, 2 /* PW_RENDERFULLCONTENT */)) return null;
            var all = new Pixels(full.Width, full.Height);
            Marshal.Copy(bits, all.Data, 0, all.Data.Length);
            all.MakeOpaque();
            var cropped = all.Crop(new System.Windows.Int32Rect(frame.Left - full.Left, frame.Top - full.Top, frame.Width, frame.Height));
            return cropped.LooksBlank() ? null : cropped;
        }
        finally
        {
            SelectObject(dc, old);
            DeleteObject(dib);
            DeleteDC(dc);
            ReleaseDC(IntPtr.Zero, screen);
        }
    }

    internal static BITMAPINFOHEADER Header(int w, int h) => new()
    {
        biSize = Marshal.SizeOf<BITMAPINFOHEADER>(),
        biWidth = w,
        biHeight = -h, // negative: rows run top to bottom
        biPlanes = 1,
        biBitCount = 32,
    };

    /// <summary>Draws the current mouse pointer into a device context whose top-left is at (originX, originY).</summary>
    internal static void DrawCursor(IntPtr dc, int originX, int originY)
    {
        var info = new CURSORINFO { cbSize = Marshal.SizeOf<CURSORINFO>() };
        if (!GetCursorInfo(ref info) || (info.flags & 1) == 0) return;
        var icon = CopyIcon(info.hCursor);
        if (icon == IntPtr.Zero) return;
        try
        {
            if (!GetIconInfo(icon, out var ii)) return;
            if (ii.hbmMask != IntPtr.Zero) DeleteObject(ii.hbmMask);
            if (ii.hbmColor != IntPtr.Zero) DeleteObject(ii.hbmColor);
            DrawIconEx(dc, info.ptScreenPos.X - ii.xHotspot - originX, info.ptScreenPos.Y - ii.yHotspot - originY, icon, 0, 0, 0, IntPtr.Zero, 3 /* DI_NORMAL */);
        }
        finally { DestroyIcon(icon); }
    }
}

/// <summary>
/// Keeps a GDI bitmap open for one screen area so it can be copied many times a second while recording.
/// </summary>
public sealed class FrameGrabber : IDisposable
{
    private readonly RECT _rect;
    private readonly IntPtr _screen, _dc, _dib, _old;

    public IntPtr Bits { get; }
    public int Width => _rect.Width;
    public int Height => _rect.Height;
    public int Stride => _rect.Width * 4;

    public FrameGrabber(RECT rect)
    {
        _rect = rect;
        _screen = GetDC(IntPtr.Zero);
        _dc = CreateCompatibleDC(_screen);
        var bmi = ScreenGrab.Header(rect.Width, rect.Height);
        _dib = CreateDIBSection(_dc, ref bmi, 0, out var bits, IntPtr.Zero, 0);
        Bits = bits;
        _old = SelectObject(_dc, _dib);
    }

    public void Grab(bool cursor)
    {
        BitBlt(_dc, 0, 0, _rect.Width, _rect.Height, _screen, _rect.Left, _rect.Top, SRCCOPY);
        if (cursor) ScreenGrab.DrawCursor(_dc, _rect.Left, _rect.Top);
    }

    public Pixels ToPixels()
    {
        var p = new Pixels(Width, Height);
        Marshal.Copy(Bits, p.Data, 0, p.Data.Length);
        p.MakeOpaque();
        return p;
    }

    public void Dispose()
    {
        SelectObject(_dc, _old);
        DeleteObject(_dib);
        DeleteDC(_dc);
        ReleaseDC(IntPtr.Zero, _screen);
    }
}
