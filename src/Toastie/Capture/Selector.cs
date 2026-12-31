using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Input;
using System.Windows.Threading;
using static Toastie.Native;

namespace Toastie.Capture;

public enum SelectPurpose { Screenshot, Record, Scrolling, Text }

/// <summary>What was picked on the overlay. Rect is in physical pixels on the virtual desktop.</summary>
public sealed record Selection(RECT Rect, IntPtr Window, string Title, Pixels? Image, bool WholeScreen);

/// <summary>
/// Runs the capture overlay: one window per monitor, sharing one selection. Freezes the screen first
/// (unless that's turned off), then lets you drag an area or pick a window, by mouse or keyboard.
/// </summary>
public sealed class Selector
{
    public enum Modes { Area, Window }
    private enum DragKind { None, New, Move, Resize }

    private readonly TaskCompletionSource<Selection?> _done = new();
    private readonly List<OverlayWindow> _overlays = new();
    private readonly Dictionary<IntPtr, Pixels> _frozen = new();
    private readonly List<TopWindow> _windows;
    private readonly DispatcherTimer? _live;
    private readonly bool _confirmOnRelease;

    public SelectPurpose Purpose { get; }
    public Settings Settings { get; }
    public Modes Mode { get; private set; }
    public RECT? Rect { get; private set; }
    public bool Adjusting { get; private set; }
    public POINT Cursor { get; private set; }
    public TopWindow? Hover { get; private set; }
    public int LoupeZoom { get; private set; } = 8;
    public bool Started { get; private set; }
    public double? Aspect { get; }
    public (int W, int H)? FixedSize { get; }

    private DragKind _drag;
    private POINT _anchor;
    private RECT _dragStartRect;
    private int _handle;
    private bool _spaceMoving;
    private POINT _spaceLast;
    private int _tabIndex = -1;

    private Selector(SelectPurpose purpose, Settings settings, bool windowMode)
    {
        Purpose = purpose;
        Settings = settings;
        Mode = windowMode ? Modes.Window : Modes.Area;
        _confirmOnRelease = purpose is SelectPurpose.Screenshot or SelectPurpose.Text;
        (Aspect, FixedSize) = ParseAspect(settings.AspectRatio);
        _windows = VisibleWindows();

        foreach (var m in Native.Monitors())
            _frozen[m.Handle] = ScreenGrab.Capture(m.Bounds, purpose == SelectPurpose.Screenshot && settings.IncludeCursor);

        if (!settings.FreezeScreen)
        {
            // Live overlay: the overlay windows are kept out of screen captures, so the screen underneath
            // can be copied again a few times a second and shown as if the overlay weren't there.
            _live = new DispatcherTimer(DispatcherPriority.Render) { Interval = TimeSpan.FromMilliseconds(66) };
            _live.Tick += (_, _) =>
            {
                foreach (var o in _overlays)
                {
                    _frozen[o.Monitor.Handle] = ScreenGrab.Capture(o.Monitor.Bounds);
                    o.SetBackdrop(_frozen[o.Monitor.Handle]);
                }
            };
        }
    }

    public static Task<Selection?> Run(SelectPurpose purpose, Settings settings, bool windowMode = false)
    {
        var s = new Selector(purpose, settings, windowMode);
        GetCursorPos(out var pt);
        s.Cursor = pt;
        s.UpdateHover();
        foreach (var m in Native.Monitors())
        {
            var o = new OverlayWindow(s, m, s._frozen[m.Handle]);
            s._overlays.Add(o);
            o.Show();
        }
        s._overlays.FirstOrDefault(o => o.Monitor.Bounds.Contains(pt.X, pt.Y))?.Activate();
        s._live?.Start();
        return s._done.Task;
    }

    private static (double?, (int, int)?) ParseAspect(string value)
    {
        if (value.StartsWith("Fixed ", StringComparison.Ordinal))
        {
            var parts = value[6..].Split('x');
            if (parts.Length == 2 && int.TryParse(parts[0], out var w) && int.TryParse(parts[1], out var h)) return (null, (w, h));
        }
        return value switch
        {
            "16:9" => (16.0 / 9, null),
            "4:3" => (4.0 / 3, null),
            "1:1" => (1.0, null),
            _ => (null, null),
        };
    }

    public string Hint => Purpose switch
    {
        SelectPurpose.Text => "Drag over the text to copy   Esc cancels",
        SelectPurpose.Scrolling when Adjusting => "Drag the edges to adjust   Enter starts scrolling   Esc cancels",
        SelectPurpose.Scrolling => "Drag over the part that scrolls   Space for a window   Esc cancels",
        SelectPurpose.Record when Adjusting => "Drag the edges to adjust   Enter starts recording   Esc cancels",
        SelectPurpose.Record => "Drag to choose what to record   Space for a window   Enter for the whole screen   Esc cancels",
        _ when Mode == Modes.Window => "Click a window   Tab for the next one   Space to drag an area   Esc cancels",
        _ => "Drag to select   Space for a window   Enter for the whole screen   Esc cancels",
    };

