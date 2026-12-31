using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Threading;

namespace Toastie;

/// <summary>
/// The pile of thumbnails in the corner. They stay until you close them, stack upwards with the newest at the
/// bottom, and stop at four: a fifth capture moves the oldest out (it can be brought back from the tray menu).
/// The pile follows you to whichever monitor holds the window you're working in.
/// </summary>
public sealed class Thumbnails
{
    public const int Max = 4;

    private readonly List<ThumbnailWindow> _shown = new();
    private readonly List<CaptureItem> _closed = new();
    private readonly Dictionary<FloatingWindow, DispatcherTimer> _moving = new();
    private readonly DispatcherTimer _follow;
    private Native.Monitor? _monitor;

    public Thumbnails()
    {
        _follow = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(300) };
        _follow.Tick += (_, _) => Follow();
    }

    public bool CanRestore => _closed.Count > 0;

    public void Add(CaptureItem item, bool quiet = false)
    {
        _monitor ??= Native.MonitorAtCursor();
        _closed.Remove(item);
        if (_shown.FirstOrDefault(s => s.Item == item) is { } already) { already.Refresh(); return; }
        if (_shown.Count >= Max) DropOldest();
        var w = new ThumbnailWindow(item);
        _shown.Add(w);
        w.Show();
        w.UpdateLayout();
        // On a small screen fewer than four fit; the oldest goes rather than off the top.
        while (_shown.Count > 1 && PileHeight(_monitor) > _monitor.Work.Height) DropOldest();
        // The new one appears in its slot at the bottom; the others slide up to make room.
        Layout(animate: true, jump: w);
        _follow.Start();
        if (!quiet) Announcer.Say(App.Current.Settings.CopyToClipboard && !item.IsVideo ? "Copied to the clipboard." : "Captured.");
    }

    private void DropOldest()
    {
        var oldest = _shown[0];
        _shown.RemoveAt(0);
        Remember(oldest.Item);
        Stop(oldest);
        oldest.Close();
    }

    private int PileHeight(Native.Monitor m) => _shown.Sum(w => SizeOn(w, m).H) + (int)((40 + 12 * (_shown.Count - 1)) * m.Scale);

    /// <summary>Called by a thumbnail as it closes.</summary>
    public void Closed(ThumbnailWindow w)
    {
        if (!_shown.Remove(w)) return;
        Stop(w);
        Remember(w.Item);
        Layout(animate: true);
        if (_shown.Count == 0) _follow.Stop();
    }

    /// <summary>A thumbnail grew or shrank (a message appeared, or the picture was cropped): settle the pile.</summary>
    public void Resized(ThumbnailWindow w)
    {
        if (_shown.Contains(w) && w.IsLoaded) w.Dispatcher.BeginInvoke(() => Layout(animate: false), DispatcherPriority.Loaded);
    }

    /// <summary>Asks, under the capture's thumbnail, whether to hide what was found in it.</summary>
    public void OfferToHide(CaptureItem item, List<(string Kind, Rect Area)> found) => _shown.FirstOrDefault(w => w.Item == item)?.OfferToHide(found);

    private void Remember(CaptureItem item)
    {
        _closed.Remove(item);
        _closed.Add(item);
        if (_closed.Count > 10) _closed.RemoveAt(0);
    }

    /// <summary>Brings back the thumbnail closed most recently, in case it was closed by mistake.</summary>
    public void Restore()
    {
        if (_closed.Count == 0) return;
        var item = _closed[^1];
        _closed.RemoveAt(_closed.Count - 1);
        if (item.Exists && _shown.All(s => s.Item != item)) Add(item);
    }

    public void CloseAll()
    {
        foreach (var w in _shown.ToList()) { Stop(w); w.Close(); }
        _shown.Clear();
        _follow.Stop();
    }

    // Following you between monitors

    private void Follow()
    {
        if (_shown.Count == 0 || _monitor is not { } current) return;
        var fg = Native.GetForegroundWindow();
        if (fg == IntPtr.Zero) return;
        Native.GetWindowThreadProcessId(fg, out var pid);
        if (pid == Environment.ProcessId) return; // clicking a thumbnail or the editor shouldn't move the pile
        var target = Native.MonitorOf(fg);
        if (target.Handle == current.Handle) return;
        _monitor = target;
        Layout(animate: true);
    }

    // Placement

    private void Layout(bool animate, FloatingWindow? jump = null)
    {
        if (_monitor is not { } m) return;
        var right = App.Current.Settings.ThumbnailOnRight;
        var inset = (int)Math.Round(20 * m.Scale);
        var gap = (int)Math.Round(12 * m.Scale);
        var y = m.Work.Bottom - inset;
        for (var i = _shown.Count - 1; i >= 0; i--)
        {
            var w = _shown[i];
            var (pw, ph) = SizeOn(w, m);
            y -= ph;
            var x = right ? m.Work.Right - inset - pw : m.Work.Left + inset;
            Move(w, x, y, animate && w != jump);
            y -= gap;
        }
    }

    /// <summary>A thumbnail's size in physical pixels once it's on monitor <paramref name="m"/>, allowing for different scaling.</summary>
    private static (int W, int H) SizeOn(FloatingWindow w, Native.Monitor m)
    {
        var (pw, ph) = w.PhysicalSize();
        var here = Native.MonitorOf(w.Handle).Scale;
        var k = m.Scale / here;
        return ((int)Math.Round(pw * k), (int)Math.Round(ph * k));
    }

    private void Stop(FloatingWindow w)
    {
        if (_moving.Remove(w, out var t)) t.Stop();
    }

    /// <summary>
    /// Slides a thumbnail to its slot: 120 ms within a monitor, 200 ms to another monitor, cubic ease-out.
    /// It jumps when Windows' animations are off.
    /// </summary>
    private void Move(FloatingWindow w, int x, int y, bool animate)
    {
        Stop(w);
        Native.GetWindowRect(w.Handle, out var r);
        if (!animate || !SystemParameters.ClientAreaAnimation || r.Left < -5000)
        {
            w.PlacePhysical(x, y);
            return;
        }
        int sx = r.Left, sy = r.Top;
        if (sx == x && sy == y) return;
        var crossing = Native.MonitorAt(sx, sy).Handle != Native.MonitorAt(x, y).Handle;
        var duration = crossing ? 200.0 : 120.0;
        var started = DateTime.UtcNow;
        var timer = new DispatcherTimer(DispatcherPriority.Render) { Interval = TimeSpan.FromMilliseconds(8) };
        timer.Tick += (_, _) =>
        {
            var t = Math.Min(1, (DateTime.UtcNow - started).TotalMilliseconds / duration);
            var e = 1 - Math.Pow(1 - t, 3);
            w.PlacePhysical((int)Math.Round(sx + (x - sx) * e), (int)Math.Round(sy + (y - sy) * e));
            if (t < 1) return;
            Stop(w);
            // Crossing to a monitor with different scaling resizes the window, so settle the pile once it lands.
            if (crossing) Layout(animate: false);
        };
        _moving[w] = timer;
        timer.Start();
    }
}
