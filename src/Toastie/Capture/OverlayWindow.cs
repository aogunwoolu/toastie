using System;
using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using static Toastie.Native;

namespace Toastie.Capture;

/// <summary>The overlay on one monitor. All drawing is done by hand in <see cref="OnRender"/>, so a move is one repaint.</summary>
public sealed class OverlayWindow : Window
{
    private readonly Selector _s;
    private readonly Surface _surface;
    public Monitor Monitor { get; }

    public OverlayWindow(Selector selector, Monitor monitor, Pixels frozen)
    {
        _s = selector;
        Monitor = monitor;
        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false;
        Topmost = true;
        Background = Brushes.Black;
        Title = "Toastie capture";
        AutomationProperties.SetName(this, selector.Hint);
        WindowStartupLocation = WindowStartupLocation.Manual;
        Left = monitor.Bounds.Left / monitor.Scale;
        Top = monitor.Bounds.Top / monitor.Scale;
        Width = monitor.Bounds.Width / monitor.Scale;
        Height = monitor.Bounds.Height / monitor.Scale;
        _surface = new Surface(this, selector);
        _surface.SetBackdrop(frozen);
        Content = _surface;
        Cursor = Cursors.None;
        DpiChanged += (_, _) => Dispatcher.BeginInvoke(Place, DispatcherPriority.Send);
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        ExcludeFromCapture(this);
        Native.Corners(this, 1);
        Place();
    }

    /// <summary>Puts the window exactly over its monitor, in physical pixels, whatever the scaling.</summary>
    private void Place()
    {
        var b = Monitor.Bounds;
        SetWindowPos(new WindowInteropHelper(this).Handle, HWND_TOPMOST, b.Left, b.Top, b.Width, b.Height, SWP_NOACTIVATE);
    }

    public void SetBackdrop(Pixels p) => _surface.SetBackdrop(p);
    public void Redraw()
    {
        GetCursorPos(out var pt);
        Cursor = _s.CursorFor(pt);
        if (Cursor == Cursors.None && !Monitor.Bounds.Contains(pt.X, pt.Y)) Cursor = Cursors.Arrow;
        _surface.InvalidateVisual();
    }

    /// <summary>Takes the overlay down, for when something has gone wrong: it covers the whole screen.</summary>
    public void Abandon() => _s.Cancel();

    public void Flash(string text) => _surface.Flash(text);

    protected override void OnMouseDown(MouseButtonEventArgs e) { _s.MouseDown(this, e); e.Handled = true; }
    protected override void OnMouseMove(MouseEventArgs e) => _s.MouseMove();
    protected override void OnMouseUp(MouseButtonEventArgs e) { _s.MouseUp(e); e.Handled = true; }
    protected override void OnMouseWheel(MouseWheelEventArgs e) => _s.Wheel(e.Delta);
    protected override void OnPreviewKeyDown(KeyEventArgs e) => _s.KeyDown(e);
    protected override void OnPreviewKeyUp(KeyEventArgs e) => _s.KeyUp(e);
    protected override void OnDeactivated(EventArgs e)
    {
        base.OnDeactivated(e);
        // Clicking another monitor's overlay moves activation there; anything else (Alt+Tab) cancels.
        Dispatcher.BeginInvoke(() =>
        {
            if (IsVisible && GetForegroundWindow() is var fg && !IsOverlay(fg)) _s.Cancel();
        }, DispatcherPriority.Background);
    }

    private static bool IsOverlay(IntPtr hwnd)
    {
        GetWindowThreadProcessId(hwnd, out var pid);
        return pid == Environment.ProcessId;
    }

    private sealed class Surface : FrameworkElement
    {
        private readonly OverlayWindow _w;
        private readonly Selector _s;
        private BitmapSource? _backdrop;
        private Pixels? _pixels;
        private string? _flash;
        private readonly DispatcherTimer _flashTimer;
        private static readonly Typeface Ui = new(SystemFonts.MessageFontFamily, FontStyles.Normal, FontWeights.Normal, FontStretches.Normal);
        private static readonly Typeface Mono = new(new FontFamily("Cascadia Mono, Consolas, Courier New"), FontStyles.Normal, FontWeights.Normal, FontStretches.Normal);

