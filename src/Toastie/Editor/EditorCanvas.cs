using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;

namespace Toastie.Editor;

/// <summary>
/// The drawing surface. Shows the document at any zoom, with the dot canvas around it, and turns mouse and keyboard
/// input into shapes. Coordinates inside the document are image pixels.
/// </summary>
public sealed class EditorCanvas : FrameworkElement
{
    public Session Session { get; set; } = null!;
    public Tool Tool { get; set; } = Tool.Arrow;
    public ToolStyle ToolStyle { get; set; } = new();
    public double? Zoom { get; private set; } // null fits the window
    public Shape? Selected { get; private set; }
    public Rect? PendingCrop { get; private set; }

    public event Action? Changed;            // the document changed (after the change)
    public event Action? SelectionChanged;
    public event Action<TextShape>? EditText;
    public event Action? ZoomChanged;

    private Vector _pan;
    private Point? _panFrom;
    private bool _spaceDown;
    private Shape? _drawing;
    private Point _start;
    private Point _last;
    private int _handle = -1;
    private bool _moved;
    private bool _checkpointed;

    public EditorCanvas()
    {
        Focusable = true;
        FocusVisualStyle = null;
        ClipToBounds = true;
        AllowDrop = true;
        RenderOptions.SetBitmapScalingMode(this, BitmapScalingMode.HighQuality);
    }

    private Document Doc => Session.Doc;

    // View transform

    public double Scale
    {
        get
        {
            if (Zoom is { } z) return z;
            var c = Doc.Canvas;
            if (ActualWidth < 1 || ActualHeight < 1) return 1;
            return Math.Min(1, Math.Min((ActualWidth - 80) / c.Width, (ActualHeight - 80) / c.Height));
        }
    }

    private Point Origin
    {
        get
        {
            var c = Doc.Canvas;
            var s = Scale;
            return new Point(Math.Round((ActualWidth - c.Width * s) / 2 - c.X * s + _pan.X), Math.Round((ActualHeight - c.Height * s) / 2 - c.Y * s + _pan.Y));
        }
    }

    public Point ToDoc(Point view) { var o = Origin; var s = Scale; return new Point((view.X - o.X) / s, (view.Y - o.Y) / s); }
    public Point ToView(Point doc) { var o = Origin; var s = Scale; return new Point(doc.X * s + o.X, doc.Y * s + o.Y); }
    public Rect ToView(Rect doc) => new(ToView(doc.TopLeft), ToView(doc.BottomRight));

    public void SetZoom(double? zoom, Point? around = null)
    {
        if (zoom is null) { Zoom = null; _pan = default; }
        else
        {
            var anchor = around ?? new Point(ActualWidth / 2, ActualHeight / 2);
            var docPoint = ToDoc(anchor);
            Zoom = Math.Clamp(zoom.Value, 0.1, 8);
            _pan = default;
            var now = ToView(docPoint);
            _pan = anchor - now;
        }
        InvalidateVisual();
        ZoomChanged?.Invoke();
    }

    // Drawing

    protected override void OnRender(DrawingContext dc)
    {
        dc.DrawRectangle(Brushes.Transparent, null, new Rect(0, 0, ActualWidth, ActualHeight));
        if (Session is null) return;
        var s = Scale;
        var o = Origin;
        var canvas = ToView(Doc.Canvas);

        dc.DrawRectangle(Palette.Brush("Line"), null, new Rect(canvas.X - 1, canvas.Y - 1, canvas.Width + 2, canvas.Height + 2));
        dc.PushClip(new RectangleGeometry(canvas));
        dc.PushTransform(new MatrixTransform(s, 0, 0, s, o.X, o.Y));
        Session.Renderer.Draw(dc, Doc, VisualTreeHelper.GetDpi(this).PixelsPerDip);
        if (_drawing is not null && !Doc.Shapes.Contains(_drawing)) Session.Renderer.DrawShape(dc, Doc, _drawing, 1);
        dc.Pop();
        dc.Pop();

        // Crop: the part that will be cut away is dimmed.
        var crop = PendingCrop ?? (Tool == Tool.Crop ? Doc.Crop : null);
        if (crop is { } c)
        {
            var cv = ToView(c);
            dc.DrawGeometry(new SolidColorBrush(Palette.Scrim), null,
                new CombinedGeometry(GeometryCombineMode.Exclude, new RectangleGeometry(canvas), new RectangleGeometry(cv)));
            Edge(dc, cv);
            Handles(dc, cv);
        }
        else if (Doc.Crop is { } applied && Tool != Tool.Crop)
        {
            var cv = ToView(applied);
            dc.DrawGeometry(new SolidColorBrush(Color.FromArgb(200, Palette.ColorOf("Paper").R, Palette.ColorOf("Paper").G, Palette.ColorOf("Paper").B)), null,
                new CombinedGeometry(GeometryCombineMode.Exclude, new RectangleGeometry(canvas), new RectangleGeometry(cv)));
        }

        if (Selected is { } sel && Doc.Shapes.Contains(sel))
        {
            var b = ToView(sel.Bounds);
            b.Inflate(4, 4);
            dc.DrawRectangle(null, new Pen(Palette.Brush("Ink"), 1) { DashStyle = new DashStyle(new double[] { 3, 3 }, 0) }, b);
            foreach (var h in HandlePoints(sel)) Handle(dc, ToView(h));
        }
    }

