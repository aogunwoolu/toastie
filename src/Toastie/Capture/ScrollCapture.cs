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
            bar.ShowPreview(stitcher.Preview(), false);

            // Scroll less than a screenful each time so consecutive frames always overlap well.
            int Notches(int length) => -120 * Math.Clamp(length / 300, 1, 3);

            Native.Wheel(Notches(area.Height), false);
            var next = await Settled(area);
            if (MostlySame(first, next))
            {
                // Nothing moved down: try sideways, for wide sheets and timelines.
                horizontal = true;
                Native.Wheel(Notches(area.Width), true);
                next = await Settled(area);
                if (MostlySame(first, next)) { SetCursorPos(before.X, before.Y); return first; }
                stitcher = new Stitcher(Transpose(first));
                bar.ShowPreview(stitcher.Preview(), true);
            }

            // Esc stops it too. The scrolled app has the keyboard, so ask Windows for the key.
            bool Escape() => (Native.GetAsyncKeyState(0x1B) & 0x8000) != 0;
            var still = 0;
            var pinned = 0;
            while (!bar.Stopped && !bar.Cancelled)
            {
                if (Escape()) { SetCursorPos(before.X, before.Y); return null; }
                var frame = horizontal ? Transpose(next) : next;
                var step = stitcher.Add(frame);
                still = step == Step.End ? still + 1 : 0;
                pinned = step == Step.Pinned ? pinned + 1 : step == Step.Moved ? 0 : pinned;
                bar.Progress(stitcher.Length, horizontal);
                bar.ShowPreview(stitcher.Preview(), horizontal);
                // Pinned: the page scrolled but only an animation changed, as on a sticky section or at the bottom
                // of a page with something moving on it. Keep going for a while, then call it the end.
                if (still >= 2 || pinned >= 6 || stitcher.Length >= MaxLength) break;
                Native.Wheel(Notches(horizontal ? area.Width : area.Height), horizontal);
                next = await Settled(area);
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

    /// <summary>Beside the area (right, else left), top-aligned with it; otherwise in the area's bottom-right corner.
    /// It's kept out of captures, so even there it never ends up in the picture.</summary>
    private static void PlaceBar(FloatingWindow bar, RECT area)
    {
        var m = MonitorAt((area.Left + area.Right) / 2, (area.Top + area.Bottom) / 2);
        var (w, h) = bar.PhysicalSize();
        var gap = (int)(12 * m.Scale);
        var y = Math.Clamp(area.Top, m.Work.Top + gap, Math.Max(m.Work.Top + gap, m.Work.Bottom - h - gap));
        if (area.Right + gap + w <= m.Work.Right) bar.PlacePhysical(area.Right + gap, y);
        else if (area.Left - gap - w >= m.Work.Left) bar.PlacePhysical(area.Left - gap - w, y);
        else bar.PlacePhysical(Math.Max(m.Work.Left, area.Right - w - gap), Math.Max(m.Work.Top, area.Bottom - h - gap));
    }

    /// <summary>Waits for the app to finish scrolling (smooth scrolling and lazy loading take a moment), then
    /// returns the frame. Gives up waiting after about a second, for pages that never stop animating.</summary>
    private static async Task<Pixels> Settled(RECT area)
    {
        await Task.Delay(120);
        var prev = ScreenGrab.Capture(area);
        for (var i = 0; i < 12; i++)
        {
            await Task.Delay(70);
            var cur = ScreenGrab.Capture(area);
            if (MostlySame(prev, cur)) return cur;
            prev = cur;
        }
        return prev;
    }

    /// <summary>Same apart from a small animated part (a spinner, a blinking caret, a video).</summary>
    private static bool MostlySame(Pixels a, Pixels b)
    {
        if (a.Width != b.Width || a.Height != b.Height) return false;
        var ha = Hashes(a);
        var hb = Hashes(b);
        var same = 0;
        for (var y = 0; y < ha.Length; y++) if (ha[y] == hb[y]) same++;
        return same >= ha.Length * 0.98;
    }

    private static ulong[] Hashes(Pixels p)
    {
        var h = new ulong[p.Height];
        for (var y = 0; y < p.Height; y++)
        {
            ulong v = 1469598103934665603;
            var span = p.Data.AsSpan(y * p.Stride, p.Width * 4);
            for (var i = 0; i < span.Length; i += 4)
            {
                v ^= (ulong)(span[i] | span[i + 1] << 8 | span[i + 2] << 16);
                v *= 1099511628211;
            }
            h[y] = v;
        }
        return h;
    }

    private enum Step { Moved, Pinned, End }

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
        private int _footer;

        public int Length => _rows.Count + _footer;

        // Preview: a small copy built a few rows at a time, so it costs the same however long the page gets.
        private const int PreviewWidth = 240;
        private readonly List<byte[]> _preview = new();
        private int _dirtyFrom;

        public Pixels Preview()
        {
            var scale = Math.Min(1.0, PreviewWidth / (double)_width);
            var pw = Math.Max(1, (int)(_width * scale));
            var target = Math.Max(1, (int)(_rows.Count * scale));
            var from = Math.Min(_preview.Count, (int)(_dirtyFrom * scale));
            _preview.RemoveRange(from, _preview.Count - from);
            var block = 1 / scale;
            for (var j = _preview.Count; j < target; j++)
            {
                var y0 = (int)(j * block);
                var y1 = Math.Min(_rows.Count, Math.Max(y0 + 1, (int)((j + 1) * block)));
                var row = new byte[pw * 4];
                for (var x = 0; x < pw; x++)
                {
                    var x0 = (int)(x * block);
                    var x1 = Math.Min(_width, Math.Max(x0 + 1, (int)((x + 1) * block)));
                    int b = 0, g = 0, r = 0, n = 0;
                    for (var y = y0; y < y1; y += 2)
                    for (var xx = x0; xx < x1; xx += 2)
                    {
                        var s = _rows[y];
                        var i = xx * 4;
                        b += s[i]; g += s[i + 1]; r += s[i + 2]; n++;
                    }
                    row[x * 4] = (byte)(b / n); row[x * 4 + 1] = (byte)(g / n); row[x * 4 + 2] = (byte)(r / n); row[x * 4 + 3] = 255;
                }
                _preview.Add(row);
            }
            _dirtyFrom = _rows.Count;
            var p = new Pixels(pw, _preview.Count);
            for (var y = 0; y < _preview.Count; y++) Buffer.BlockCopy(_preview[y], 0, p.Data, y * p.Stride, p.Stride);
            return p;
        }

        public Stitcher(Pixels first)
        {
            _width = first.Width;
            _lastHashes = Hashes(first);
            _lastGrid = Grid(first, out _bands);
            for (var y = 0; y < first.Height; y++) _rows.Add(Row(first, y));
        }

        private ulong[] _lastHashes;
        private byte[] _lastGrid;
        private readonly int _bands;
        private int _lastShift;
        private int _guesses;

        private static byte[] Row(Pixels p, int y)
        {
            var row = new byte[p.Stride];
            Buffer.BlockCopy(p.Data, y * p.Stride, row, 0, p.Stride);
            return row;
        }

        // Each row is reduced to the brightness of narrow vertical bands. Comparing bands rather than whole rows
        // lets a match ignore the parts of a row that don't scroll with the page: a sticky column, an animation.
        private const int BandWidth = 8;
        private const int Tolerance = 6;

        private static byte[] Grid(Pixels p, out int bands)
        {
            bands = Math.Max(1, p.Width / BandWidth);
            var g = new byte[p.Height * bands];
            var d = p.Data;
            for (var y = 0; y < p.Height; y++)
            {
                var rowStart = y * p.Stride;
                for (var c = 0; c < bands; c++)
                {
                    int x0 = c * p.Width / bands, x1 = (c + 1) * p.Width / bands, sum = 0;
                    for (var x = x0; x < x1; x++)
                    {
                        var i = rowStart + x * 4;
                        sum += d[i] + d[i + 1] * 5 + d[i + 2] * 2; // B, G, R weighted roughly as the eye sees them
                    }
                    g[y * bands + c] = (byte)(sum / (8 * Math.Max(1, x1 - x0)));
                }
            }
            return g;
        }

        /// <summary>Adds a frame: Moved if new rows were added, Pinned if the page scrolled but nothing on it moved
        /// (only an animation changed), End if nothing changed at all.</summary>
        public Step Add(Pixels next)
        {
            var a = _lastHashes;
            var b = Hashes(next);
            var h = a.Length;
            var n = _bands;
            var ga = _lastGrid;
            var gb = Grid(next, out _);

            // Rows that didn't move at all are a fixed header or footer.
            var header = 0;
            while (header < h && a[header] == b[header]) header++;
            if (header == h) return Step.End;
            var footer = 0;
            while (footer < h - header && a[h - 1 - footer] == b[h - 1 - footer]) footer++;
            // Blank rows look unchanged whether they scrolled or not; a real fixed bar has something on it.
            // Hand plain rows at the inner edge back to the body, or they'd be mistaken for part of the bar.
            while (header > 0 && Plain(next, header - 1)) header--;
            while (footer > 0 && Plain(next, h - footer)) footer--;
            var body = h - header - footer;
            int top = header, bottom = header + body;

            // Bands that stayed put inside the body (margins, a sticky column) say nothing about how far it scrolled.
            var moving = new bool[n];
            for (var c = 0; c < n; c++)
            {
                var diff = 0;
                for (var y = top; y < bottom && diff < 3; y++)
                    if (Math.Abs(ga[y * n + c] - gb[y * n + c]) > Tolerance) diff++;
                moving[c] = diff >= 3;
            }

            // Only cells with vertical detail (text, edges) pin down a vertical offset; flat background matches anywhere.
            var cells = new List<int>();
            var cellRows = new List<int>();
            var detailed = 0;
            for (var y = Math.Max(top, 1); y < bottom - 1; y++)
            for (var c = 0; c < n; c++)
            {
                var i = y * n + c;
                var v = ga[i];
                if (Math.Abs(v - ga[i - n]) + Math.Abs(ga[i + n] - v) <= 12) continue;
                detailed++;
                if (!moving[c]) continue;
                cells.Add(i);
                cellRows.Add(y);
            }

            // Almost all the detail stayed where it was: the page didn't really scroll, something on it just changed.
            if (detailed >= 400 && cells.Count < detailed * 0.05) { Remember(b, gb); return Step.Pinned; }

            // Thin out very busy frames so the search stays quick.
            var stride = Math.Max(1, cells.Count / 40000);

            var minOverlap = Math.Min(24, body / 4);
            // Score each offset by the detail in tiles (one band by 32 rows) that line up at it. An animation lines up
            // at no offset, so its tiles just drop out rather than dragging the right offset's score down.
            var scores = new List<(int Shift, int Score)>();
            var tiles = ((h + 31) >> 5) * n;
            var tileCount = new int[tiles];
            var tileMatch = new int[tiles];
            var first = 0; // first cell at or below top + s; cells are in row order
            for (var s = 1; body - s >= minOverlap; s++)
            {
                while (first < cells.Count && cellRows[first] < top + s) first++;
                if ((cells.Count - first) / stride < 20) break;
                Array.Clear(tileCount);
                Array.Clear(tileMatch);
                var off = s * n;
                for (var k = first; k < cells.Count; k += stride)
                {
                    var i = cells[k];
                    var t = (cellRows[k] >> 5) * n + i % n;
                    tileCount[t]++;
                    if (Math.Abs(ga[i] - gb[i - off]) <= Tolerance) tileMatch[t]++;
                }
                var agreeing = 0;
                for (var t = 0; t < tiles; t++)
                    if (tileCount[t] >= 3 && tileMatch[t] >= tileCount[t] * 0.8) agreeing += tileCount[t];
                if (agreeing >= 40) scores.Add((s, agreeing));
            }

            int shift;
            if (scores.Count > 0)
            {
                // Repeating content (list rows) lines up nearly as well at several offsets; of those, take the one
                // closest to the usual scroll distance.
                var top1 = 0;
                foreach (var x in scores) top1 = Math.Max(top1, x.Score);                var best = -1;
                foreach (var x in scores)
                {
                    if (x.Score < top1 * 0.9) continue;
                    if (best < 0 || (_lastShift > 0 ? Math.Abs(x.Shift - _lastShift) < Math.Abs(best - _lastShift) : x.Score > Score(best)))
                        best = x.Shift;
                }
                int Score(int s) { foreach (var x in scores) if (x.Shift == s) return x.Score; return 0; }
                shift = _lastShift = best;
                _guesses = 0;
            }
            else if (_lastShift > 0 && _lastShift < body && footer < 8 && _guesses < 2)
            {
                // Nothing to match, but the bottom changed: the overlap fell in a blank stretch of the page.
                // Assume it scrolled as far as last time (the wheel moves the same distance each time).
                shift = _lastShift;
                _guesses++;
            }
            else
            {
                // Only an animation changed, or a sticky section held still while the page scrolled behind it.
                Remember(b, gb);
                return Step.Pinned;
            }

            // Drop the old footer, add the new rows, and remember the footer to add at the very end.
            _dirtyFrom = Math.Min(_dirtyFrom, _rows.Count - _footer);
            if (_footer > 0) _rows.RemoveRange(_rows.Count - _footer, _footer);
            for (var y = bottom - shift; y < bottom; y++) _rows.Add(Row(next, y));
            for (var y = h - footer; y < h; y++) _rows.Add(Row(next, y));
            _footer = footer;
            Remember(b, gb);
            return Step.Moved;
        }

        private static bool Plain(Pixels p, int y)
        {
            var row = p.Data.AsSpan(y * p.Stride, p.Stride);
            var px = System.Runtime.InteropServices.MemoryMarshal.Cast<byte, uint>(row);
            var c = px[0] & 0xFFFFFF;
            foreach (var v in px) if ((v & 0xFFFFFF) != c) return false;
            return true;
        }

        private void Remember(ulong[] hashes, byte[] grid)
        {
            _lastHashes = hashes;
            _lastGrid = grid;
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
        private readonly Image _image = new() { Stretch = Stretch.Uniform, StretchDirection = StretchDirection.DownOnly };
        private readonly ScrollViewer _scroll;
        public bool Stopped { get; private set; }
        public bool Cancelled { get; private set; }

        public ScrollBarWindow()
        {
            ShowActivated = false;
            Width = 280;
            SizeToContent = SizeToContent.Height;
            Title = "Scrolling capture";
            var root = new StackPanel { Margin = new Thickness(8) };

            // What's been captured so far, kept scrolled to the newest part.
            RenderOptions.SetBitmapScalingMode(_image, BitmapScalingMode.HighQuality);
            _scroll = new ScrollViewer
            {
                Content = _image, Height = 360, VerticalScrollBarVisibility = ScrollBarVisibility.Hidden,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Hidden,
            };
            var frame = new Border { Child = _scroll, CornerRadius = new CornerRadius(4), BorderThickness = new Thickness(1), ClipToBounds = true };
            frame.SetResourceReference(Border.BorderBrushProperty, "Line");
            frame.SetResourceReference(Border.BackgroundProperty, "Paper");
            System.Windows.Automation.AutomationProperties.SetName(frame, "Preview of the capture so far");
            root.Children.Add(frame);

            _status = new TextBlock { Text = "Scrolling. Keep the pointer still. Esc cancels.", FontSize = 13, Margin = new Thickness(2, 8, 2, 0), TextWrapping = TextWrapping.Wrap };
            System.Windows.Documents.Typography.SetNumeralAlignment(_status, FontNumeralAlignment.Tabular);
            _status.SetResourceReference(TextBlock.ForegroundProperty, "Ink");
            root.Children.Add(_status);

            var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 8, 0, 0) };
            var cancel = new Button { Content = "Cancel", Style = (Style)Application.Current.FindResource("Quiet") };
            cancel.Click += (_, _) => Cancelled = true;
            var done = new Button { Content = "Done", Style = (Style)Application.Current.FindResource("Solid"), Margin = new Thickness(8, 0, 0, 0) };
            done.Click += (_, _) => Stopped = true;
            buttons.Children.Add(cancel);
            buttons.Children.Add(done);
            root.Children.Add(buttons);
            Content = root;
        }

        public void Progress(int length, bool horizontal) =>
            _status.Text = $"Scrolling, {length:N0} px {(horizontal ? "wide" : "tall")} so far.";

        public void ShowPreview(Pixels p, bool horizontal)
        {
            _image.Source = p.ToBitmap();
            // Sideways captures are stitched on their side; turn the preview back the right way round.
            _image.LayoutTransform = horizontal ? new MatrixTransform(0, 1, 1, 0, 0, 0) : Transform.Identity;
            // After layout has caught up, show the newest part.
            Dispatcher.BeginInvoke(() => { if (horizontal) _scroll.ScrollToRightEnd(); else _scroll.ScrollToEnd(); },
                System.Windows.Threading.DispatcherPriority.Loaded);
        }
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