    public Pixels? FrozenFor(IntPtr monitor) => _frozen.TryGetValue(monitor, out var p) ? p : null;

    /// <summary>The highlighted rectangle: the selection, or the window under the cursor in window mode.</summary>
    public RECT? Highlight => Rect ?? (Mode == Modes.Window ? Hover?.Frame : null);

    public bool ShowHandles => Adjusting && Rect is not null;

    // Mouse

    public void MouseDown(OverlayWindow from, MouseButtonEventArgs e)
    {
        GetCursorPos(out var pt);
        Cursor = pt;
        if (e.ChangedButton == MouseButton.Right) { Cancel(); return; }
        if (e.ChangedButton != MouseButton.Left) return;

        if (e.ClickCount == 2 && Rect is { } r && r.Contains(pt.X, pt.Y)) { Confirm(); return; }

        if (Adjusting && Rect is { } sel)
        {
            var h = HandleAt(sel, pt);
            if (h >= 0) { Begin(from, DragKind.Resize, pt, sel); _handle = h; return; }
            if (sel.Contains(pt.X, pt.Y)) { Begin(from, DragKind.Move, pt, sel); return; }
        }
        Begin(from, DragKind.New, pt, new RECT(pt.X, pt.Y, pt.X, pt.Y));
    }

    private void Begin(OverlayWindow from, DragKind kind, POINT pt, RECT start)
    {
        _drag = kind;
        _anchor = pt;
        _dragStartRect = start;
        from.CaptureMouse(); // keeps the drag going when it crosses onto another monitor
    }

    public void MouseMove()
    {
        GetCursorPos(out var pt);
        Cursor = pt;
        if (_spaceMoving && Rect is { } moving)
        {
            Rect = Offset(moving, pt.X - _spaceLast.X, pt.Y - _spaceLast.Y);
            _anchor = new POINT(_anchor.X + pt.X - _spaceLast.X, _anchor.Y + pt.Y - _spaceLast.Y);
            _spaceLast = pt;
        }
        else switch (_drag)
        {
            case DragKind.New:
                if (Math.Abs(pt.X - _anchor.X) > 2 || Math.Abs(pt.Y - _anchor.Y) > 2) Started = true;
                if (Started) Rect = Normalise(_anchor, pt, Keyboard.Modifiers.HasFlag(ModifierKeys.Shift));
                break;
            case DragKind.Move:
                Rect = Offset(_dragStartRect, pt.X - _anchor.X, pt.Y - _anchor.Y);
                break;
            case DragKind.Resize:
                Rect = Resize(_dragStartRect, _handle, pt.X - _anchor.X, pt.Y - _anchor.Y);
                break;
        }
        if (_drag == DragKind.None) UpdateHover();
        Redraw();
    }

    public void MouseUp(MouseButtonEventArgs e)
    {
        if (e.ChangedButton != MouseButton.Left) return;
        var kind = _drag;
        _drag = DragKind.None;
        foreach (var o in _overlays) if (o.IsMouseCaptured) o.ReleaseMouseCapture();

        if (kind == DragKind.New && !Started)
        {
            // A click without a drag picks the window under the pointer.
            if (Hover is { } w)
            {
                Rect = Clip(w.Frame);
                if (_confirmOnRelease) { Confirm(); return; }
                Adjusting = true;
            }
            Redraw();
            return;
        }
        if (Rect is { } r && (r.Width < 2 || r.Height < 2)) { Rect = null; Started = false; Redraw(); return; }

        if (kind == DragKind.New && _confirmOnRelease && !Keyboard.IsKeyDown(Key.Space)) { Confirm(); return; }
        Adjusting = Rect is not null;
        Redraw();
    }

    public void Wheel(int delta)
    {
        LoupeZoom = delta > 0 ? Math.Min(16, LoupeZoom * 2) : Math.Max(4, LoupeZoom / 2);
        Redraw();
    }

    // Keyboard