    private static void Edge(DrawingContext dc, Rect r)
    {
        dc.DrawRectangle(null, new Pen(new SolidColorBrush(Palette.EdgeDark), 1), new Rect(r.X - 0.5, r.Y - 0.5, r.Width + 1, r.Height + 1));
        dc.DrawRectangle(null, new Pen(Brushes.White, 1), new Rect(r.X + 0.5, r.Y + 0.5, Math.Max(0, r.Width - 1), Math.Max(0, r.Height - 1)));
    }

    private void Handles(DrawingContext dc, Rect r)
    {
        foreach (var p in RectHandles(r)) Handle(dc, p);
    }

    private static void Handle(DrawingContext dc, Point p) =>
        dc.DrawRectangle(Palette.Brush("Surface"), new Pen(Palette.Brush("Ink"), 1), new Rect(Math.Round(p.X) - 3.5, Math.Round(p.Y) - 3.5, 8, 8));

    private static Point[] RectHandles(Rect r) => new[]
    {
        r.TopLeft, new Point(r.X + r.Width / 2, r.Y), r.TopRight, new Point(r.Right, r.Y + r.Height / 2),
        r.BottomRight, new Point(r.X + r.Width / 2, r.Bottom), r.BottomLeft, new Point(r.X, r.Y + r.Height / 2),
    };

    private static IEnumerable<Point> HandlePoints(Shape s) => s switch
    {
        LineShape { Arrow: true, Variant: 1 } l => new[] { l.A, l.B, l.Control },
        LineShape l => new[] { l.A, l.B },
        BoxShape b => RectHandles(b.Rect),
        ImageLayer { Base: false } i => RectHandles(i.Rect),
        _ => Array.Empty<Point>(),
    };

    private int HandleAt(Shape s, Point view)
    {
        var pts = HandlePoints(s).ToArray();
        for (var i = 0; i < pts.Length; i++)
        {
            var v = ToView(pts[i]);
            if (Math.Abs(v.X - view.X) <= 12 && Math.Abs(v.Y - view.Y) <= 12) return i;
        }
        return -1;
    }

    private static Rect ResizeRect(Rect r, int handle, Point p)
    {
        double l = r.Left, t = r.Top, rr = r.Right, b = r.Bottom;
        if (handle is 0 or 6 or 7) l = p.X;
        if (handle is 2 or 3 or 4) rr = p.X;
        if (handle is 0 or 1 or 2) t = p.Y;
        if (handle is 4 or 5 or 6) b = p.Y;
        return new Rect(new Point(Math.Min(l, rr), Math.Min(t, b)), new Point(Math.Max(l, rr), Math.Max(t, b)));
    }

    // Mouse