        public Surface(OverlayWindow w, Selector s)
        {
            _w = w;
            _s = s;
            RenderOptions.SetBitmapScalingMode(this, BitmapScalingMode.NearestNeighbor);
            _flashTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
            _flashTimer.Tick += (_, _) => { _flash = null; _flashTimer.Stop(); InvalidateVisual(); };
        }

        public void SetBackdrop(Pixels p)
        {
            _pixels = p;
            _backdrop = p.ToBitmap();
            InvalidateVisual();
        }

        public void Flash(string text)
        {
            _flash = text;
            _flashTimer.Stop();
            _flashTimer.Start();
            InvalidateVisual();
        }

        private double Scale => ActualWidth > 0 ? _w.Monitor.Bounds.Width / ActualWidth : 1;
        private Point Local(int x, int y) => new((x - _w.Monitor.Bounds.Left) / Scale, (y - _w.Monitor.Bounds.Top) / Scale);
        private Rect Local(RECT r) => new(Local(r.Left, r.Top), Local(r.Right, r.Bottom));

        protected override void OnRender(DrawingContext dc)
        {
            var full = new Rect(0, 0, ActualWidth, ActualHeight);
            if (_backdrop is not null) dc.DrawImage(_backdrop, full);

            var scrim = new SolidColorBrush(Palette.Scrim);
            var light = new Pen(new SolidColorBrush(Palette.EdgeLight), 1);
            var dark = new Pen(new SolidColorBrush(Palette.EdgeDark), 1);

            var highlight = _s.Highlight;
            if (highlight is { } h)
            {
                var r = Snap(Local(h));
                var outside = new CombinedGeometry(GeometryCombineMode.Exclude, new RectangleGeometry(full), new RectangleGeometry(r));
                dc.DrawGeometry(scrim, null, outside);
                Edge(dc, r, light, dark);
                Brackets(dc, r);
                if (_s.Settings.ShowMeasurements && _s.Rect is not null && r.Width >= 72 && r.Height >= 56 && MeasureAt(r) is { } at) Measure(dc, r, h, at.X, at.Y);
                else if (_s.Rect is not null || _s.Mode == Selector.Modes.Window) SizeLabel(dc, r, h);
            }
            else
            {
                dc.DrawRectangle(scrim, null, full);
            }

            var cursor = _s.Cursor;
            var onThis = _w.Monitor.Bounds.Contains(cursor.X, cursor.Y);
            var crosshair = onThis && !_s.ShowHandles && _s.Mode == Selector.Modes.Area && _s.Rect is null;
            if (crosshair) Crosshair(dc, Local(cursor.X, cursor.Y), light, dark);
            if (onThis && _s.Settings.ShowMagnifier && !_s.ShowHandles && _s.Purpose != SelectPurpose.Text) Loupe(dc, cursor);
            if (!_s.Started || _s.Adjusting) HintBox(dc, _s.Hint);
            if (_flash is not null && onThis) Label(dc, _flash, new Point(Local(cursor.X, cursor.Y).X + 16, Local(cursor.X, cursor.Y).Y - 28));
        }

        private Rect Snap(Rect r)
        {
            // Lines land on pixel centres so the 1px edges stay sharp.
            var s = Scale;
            double F(double v) => Math.Round(v * s) / s;
            return new Rect(new Point(F(r.Left), F(r.Top)), new Point(F(r.Right), F(r.Bottom)));
        }

        private void Edge(DrawingContext dc, Rect r, Pen light, Pen dark)
        {
            var px = 1 / Scale;
            dc.DrawRectangle(null, light, new Rect(r.X + px / 2, r.Y + px / 2, Math.Max(0, r.Width - px), Math.Max(0, r.Height - px)));
            dc.DrawRectangle(null, dark, new Rect(r.X - 0.5, r.Y - 0.5, r.Width + 1, r.Height + 1));
        }