    public void KeyDown(KeyEventArgs e)
    {
        var key = e.Key == Key.System ? e.SystemKey : e.Key;
        var step = Keyboard.Modifiers.HasFlag(ModifierKeys.Shift) ? 10 : 1;
        var ctrl = Keyboard.Modifiers.HasFlag(ModifierKeys.Control);
        e.Handled = true;
        switch (key)
        {
            case Key.Escape:
                if (Adjusting && Purpose is SelectPurpose.Screenshot) { Rect = null; Adjusting = false; Started = false; Redraw(); }
                else Cancel();
                return;
            case Key.Enter:
                Confirm();
                return;
            case Key.Space:
                if (_drag == DragKind.New && Started)
                {
                    if (!e.IsRepeat) { _spaceMoving = true; GetCursorPos(out _spaceLast); }
                }
                else if (!e.IsRepeat && _drag == DragKind.None && !Adjusting)
                {
                    Mode = Mode == Modes.Area ? Modes.Window : Modes.Area;
                    UpdateHover();
                    Redraw();
                }
                return;
            case Key.Tab when Mode == Modes.Window && _windows.Count > 0:
                _tabIndex = (_tabIndex + (Keyboard.Modifiers.HasFlag(ModifierKeys.Shift) ? _windows.Count - 1 : 1)) % _windows.Count;
                Hover = _windows[_tabIndex];
                Redraw();
                return;
            case Key.C when !ctrl:
                CopyColour();
                return;
            case Key.Left: Arrow(-step, 0, ctrl); return;
            case Key.Right: Arrow(step, 0, ctrl); return;
            case Key.Up: Arrow(0, -step, ctrl); return;
            case Key.Down: Arrow(0, step, ctrl); return;
        }
        e.Handled = false;
    }

    public void KeyUp(KeyEventArgs e)
    {
        if (e.Key == Key.Space) _spaceMoving = false;
    }

    private void Arrow(int dx, int dy, bool resize)
    {
        if (Rect is { } r && _drag == DragKind.None)
        {
            Rect = resize
                ? new RECT(r.Left, r.Top, Math.Max(r.Left + 1, r.Right + dx), Math.Max(r.Top + 1, r.Bottom + dy))
                : Offset(r, dx, dy);
            Adjusting = true;
        }
        else
        {
            SetCursorPos(Cursor.X + dx, Cursor.Y + dy);
            GetCursorPos(out var pt);
            Cursor = pt;
            if (_drag == DragKind.None) UpdateHover();
            else MouseMove();
        }
        Redraw();
    }

    private void CopyColour()
    {
        var m = Native.MonitorAt(Cursor.X, Cursor.Y);
        if (FrozenFor(m.Handle) is not { } px) return;
        var hex = Format.Hex(px.ColorAt(Cursor.X - m.Bounds.Left, Cursor.Y - m.Bounds.Top));
        try { Clipboard.SetText(hex); } catch { }
        foreach (var o in _overlays) o.Flash($"Copied {hex}");
        Announcer.Say($"Copied {hex} to the clipboard.");
    }

    // Finishing

    private void Confirm()
    {
        RECT rect;
        IntPtr hwnd = IntPtr.Zero;
        var title = "";
        var whole = false;
        if (Rect is { } r && r.Width > 1 && r.Height > 1) rect = r;
        else if (Mode == Modes.Window && Hover is { } w) { rect = Clip(w.Frame); hwnd = w.Handle; title = w.Title; }
        else { rect = Native.MonitorAt(Cursor.X, Cursor.Y).Bounds; whole = true; }

        if (hwnd == IntPtr.Zero && Hover is { } hv && Rect is { } chosen && Same(chosen, Clip(hv.Frame)))
        {
            hwnd = hv.Handle;
            title = hv.Title;
        }
        Finish(new Selection(rect, hwnd, title, Compose(rect), whole));
    }

    private static bool Same(RECT a, RECT b) => a.Left == b.Left && a.Top == b.Top && a.Right == b.Right && a.Bottom == b.Bottom;

    /// <summary>Cuts the selected area out of the frozen screens, joining monitors if the area spans more than one.</summary>
    private Pixels Compose(RECT rect)
    {
        var result = new Pixels(rect.Width, rect.Height);
        foreach (var o in _overlays)
        {
            var b = o.Monitor.Bounds;
            if (b.Right <= rect.Left || b.Left >= rect.Right || b.Bottom <= rect.Top || b.Top >= rect.Bottom) continue;
            if (FrozenFor(o.Monitor.Handle) is { } px) result.Paste(px, b.Left - rect.Left, b.Top - rect.Top);
        }
        result.MakeOpaque();
        return result;
    }

    public void Cancel() => Finish(null);

    private void Finish(Selection? result)
    {
        if (_done.Task.IsCompleted) return;
        _live?.Stop();
        foreach (var o in _overlays) o.Close();
        _overlays.Clear();
        _done.TrySetResult(result);
    }

    // Geometry

    private void UpdateHover()
    {
        Hover = _windows.FirstOrDefault(w => w.Frame.Contains(Cursor.X, Cursor.Y));
    }

    private void Redraw()
    {
        foreach (var o in _overlays) o.Redraw();
    }