    protected override void OnMouseDown(MouseButtonEventArgs e)
    {
        base.OnMouseDown(e);
        Focus();
        var view = e.GetPosition(this);
        if (e.ChangedButton == MouseButton.Middle || (e.ChangedButton == MouseButton.Left && _spaceDown))
        {
            _panFrom = view;
            CaptureMouse();
            Cursor = Cursors.SizeAll;
            return;
        }
        if (e.ChangedButton != MouseButton.Left) return;

        var p = ToDoc(view);
        _start = _last = p;
        _moved = false;
        _checkpointed = false;
        CaptureMouse();

        if (Tool == Tool.Crop)
        {
            var current = PendingCrop ?? Doc.Crop;
            _handle = current is { } cr ? RectHandles(ToView(cr)).Select((h, i) => (h, i)).FirstOrDefault(x => Math.Abs(x.h.X - view.X) <= 12 && Math.Abs(x.h.Y - view.Y) <= 12, (default, -1)).Item2 : -1;
            if (_handle < 0) PendingCrop = new Rect(p, p);
            InvalidateVisual();
            return;
        }

        // A click on a handle of the selected shape resizes it, whatever the tool.
        if (Selected is { } sel && Doc.Shapes.Contains(sel) && HandleAt(sel, view) is var h && h >= 0)
        {
            _handle = h;
            return;
        }
        _handle = -1;

        if (Tool == Tool.Select || (e.ClickCount == 1 && Keyboard.Modifiers.HasFlag(ModifierKeys.Control)))
        {
            var hit = HitTest(p);
            Select(hit);
            if (hit is TextShape ts && e.ClickCount == 2) { EditText?.Invoke(ts); ReleaseMouseCapture(); }
            return;
        }

        if (Tool == Tool.Text)
        {
            var existing = HitTest(p) as TextShape;
            if (existing is not null) { Select(existing); EditText?.Invoke(existing); ReleaseMouseCapture(); return; }
            Session.Checkpoint();
            var t = new TextShape { At = p, Colour = ToolStyle.Colour, Size = ToolStyle.FontSize, Variant = ToolStyle.Variant };
            Doc.Shapes.Add(t);
            Select(t);
            ReleaseMouseCapture();
            InvalidateVisual();
            EditText?.Invoke(t);
            return;
        }

        if (Tool == Tool.Counter)
        {
            Session.Checkpoint();
            var n = new CounterShape { Centre = p, Colour = ToolStyle.Colour, Width = ToolStyle.Width, Number = Doc.NextCounter() };
            Doc.Shapes.Add(n);
            Select(n);
            Changed?.Invoke();
            return;
        }

        _drawing = Tool switch
        {
            Tool.Arrow => new LineShape { Arrow = true, A = p, B = p },
            Tool.Line => new LineShape { A = p, B = p },
            Tool.Pen => new PenShape { Points = { p } },
            Tool.Rectangle => new BoxShape { Kind = BoxKind.Rectangle, Rect = new Rect(p, p) },
            Tool.Ellipse => new BoxShape { Kind = BoxKind.Ellipse, Rect = new Rect(p, p) },
            Tool.Highlight => new BoxShape { Kind = BoxKind.Highlight, Rect = new Rect(p, p) },
            Tool.Redact => new BoxShape { Kind = BoxKind.Redact, Rect = new Rect(p, p) },
            Tool.Magnify => new BoxShape { Kind = BoxKind.Magnify, Rect = new Rect(p, p) },
            Tool.Spotlight => new BoxShape { Kind = BoxKind.Spotlight, Rect = new Rect(p, p) },
            _ => null,
        };
        if (_drawing is not null)
        {
            _drawing.Colour = Tool == Tool.Highlight && ToolStyle.Colour == "#E5372B" ? "#F5C400" : ToolStyle.Colour;
            _drawing.Width = ToolStyle.Width;
            _drawing.Variant = ToolStyle.Variant;
        }
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        var view = e.GetPosition(this);
        if (_panFrom is { } from)
        {
            _pan += view - from;
            _panFrom = view;
            if (Zoom is null) Zoom = Scale;
            InvalidateVisual();
            return;
        }
        UpdateCursor(view);
        if (!IsMouseCaptured || e.LeftButton != MouseButtonState.Pressed) return;
        var p = ToDoc(view);
        var shift = Keyboard.Modifiers.HasFlag(ModifierKeys.Shift);
        if ((p - _start).Length * Scale > 2) _moved = true;
        if (!_moved) return;

        if (Tool == Tool.Crop)
        {
            if (_handle >= 0 && (PendingCrop ?? Doc.Crop) is { } cr) PendingCrop = ResizeRect(cr, _handle, p);
            else PendingCrop = Clamp(new Rect(_start, p));
            InvalidateVisual();
            return;
        }

        if (_handle >= 0 && Selected is { } sel)
        {
            Begin();
            switch (sel)
            {
                case LineShape l when _handle == 0: l.A = p; break;
                case LineShape l when _handle == 1: l.B = p; break;
                case LineShape l when _handle == 2: l.Bend = p - new Point((l.A.X + l.B.X) / 2, (l.A.Y + l.B.Y) / 2); break;
                case BoxShape b: b.Rect = ResizeRect(b.Rect, _handle, p); break;
                case ImageLayer i:
                    var nr = ResizeRect(i.Rect, _handle, p);
                    var k = i.Rect.Width / Math.Max(1, i.Rect.Height);
                    i.Rect = new Rect(nr.X, nr.Y, nr.Width, nr.Width / k); // images keep their shape
                    break;
            }
            InvalidateVisual();
            return;
        }

        if (_drawing is null && Selected is { } moving && (Tool == Tool.Select || Keyboard.Modifiers.HasFlag(ModifierKeys.Control)))
        {
            if (moving is ImageLayer { Base: true }) return;
            Begin();
            moving.Offset(p - _last);
            _last = p;
            InvalidateVisual();
            return;
        }

        switch (_drawing)
        {
            case LineShape l:
                l.B = shift ? Snap45(l.A, p) : p;
                if (l.Arrow && l.Variant == 1) l.Bend = Perp(l.A, l.B) * ((l.B - l.A).Length * 0.18);
                break;
            case PenShape pen:
                if ((p - pen.Points[^1]).Length * Scale >= 1.5) pen.Points.Add(p);
                break;
            case BoxShape { Kind: BoxKind.Highlight } h:
                // Book-style marker: drag along a line of text and it takes that line's height.
                var (px, br) = Session.Renderer.Base(Doc);
                var line = Effects.TextLine(px, (int)(_start.X - br.X), (int)(p.X - br.X), (int)(_start.Y - br.Y));
                h.Rect = line is { } ln && !shift
                    ? new Rect(new Point(Math.Min(_start.X, p.X), ln.Top + br.Y), new Point(Math.Max(_start.X, p.X), ln.Bottom + br.Y))
                    : new Rect(_start, p);
                break;
            case BoxShape b:
                var r = new Rect(_start, p);
                if (shift || b.Kind == BoxKind.Magnify) { var side = Math.Max(r.Width, r.Height); r = new Rect(_start, new Point(_start.X + Math.Sign(p.X - _start.X) * side, _start.Y + Math.Sign(p.Y - _start.Y) * side)); }
                b.Rect = r;
                break;
        }
        InvalidateVisual();
    }