        private void Crosshair(DrawingContext dc, Point c, Pen light, Pen dark)
        {
            const double gap = 9;
            var x = Math.Floor(c.X) + 0.5;
            var y = Math.Floor(c.Y) + 0.5;
            void V(Pen p, double off, double y1, double y2) => dc.DrawLine(p, new Point(x + off, y1), new Point(x + off, y2));
            void H(Pen p, double off, double x1, double x2) => dc.DrawLine(p, new Point(x1, y + off), new Point(x2, y + off));
            V(dark, -1, 0, y - gap); V(light, 0, 0, y - gap); V(dark, -1, y + gap, ActualHeight); V(light, 0, y + gap, ActualHeight);
            H(dark, -1, 0, x - gap); H(light, 0, 0, x - gap); H(dark, -1, x + gap, ActualWidth); H(light, 0, x + gap, ActualWidth);
        }

        /// <summary>
        /// A bold bracket at each corner, like the Area icon on the capture bar. They sit outside the selection so
        /// they never cover what's being captured, and move inside only where the screen ends.
        /// </summary>
        private void Brackets(DrawingContext dc, Rect r)
        {
            const double thick = 3, off = 2.5, inset = 2.5;
            // A selection that carries on onto another monitor has no corner here, so that side isn't pulled in.
            var left = r.Left >= -0.5 ? Math.Max(inset, r.Left - off) : r.Left - off;
            var top = r.Top >= -0.5 ? Math.Max(inset, r.Top - off) : r.Top - off;
            var right = r.Right <= ActualWidth + 0.5 ? Math.Min(ActualWidth - inset, r.Right + off) : r.Right + off;
            var bottom = r.Bottom <= ActualHeight + 0.5 ? Math.Min(ActualHeight - inset, r.Bottom + off) : r.Bottom + off;
            var arm = Math.Min(22, Math.Min(right - left, bottom - top) / 3);
            if (arm < 4) return;

            var g = new StreamGeometry();
            using (var c = g.Open())
            {
                void Corner(double x, double y, double dx, double dy)
                {
                    c.BeginFigure(new Point(x, y + dy * arm), false, false);
                    c.LineTo(new Point(x, y), true, false);
                    c.LineTo(new Point(x + dx * arm, y), true, false);
                }
                Corner(left, top, 1, 1);
                Corner(right, top, -1, 1);
                Corner(right, bottom, -1, -1);
                Corner(left, bottom, 1, -1);
            }
            g.Freeze();
            dc.DrawGeometry(null, Cap(Color.FromRgb(0x11, 0x11, 0x11), thick + 2), g);
            dc.DrawGeometry(null, Cap(Colors.White, thick), g);
        }

        private static Pen Cap(Color colour, double width)
        {
            var pen = new Pen(new SolidColorBrush(colour), width) { StartLineCap = PenLineCap.Square, EndLineCap = PenLineCap.Square, LineJoin = PenLineJoin.Miter };
            pen.Freeze();
            return pen;
        }

        /// <summary>
        /// Where the two measuring lines go: above and to the right, or the other side when there's no room. Null when
        /// the selection fills the screen, where they'd cover the capture; the size label is used instead.
        /// </summary>
        private Point? MeasureAt(Rect r)
        {
            const double away = 22, room = 34;
            double? y = r.Top >= room ? r.Top - away : ActualHeight - r.Bottom >= room ? r.Bottom + away : null;
            double? x = ActualWidth - r.Right >= room ? r.Right + away : r.Left >= room ? r.Left - away : null;
            return x is { } px && y is { } py ? new Point(px, py) : null;
        }

