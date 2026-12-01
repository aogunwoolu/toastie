using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using static Toastie.Native;

namespace Toastie.Capture;

/// <summary>
/// Scrolls the app under the selected area by itself, captures each screenful and joins them into one tall
/// (or wide) image. Works in any app that scrolls with the mouse wheel. Fixed headers and footers are kept once.
/// </summary>
public static class ScrollCapture
{
    private const int MaxLength = 30000;

    public static async Task<Pixels?> Run(RECT area)
    {
        var outline = new AreaOutline(area);
        outline.Show();
        var bar = new ScrollBarWindow();
        bar.ShowAt(() => PlaceBar(bar, area));

        try
        {
            GetCursorPos(out var before);
            SetCursorPos((area.Left + area.Right) / 2, (area.Top + area.Bottom) / 2);
            await Task.Delay(150);

            var first = ScreenGrab.Capture(area);
            var horizontal = false;
            var stitcher = new Stitcher(first);

            Native.Wheel(-120 * 3, false);
            await Task.Delay(260);
            var next = ScreenGrab.Capture(area);
            if (Same(first, next))
            {
                // Nothing moved down: try sideways, for wide sheets and timelines.
                horizontal = true;
                Native.Wheel(-120 * 3, true);
                await Task.Delay(260);
                next = ScreenGrab.Capture(area);
                if (Same(first, next)) { SetCursorPos(before.X, before.Y); return first; }
                stitcher = new Stitcher(Transpose(first));
            }

            var still = 0;
            while (!bar.Stopped && !bar.Cancelled)
            {
                var frame = horizontal ? Transpose(next) : next;
                if (!stitcher.Add(frame)) still++; else still = 0;
                bar.Progress(stitcher.Length, horizontal);
                if (still >= 2 || stitcher.Length >= MaxLength) break;
                Native.Wheel(-120 * 3, horizontal);
                await Task.Delay(260);
                next = ScreenGrab.Capture(area);
            }
            SetCursorPos(before.X, before.Y);
            if (bar.Cancelled) return null;
            var result = stitcher.Result();
            return horizontal ? Transpose(result) : result;
        }
        finally
        {
            bar.Close();
            outline.Close();
        }
    }

    private static void PlaceBar(FloatingWindow bar, RECT area)
    {
        var m = MonitorAt((area.Left + area.Right) / 2, (area.Top + area.Bottom) / 2);
        var (w, h) = bar.PhysicalSize();
        var gap = (int)(12 * m.Scale);
        var y = area.Bottom + gap;
        if (y + h > m.Work.Bottom) y = area.Top - gap - h;
        if (y < m.Work.Top) { bar.BottomCentre(m); return; }
        bar.PlacePhysical(Math.Clamp((area.Left + area.Right - w) / 2, m.Work.Left, m.Work.Right - w), y);
    }

    private static bool Same(Pixels a, Pixels b) => a.Data.AsSpan().SequenceEqual(b.Data);

    public static Pixels Transpose(Pixels p)
    {
        var t = new Pixels(p.Height, p.Width);
        var src = p.Data;
        var dst = t.Data;
        for (var y = 0; y < p.Height; y++)
        for (var x = 0; x < p.Width; x++)
            Buffer.BlockCopy(src, (y * p.Width + x) * 4, dst, (x * t.Width + y) * 4, 4);
        return t;
    }

    /// <summary>Joins frames top to bottom by finding where each new one overlaps the last.</summary>
    private sealed class Stitcher
    {
        private readonly List<byte[]> _rows = new();
        private readonly int _width;
        private Pixels _last;
        private int _footer;

        public int Length => _rows.Count + _footer;

        public Stitcher(Pixels first)
        {
            _width = first.Width;
            _last = first;
            for (var y = 0; y < first.Height; y++) _rows.Add(Row(first, y));
        }

        private static byte[] Row(Pixels p, int y)
        {
            var row = new byte[p.Stride];
            Buffer.BlockCopy(p.Data, y * p.Stride, row, 0, p.Stride);
            return row;
        }

        private static ulong[] Hashes(Pixels p)
        {
            var h = new ulong[p.Height];
            for (var y = 0; y < p.Height; y++)
            {
                ulong v = 1469598103934665603;
                var span = p.Data.AsSpan(y * p.Stride, p.Stride);
                for (var i = 0; i < span.Length; i += 4)
                {
                    v ^= (ulong)(span[i] | span[i + 1] << 8 | span[i + 2] << 16);
                    v *= 1099511628211;
                }
                h[y] = v;
            }
            return h;
        }