    private void Begin()
    {
        if (_checkpointed) return;
        Session.Checkpoint();
        _checkpointed = true;
    }

    protected override void OnMouseUp(MouseButtonEventArgs e)
    {
        base.OnMouseUp(e);
        if (_panFrom is not null) { _panFrom = null; ReleaseMouseCapture(); UpdateCursor(e.GetPosition(this)); ZoomChanged?.Invoke(); return; }
        if (!IsMouseCaptured) return;
        ReleaseMouseCapture();

        if (Tool == Tool.Crop)
        {
            if (PendingCrop is { } pc && (pc.Width < 4 || pc.Height < 4)) PendingCrop = null;
            InvalidateVisual();
            Changed?.Invoke();
            return;
        }

        if (_drawing is not null)
        {
            var shape = _drawing;
            _drawing = null;
            var big = shape.Bounds.Width * Scale > 4 || shape.Bounds.Height * Scale > 4;
            if (!_moved || !big)
            {
                // A click instead of a drag: select what's under the pointer.
                Select(HitTest(ToDoc(e.GetPosition(this))));
                InvalidateVisual();
                return;
            }
            if (shape is PenShape pen) pen.Smooth();
            Session.Checkpoint();
            Doc.Shapes.Add(shape);
            Select(shape);
            Changed?.Invoke();
            return;
        }
        if (_checkpointed) Changed?.Invoke();
        _handle = -1;
        InvalidateVisual();
    }

    protected override void OnMouseWheel(MouseWheelEventArgs e)
    {
        base.OnMouseWheel(e);
        if (Keyboard.Modifiers.HasFlag(ModifierKeys.Control))
        {
            SetZoom(Scale * (e.Delta > 0 ? 1.2 : 1 / 1.2), e.GetPosition(this));
        }
        else
        {
            if (Zoom is null) Zoom = Scale;
            if (Keyboard.Modifiers.HasFlag(ModifierKeys.Shift)) _pan.X += e.Delta / 2.0; else _pan.Y += e.Delta / 2.0;
            InvalidateVisual();
        }
        e.Handled = true;
    }

    private void UpdateCursor(Point view)
    {
        if (_spaceDown) { Cursor = Cursors.Hand; return; }
        if (Selected is { } s && Doc.Shapes.Contains(s) && HandleAt(s, view) >= 0) { Cursor = Cursors.SizeAll; return; }
        Cursor = Tool switch
        {
            Tool.Select => HitTest(ToDoc(view)) is null ? Cursors.Arrow : Cursors.SizeAll,
            Tool.Text => Cursors.IBeam,
            _ => Cursors.Cross,
        };
    }