        /// <summary>Width and height in physical pixels, on lines along the selection like a technical drawing.</summary>
        private void Measure(DrawingContext dc, Rect r, RECT physical, double x, double y)
        {
            const double tick = 5;
            var wide = Number(physical.Width);
            var tall = Number(physical.Height);
            var mid = new Point((r.Left + r.Right) / 2, (r.Top + r.Bottom) / 2);
            var gapX = wide.Width / 2 + 8;
            var gapY = tall.Height / 2 + 5;

            var g = new StreamGeometry();
            using (var c = g.Open())
            {
                void Line(double x1, double y1, double x2, double y2) { c.BeginFigure(new Point(x1, y1), false, false); c.LineTo(new Point(x2, y2), true, false); }
                Line(r.Left, y - tick, r.Left, y + tick);
                Line(r.Left, y, mid.X - gapX, y);
                Line(mid.X + gapX, y, r.Right, y);
                Line(r.Right, y - tick, r.Right, y + tick);
                Line(x - tick, r.Top, x + tick, r.Top);
                Line(x, r.Top, x, mid.Y - gapY);
                Line(x, mid.Y + gapY, x, r.Bottom);
                Line(x - tick, r.Bottom, x + tick, r.Bottom);
            }
            g.Freeze();
            dc.DrawGeometry(null, Cap(Palette.EdgeDark, 3.5), g);
            dc.DrawGeometry(null, Cap(Colors.White, 1.5), g);
            Outlined(dc, wide, new Point(mid.X - wide.Width / 2, y - wide.Height / 2));
            Outlined(dc, tall, new Point(x - tall.Width / 2, mid.Y - tall.Height / 2));
        }

        private FormattedText Number(int value)
        {
            var t = Text(value.ToString(CultureInfo.CurrentCulture), 13, Brushes.White, Ui);
            t.SetFontWeight(FontWeights.SemiBold);
            return t;
        }

        /// <summary>White text with a dark edge, readable over anything.</summary>
        private static void Outlined(DrawingContext dc, FormattedText text, Point at)
        {
            var pen = new Pen(new SolidColorBrush(Color.FromRgb(0x11, 0x11, 0x11)), 3) { LineJoin = PenLineJoin.Round };
            dc.DrawGeometry(null, pen, text.BuildGeometry(at));
            dc.DrawText(text, at);
        }
        private void SizeLabel(DrawingContext dc, Rect local, RECT physical)
        {
            var text = Format.Size(physical.Width, physical.Height);
            if (_s.Mode == Selector.Modes.Window && _s.Rect is null && _s.Hover is { } w && w.Title.Length > 0)
                text = $"{Trim(w.Title, 48)}   {text}";
            var ft = Text(text, 12, Palette.Brush("Ink"), Ui);
            var size = new Size(ft.Width + 12, ft.Height + 4);
            var pos = new Point(local.Right - size.Width, local.Bottom + 8);
            if (pos.Y + size.Height > ActualHeight - 4) pos = new Point(local.Right - size.Width - 8, local.Bottom - size.Height - 8);
            pos.X = Math.Clamp(pos.X, 4, Math.Max(4, ActualWidth - size.Width - 4));
            pos.Y = Math.Max(4, pos.Y);
            Box(dc, new Rect(pos, size), 4);
            dc.DrawText(ft, new Point(pos.X + 6, pos.Y + 2));
        }

        private static string Trim(string s, int max) => s.Length <= max ? s : s[..(max - 1)] + "…";

