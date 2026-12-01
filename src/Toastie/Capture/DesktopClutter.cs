using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Media;
using static Toastie.Native;

namespace Toastie.Capture;

/// <summary>
/// Hides desktop icons and covers the wallpaper with a plain colour for the length of a capture,
/// then puts everything back. Nothing is changed in Windows' settings.
/// </summary>
public sealed class DesktopClutter : IDisposable
{
    private IntPtr _icons;
    private readonly List<Window> _covers = new();

    public static DesktopClutter Hide(bool icons, bool wallpaper, Color colour)
    {
        var c = new DesktopClutter();
        if (icons)
        {
            c._icons = DesktopIcons();
            if (c._icons != IntPtr.Zero && IsWindowVisible(c._icons)) ShowWindow(c._icons, 0);
            else c._icons = IntPtr.Zero;
        }
        if (wallpaper)
        {
            // Plain windows laid just above the desktop: under every app window, over the wallpaper.
            var lowest = VisibleWindows().LastOrDefault()?.Handle ?? IntPtr.Zero;
            foreach (var m in Native.Monitors())
            {
                var w = new Window
                {
                    WindowStyle = WindowStyle.None, ResizeMode = ResizeMode.NoResize, ShowInTaskbar = false, ShowActivated = false,
                    Background = new SolidColorBrush(colour), Title = "Toastie backdrop",
                    Left = m.Bounds.Left / m.Scale, Top = m.Bounds.Top / m.Scale, Width = 1, Height = 1,
                };
                w.SourceInitialized += (_, _) =>
                {
                    var h = new System.Windows.Interop.WindowInteropHelper(w).Handle;
                    AddExStyle(h, WS_EX_NOACTIVATE | WS_EX_TOOLWINDOW);
                    SetWindowPos(h, lowest == IntPtr.Zero ? HWND_BOTTOM : lowest, m.Bounds.Left, m.Bounds.Top, m.Bounds.Width, m.Bounds.Height, SWP_NOACTIVATE);
                };
                w.Show();
                c._covers.Add(w);
            }
        }
        return c;
    }

    private static IntPtr DesktopIcons()
    {
        var progman = FindWindow("Progman", null);
        var view = FindWindowEx(progman, IntPtr.Zero, "SHELLDLL_DefView", null);
        if (view == IntPtr.Zero)
        {
            // When the wallpaper slideshow has run, the icons move into one of the WorkerW windows.
            var worker = IntPtr.Zero;
            while ((worker = FindWindowEx(IntPtr.Zero, worker, "WorkerW", null)) != IntPtr.Zero)
            {
                view = FindWindowEx(worker, IntPtr.Zero, "SHELLDLL_DefView", null);
                if (view != IntPtr.Zero) break;
            }
        }
        return view == IntPtr.Zero ? IntPtr.Zero : FindWindowEx(view, IntPtr.Zero, "SysListView32", null);
    }

    public void Dispose()
    {
        if (_icons != IntPtr.Zero) ShowWindow(_icons, 5);
        foreach (var w in _covers) w.Close();
        _covers.Clear();
    }
}