    // Keys

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (e.Key == Key.Space && !e.IsRepeat) { _spaceDown = true; Cursor = Cursors.Hand; e.Handled = true; return; }
        if (Selected is not { } s || !Doc.Shapes.Contains(s)) return;
        var step = Keyboard.Modifiers.HasFlag(ModifierKeys.Shift) ? 10 : 1;
        Vector? v = e.Key switch
        {
            Key.Left => new Vector(-step, 0), Key.Right => new Vector(step, 0),
            Key.Up => new Vector(0, -step), Key.Down => new Vector(0, step), _ => null,
        };
        if (v is { } mv && s is not ImageLayer { Base: true })
        {
            if (!e.IsRepeat) Session.Checkpoint();
            s.Offset(mv);
            Changed?.Invoke();
            e.Handled = true;
        }
        else if (e.Key is Key.Delete or Key.Back) { DeleteSelected(); e.Handled = true; }
    }

    protected override void OnKeyUp(KeyEventArgs e)
    {
        base.OnKeyUp(e);
        if (e.Key == Key.Space) { _spaceDown = false; Cursor = Cursors.Arrow; }
    }

    // Selection and editing

    public Shape? HitTest(Point p)
    {
        var tol = 6 / Scale;
        for (var i = Doc.Shapes.Count - 1; i >= 0; i--)
        {
            var s = Doc.Shapes[i];
            if (s is ImageLayer { Base: true }) continue;
            if (s.Hit(p, tol)) return s;
        }
        return null;
    }

    public void Select(Shape? s)
    {
        Selected = s;
        InvalidateVisual();
        SelectionChanged?.Invoke();
    }

    public void DeleteSelected()
    {
        if (Selected is not { } s || s is ImageLayer { Base: true }) return;
        Session.Checkpoint();
        Doc.Shapes.Remove(s);
        Select(null);
        Changed?.Invoke();
    }

    public void ApplyCrop()
    {
        if (PendingCrop is not { } c) return;
        Session.Checkpoint();
        Doc.Crop = Clamp(c);
        PendingCrop = null;
        Changed?.Invoke();
    }

    public void ClearCrop()
    {
        PendingCrop = null;
        if (Doc.Crop is null) return;
        Session.Checkpoint();
        Doc.Crop = null;
        Changed?.Invoke();
    }

    private Rect Clamp(Rect r)
    {
        var c = Doc.Canvas;
        r.Intersect(c);
        return r.IsEmpty ? c : new Rect(Math.Round(r.X), Math.Round(r.Y), Math.Round(r.Width), Math.Round(r.Height));
    }

    /// <summary>Applies a style change to the selected shape (colour, width, variant).</summary>
    public void Restyle(Action<Shape> change)
    {
        if (Selected is not { } s || s is ImageLayer) return;
        Session.Checkpoint();
        change(s);
        Changed?.Invoke();
        InvalidateVisual();
    }

    private static Point Snap45(Point a, Point b)
    {
        var v = b - a;
        var angle = Math.Round(Math.Atan2(v.Y, v.X) / (Math.PI / 4)) * (Math.PI / 4);
        return a + new Vector(Math.Cos(angle), Math.Sin(angle)) * v.Length;
    }

    private static Vector Perp(Point a, Point b)
    {
        var v = b - a;
        if (v.Length < 0.01) return default;
        v.Normalize();
        return new Vector(v.Y, -v.X);
    }

    // Dropping images in to combine captures

    protected override void OnDragOver(DragEventArgs e)
    {
        e.Effects = e.Data.GetDataPresent(DataFormats.FileDrop) || e.Data.GetDataPresent(DataFormats.Bitmap) ? DragDropEffects.Copy : DragDropEffects.None;
        e.Handled = true;
    }

    protected override void OnDrop(DragEventArgs e)
    {
        var at = ToDoc(e.GetPosition(this));
        if (e.Data.GetData(DataFormats.FileDrop) is string[] files)
        {
            foreach (var f in files)
            {
                try
                {
                    var bmp = Pixels.Load(f).ToBitmap();
                    Select(Session.AddImage(bmp, at));
                    at.Offset(24, 24);
                }
                catch { Notice.Show("That file isn't an image Toastie can open."); }
            }
        }
        else if (e.Data.GetData(DataFormats.Bitmap) is System.Windows.Media.Imaging.BitmapSource b)
        {
            Select(Session.AddImage(b, at));
        }
        Changed?.Invoke();
        e.Handled = true;
    }
}