    private RECT Normalise(POINT a, POINT b, bool shift)
    {
        if (FixedSize is { } f)
            return Clip(new RECT(b.X - f.W / 2, b.Y - f.H / 2, b.X - f.W / 2 + f.W, b.Y - f.H / 2 + f.H));
        int x1 = a.X, y1 = a.Y, x2 = b.X, y2 = b.Y;
        // Shift keeps the shape square unless an aspect ratio was chosen on the capture bar.
        var ratio = Aspect ?? (shift ? 1.0 : (double?)null);
        if (ratio is { } k)
        {
            var w = Math.Abs(x2 - x1);
            var h = Math.Abs(y2 - y1);
            if (w / k > h) h = (int)Math.Round(w / k); else w = (int)Math.Round(h * k);
            x2 = x1 + Math.Sign(x2 - x1 == 0 ? 1 : x2 - x1) * w;
            y2 = y1 + Math.Sign(y2 - y1 == 0 ? 1 : y2 - y1) * h;
        }
        return new RECT(Math.Min(x1, x2), Math.Min(y1, y2), Math.Max(x1, x2) + 1, Math.Max(y1, y2) + 1);
    }

    private static RECT Offset(RECT r, int dx, int dy) => new(r.Left + dx, r.Top + dy, r.Right + dx, r.Bottom + dy);

    private RECT Resize(RECT r, int handle, int dx, int dy)
    {
        // Handles: 0 top-left, 1 top, 2 top-right, 3 right, 4 bottom-right, 5 bottom, 6 bottom-left, 7 left.
        int l = r.Left, t = r.Top, rr = r.Right, b = r.Bottom;
        if (handle is 0 or 6 or 7) l += dx;
        if (handle is 2 or 3 or 4) rr += dx;
        if (handle is 0 or 1 or 2) t += dy;
        if (handle is 4 or 5 or 6) b += dy;
        if (Aspect is { } k)
        {
            var w = Math.Abs(rr - l);
            var h = (int)Math.Round(w / k);
            if (handle is 0 or 1 or 2) t = b - h; else b = t + h;
        }
        return new RECT(Math.Min(l, rr), Math.Min(t, b), Math.Max(l, rr), Math.Max(t, b));
    }

    private static RECT Clip(RECT r)
    {
        var mons = Native.Monitors();
        var left = mons.Min(m => m.Bounds.Left);
        var top = mons.Min(m => m.Bounds.Top);
        var right = mons.Max(m => m.Bounds.Right);
        var bottom = mons.Max(m => m.Bounds.Bottom);
        return new RECT(Math.Max(left, r.Left), Math.Max(top, r.Top), Math.Min(right, r.Right), Math.Min(bottom, r.Bottom));
    }

    /// <summary>Index of the handle under a point, or -1: 24x24 at each corner, and 12 wide along the whole of each edge.</summary>
    public int HandleAt(RECT r, POINT p)
    {
        var scale = Native.MonitorAt(p.X, p.Y).Scale;
        var half = (int)Math.Round(12 * scale);
        var pts = HandlePoints(r);
        for (var i = 0; i < pts.Length; i++)
            if (i % 2 == 0 && Math.Abs(p.X - pts[i].X) <= half && Math.Abs(p.Y - pts[i].Y) <= half) return i;
        var edge = half / 2;
        var alongX = p.X > r.Left && p.X < r.Right;
        var alongY = p.Y > r.Top && p.Y < r.Bottom;
        if (alongX && Math.Abs(p.Y - r.Top) <= edge) return 1;
        if (alongY && Math.Abs(p.X - r.Right) <= edge) return 3;
        if (alongX && Math.Abs(p.Y - r.Bottom) <= edge) return 5;
        if (alongY && Math.Abs(p.X - r.Left) <= edge) return 7;
        return -1;
    }

    public static POINT[] HandlePoints(RECT r)
    {
        int cx = (r.Left + r.Right) / 2, cy = (r.Top + r.Bottom) / 2;
        return new[]
        {
            new POINT(r.Left, r.Top), new POINT(cx, r.Top), new POINT(r.Right, r.Top), new POINT(r.Right, cy),
            new POINT(r.Right, r.Bottom), new POINT(cx, r.Bottom), new POINT(r.Left, r.Bottom), new POINT(r.Left, cy),
        };
    }

    public Cursor CursorFor(POINT p)
    {
        if (!Adjusting || Rect is not { } r) return System.Windows.Input.Cursors.None;
        return HandleAt(r, p) switch
        {
            0 or 4 => System.Windows.Input.Cursors.SizeNWSE,
            2 or 6 => System.Windows.Input.Cursors.SizeNESW,
            1 or 5 => System.Windows.Input.Cursors.SizeNS,
            3 or 7 => System.Windows.Input.Cursors.SizeWE,
            _ => r.Contains(p.X, p.Y) ? System.Windows.Input.Cursors.SizeAll : System.Windows.Input.Cursors.None,
        };
    }
}