        /// <summary>Adds a frame. Returns false if it added nothing (the end of the page).</summary>
        public bool Add(Pixels next)
        {
            var a = Hashes(_last);
            var b = Hashes(next);
            var h = a.Length;

            // Rows that didn't move at all are a fixed header or footer.
            var header = 0;
            while (header < h && a[header] == b[header]) header++;
            if (header == h) return false;
            var footer = 0;
            while (footer < h - header && a[h - 1 - footer] == b[h - 1 - footer]) footer++;

            var body = h - header - footer;
            var shift = -1;
            for (var s = 1; s < body; s++)
            {
                var overlap = body - s;
                if (overlap < Math.Min(24, body / 4)) break;
                var match = 0;
                var checks = 0;
                for (var k = 0; k < overlap; k += Math.Max(1, overlap / 64))
                {
                    checks++;
                    if (a[header + s + k] == b[header + k]) match++;
                }
                if (match >= checks * 0.95) { shift = s; break; }
            }
            if (shift < 0) shift = body; // no overlap found: the page jumped, append the whole body

            // Drop the old footer, add the new rows, and remember the footer to add at the very end.
            if (_footer > 0) _rows.RemoveRange(_rows.Count - _footer, _footer);
            for (var y = header + body - shift; y < header + body; y++) _rows.Add(Row(next, y));
            for (var y = h - footer; y < h; y++) _rows.Add(Row(next, y));
            _footer = footer;
            _last = next;
            return true;
        }

        public Pixels Result()
        {
            var p = new Pixels(_width, _rows.Count);
            for (var y = 0; y < _rows.Count; y++) Buffer.BlockCopy(_rows[y], 0, p.Data, y * p.Stride, p.Stride);
            return p;
        }
    }

    private sealed class ScrollBarWindow : FloatingWindow
    {
        private readonly TextBlock _status;
        public bool Stopped { get; private set; }
        public bool Cancelled { get; private set; }

        public ScrollBarWindow()
        {
            ShowActivated = false;
            SizeToContent = SizeToContent.WidthAndHeight;
            var panel = new DockPanel { Margin = new Thickness(14, 6, 6, 6) };
            var done = new Button { Content = "Done", Style = (Style)Application.Current.FindResource("Solid"), Margin = new Thickness(6, 0, 0, 0) };
            done.Click += (_, _) => Stopped = true;
            var cancel = new Button { Content = "Cancel", Style = (Style)Application.Current.FindResource("Quiet"), Margin = new Thickness(12, 0, 0, 0) };
            cancel.Click += (_, _) => Cancelled = true;
            DockPanel.SetDock(done, Dock.Right);
            DockPanel.SetDock(cancel, Dock.Right);
            panel.Children.Add(done);
            panel.Children.Add(cancel);
            _status = new TextBlock { Text = "Scrolling. Keep the pointer still.", FontSize = 13, VerticalAlignment = VerticalAlignment.Center, MinWidth = 220 };
            System.Windows.Documents.Typography.SetNumeralAlignment(_status, FontNumeralAlignment.Tabular);
            _status.SetResourceReference(TextBlock.ForegroundProperty, "Ink");
            panel.Children.Add(_status);
            Content = panel;
        }

        public void Progress(int length, bool horizontal) =>
            _status.Text = $"Scrolling, {length:N0} px {(horizontal ? "wide" : "tall")} so far.";
    }
}

/// <summary>
/// The two-tone 1px edge drawn just outside a recorded or scrolled area: four thin windows that clicks pass through,
/// kept out of the capture.
/// </summary>
public sealed class AreaOutline
{
    private readonly List<Window> _parts = new();

    public AreaOutline(RECT r)
    {
        var scale = MonitorAt(r.Left, r.Top).Scale;
        var t = Math.Max(2, (int)Math.Round(2 * scale));
        // The angle points from outside to inside, so dark ends up outside on every side.
        Add(r.Left - t, r.Top - t, r.Width + 2 * t, t, 90);
        Add(r.Left - t, r.Bottom, r.Width + 2 * t, t, 270);
        Add(r.Left - t, r.Top, t, r.Height, 0);
        Add(r.Right, r.Top, t, r.Height, 180);
    }

    private void Add(int x, int y, int w, int h, double angle)
    {
        var win = new Window
        {
            WindowStyle = WindowStyle.None, ResizeMode = ResizeMode.NoResize, ShowInTaskbar = false, ShowActivated = false, Topmost = true,
            Width = 1, Height = 1, Left = -10000, Top = -10000, Title = "Toastie area",
            // Light on the inside, dark on the outside.
            Background = new LinearGradientBrush(new GradientStopCollection
            {
                new(Palette.EdgeDark, 0), new(Palette.EdgeDark, 0.5), new(Palette.EdgeLight, 0.5), new(Palette.EdgeLight, 1),
            }, angle) { MappingMode = BrushMappingMode.RelativeToBoundingBox },
        };
        win.SourceInitialized += (_, _) =>
        {
            var hwnd = new System.Windows.Interop.WindowInteropHelper(win).Handle;
            AddExStyle(hwnd, WS_EX_TRANSPARENT | WS_EX_LAYERED | WS_EX_NOACTIVATE | WS_EX_TOOLWINDOW);
            SetLayeredWindowAttributes(hwnd, 0, 255, 2);
            Native.ExcludeFromCapture(win);
            var corners = 1;
            DwmSetWindowAttribute(hwnd, 33, ref corners, sizeof(int));
            SetWindowPos(hwnd, HWND_TOPMOST, x, y, w, h, SWP_NOACTIVATE);
        };
        _parts.Add(win);
    }

    public void Show() { foreach (var p in _parts) p.Show(); }
    public void Close() { foreach (var p in _parts) p.Close(); }
}