        private void Loupe(DrawingContext dc, POINT cursor)
        {
            if (_pixels is null || _backdrop is null) return;
            const double box = 120, strip = 40;
            var count = (int)Math.Round(box / _s.LoupeZoom);
            if (count % 2 == 0) count++;
            var cell = box / count;
            var mx = cursor.X - _w.Monitor.Bounds.Left;
            var my = cursor.Y - _w.Monitor.Bounds.Top;

            var c = Local(cursor.X, cursor.Y);
            var pos = new Point(c.X + 24, c.Y + 24);
            if (pos.X + box > ActualWidth) pos.X = c.X - 24 - box;
            if (pos.Y + box + strip > ActualHeight) pos.Y = c.Y - 24 - box - strip;

            var frame = new Rect(pos.X - 1, pos.Y - 1, box + 2, box + strip + 2);
            dc.DrawRoundedRectangle(Palette.Brush("Surface"), new Pen(Palette.Brush("Ink3"), 1), frame, 6, 6);

            // The pixels around the hotspot, blown up with no smoothing.
            var half = count / 2;
            var src = new Int32Rect(mx - half, my - half, count, count);
            var clipped = _pixels.Clip(src);
            dc.PushClip(new RectangleGeometry(new Rect(pos, new Size(box, box)), 5, 5));
            dc.DrawRectangle(Brushes.Black, null, new Rect(pos, new Size(box, box)));
            if (clipped.Width > 0 && clipped.Height > 0)
            {
                var crop = new CroppedBitmap(_backdrop, clipped);
                dc.DrawImage(crop, new Rect(pos.X + (clipped.X - src.X) * cell, pos.Y + (clipped.Y - src.Y) * cell, clipped.Width * cell, clipped.Height * cell));
            }
            var grid = new Pen(new SolidColorBrush(Color.FromArgb(38, 0, 0, 0)), 1);
            for (var i = 1; i < count; i++)
            {
                dc.DrawLine(grid, new Point(pos.X + i * cell, pos.Y), new Point(pos.X + i * cell, pos.Y + box));
                dc.DrawLine(grid, new Point(pos.X, pos.Y + i * cell), new Point(pos.X + box, pos.Y + i * cell));
            }
            var centre = new Rect(pos.X + half * cell, pos.Y + half * cell, cell, cell);
            dc.DrawRectangle(null, new Pen(new SolidColorBrush(Palette.EdgeDark), 1), new Rect(centre.X - 1, centre.Y - 1, centre.Width + 2, centre.Height + 2));
            dc.DrawRectangle(null, new Pen(Brushes.White, 1), centre);
            dc.Pop();

            // Readout: coordinates, the colour value and a swatch.
            var colour = _pixels.ColorAt(mx, my);
            // Two lines, so four-digit coordinates and the colour never collide.
            var y = pos.Y + box + 3;
            dc.DrawText(Text($"{mx}, {my}", 12, Palette.Brush("Ink"), Ui), new Point(pos.X + 7, y));
            dc.DrawRectangle(new SolidColorBrush(colour), new Pen(Palette.Brush("Line"), 1), new Rect(pos.X + 7.5, y + 22.5, 10, 10));
            dc.DrawText(Text(Format.Hex(colour), 12, Palette.Brush("Ink2"), Mono), new Point(pos.X + 23, y + 19));
        }

        private void HintBox(DrawingContext dc, string hint)
        {
            var work = _w.Monitor.Work;
            var ft = Text(hint, 12, Palette.Brush("Ink2"), Ui);
            var size = new Size(ft.Width + 20, ft.Height + 12);
            var bottom = Local(work.Left, work.Bottom).Y;
            var pos = new Point((ActualWidth - size.Width) / 2, bottom - 20 - size.Height);
            Box(dc, new Rect(pos, size), 6);
            dc.DrawText(ft, new Point(pos.X + 10, pos.Y + 6));
        }

        private void Label(DrawingContext dc, string text, Point at)
        {
            var ft = Text(text, 12, Palette.Brush("Ink"), Ui);
            var r = new Rect(at, new Size(ft.Width + 12, ft.Height + 4));
            Box(dc, r, 4);
            dc.DrawText(ft, new Point(r.X + 6, r.Y + 2));
        }

        private static void Box(DrawingContext dc, Rect r, double radius) =>
            dc.DrawRoundedRectangle(Palette.Brush("Surface"), new Pen(Palette.Brush("Line"), 1), r, radius, radius);

        private FormattedText Text(string s, double size, Brush brush, Typeface face) =>
            new(s, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, face, size, brush, VisualTreeHelper.GetDpi(this).PixelsPerDip);
    }
}
