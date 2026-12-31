using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Media.Imaging;

namespace Toastie.Editor;

/// <summary>
/// Draws a document in its own coordinates (one unit per image pixel). The same code draws the editor canvas
/// and the exported picture, so what you see is what you get.
/// </summary>
public sealed class Renderer
{
    private readonly Dictionary<string, BitmapSource> _images;
    private readonly Dictionary<string, BitmapSource> _redactCache = new();
    private Pixels? _base;
    private Rect _baseRect;
    private string _baseKey = "";
    private static readonly Typeface Ui = new(SystemFonts.MessageFontFamily, FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal);
    private static readonly Typeface UiBold = new(SystemFonts.MessageFontFamily, FontStyles.Normal, FontWeights.Bold, FontStretches.Normal);
    private static readonly Typeface Mono = new(new FontFamily("Cascadia Mono, Consolas, Courier New"), FontStyles.Normal, FontWeights.Normal, FontStretches.Normal);

    public Renderer(Dictionary<string, BitmapSource> images) => _images = images;

    public BitmapSource? Image(string key) => _images.TryGetValue(key, out var b) ? b : null;

    /// <summary>The images alone, flattened, for blurring, magnifying and finding lines of text.</summary>
    public (Pixels Pixels, Rect Rect) Base(Document doc)
    {
        var key = string.Join("|", doc.Layers.Select(l => l.Image + l.Rect));
        if (_base is not null && key == _baseKey) return (_base, _baseRect);
        var rect = doc.Canvas;
        var dv = new DrawingVisual();
        using (var dc = dv.RenderOpen())
        {
            dc.PushTransform(new TranslateTransform(-rect.X, -rect.Y));
            foreach (var l in doc.Layers) if (Image(l.Image) is { } img) dc.DrawImage(img, l.Rect);
            dc.Pop();
        }
        _base = Pixels.From(Pixels.Render(dv, (int)Math.Ceiling(rect.Width), (int)Math.Ceiling(rect.Height)));
        _baseRect = rect;
        _baseKey = key;
        _redactCache.Clear();
        return (_base, _baseRect);
    }

    public void Draw(DrawingContext dc, Document doc, double pixelsPerDip = 1)
    {
        foreach (var l in doc.Layers)
            if (Image(l.Image) is { } img) dc.DrawImage(img, l.Rect);

        foreach (var s in doc.Marks.Where(m => m is not BoxShape { Kind: BoxKind.Spotlight }))
            DrawShape(dc, doc, s, pixelsPerDip);

        var spots = doc.Marks.OfType<BoxShape>().Where(b => b.Kind == BoxKind.Spotlight).ToList();
        if (spots.Count > 0)
        {
            Geometry holes = Geometry.Empty;
            foreach (var s in spots)
            {
                Geometry g = s.Variant == 1 ? new EllipseGeometry(s.Rect) : new RectangleGeometry(s.Rect, 6, 6);
                holes = new CombinedGeometry(GeometryCombineMode.Union, holes, g);
            }
            var canvas = doc.Canvas;
            canvas.Inflate(2, 2);
            dc.DrawGeometry(new SolidColorBrush(Color.FromArgb(140, 0, 0, 0)), null,
                new CombinedGeometry(GeometryCombineMode.Exclude, new RectangleGeometry(canvas), holes));
        }
    }

    public void DrawShape(DrawingContext dc, Document doc, Shape s, double ppd)
    {
        var c = s.Color;
        var brush = new SolidColorBrush(c);
        switch (s)
        {
            case LineShape l when l.Arrow: Arrow(dc, l, brush); break;
            case LineShape l:
                dc.DrawLine(new Pen(brush, l.Width) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round }, l.A, l.B);
                break;
            case PenShape p when p.Points.Count > 1:
                var geo = new StreamGeometry();
                using (var ctx = geo.Open())
                {
                    ctx.BeginFigure(p.Points[0], false, false);
                    ctx.PolyLineTo(p.Points.Skip(1).ToList(), true, true);
                }
                dc.DrawGeometry(null, new Pen(brush, p.Width) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round, LineJoin = PenLineJoin.Round }, geo);
                break;
            case BoxShape b: Box(dc, doc, b, brush); break;
            case TextShape t: Text(dc, t, ppd); break;
            case CounterShape n: Counter(dc, n, ppd); break;
        }
    }

    private void Box(DrawingContext dc, Document doc, BoxShape b, Brush brush)
    {
        var r = b.Rect;
        if (r.Width < 1 || r.Height < 1) return;
        switch (b.Kind)
        {
            case BoxKind.Rectangle:
                if (b.Variant == 1) dc.DrawRoundedRectangle(brush, null, r, 3, 3);
                else { var h = b.Width / 2; dc.DrawRoundedRectangle(null, new Pen(brush, b.Width), new Rect(r.X + h, r.Y + h, Math.Max(0, r.Width - b.Width), Math.Max(0, r.Height - b.Width)), 3, 3); }
                break;
            case BoxKind.Ellipse:
                if (b.Variant == 1) dc.DrawEllipse(brush, null, new Point(r.X + r.Width / 2, r.Y + r.Height / 2), r.Width / 2, r.Height / 2);
                else dc.DrawEllipse(null, new Pen(brush, b.Width), new Point(r.X + r.Width / 2, r.Y + r.Height / 2), Math.Max(0, r.Width / 2 - b.Width / 2), Math.Max(0, r.Height / 2 - b.Width / 2));
                break;
            case BoxKind.Highlight:
                // A marker pen: flat colour at 40%, like a highlighter in a book.
                dc.DrawRectangle(new SolidColorBrush(Color.FromArgb(102, b.Color.R, b.Color.G, b.Color.B)), null, r);
                break;
            case BoxKind.Redact:
                if (Redacted(doc, b) is { } img) dc.DrawImage(img, r);
                break;
            case BoxKind.Magnify:
                Magnify(dc, doc, b, brush);
                break;
        }
    }

    private BitmapSource? Redacted(Document doc, BoxShape b)
    {
        var (px, rect) = Base(doc);
        var area = new Int32Rect((int)(b.Rect.X - rect.X), (int)(b.Rect.Y - rect.Y), (int)Math.Ceiling(b.Rect.Width), (int)Math.Ceiling(b.Rect.Height));
        var key = $"{area.X},{area.Y},{area.Width},{area.Height},{b.Variant},{b.Width}";
        if (_redactCache.TryGetValue(key, out var hit)) return hit;
        if (area.Width < 1 || area.Height < 1) return null;
        var crop = px.Crop(area);
        // The strength follows the height of the area, which follows the size of the text in it. A fixed strength
        // that hides small print leaves large text, or any text on a high-resolution screen, easy to read.
        var half = Math.Min(area.Height / 2.0, 48);
        var result = b.Variant switch
        {
            1 => Effects.Pixelate(crop, (int)Math.Ceiling(Math.Max(Math.Max(8, b.Width * 3), half))),
            2 => Effects.Cover(crop),
            _ => Effects.Blur(crop, (int)Math.Ceiling(Math.Max(Math.Max(6, b.Width * 2.5), half))),
        };
        var bmp = result.ToBitmap();
        _redactCache[key] = bmp;
        return bmp;
    }

    private void Magnify(DrawingContext dc, Document doc, BoxShape b, Brush ring)
    {
        var (px, rect) = Base(doc);
        var r = b.Rect;
        var centre = new Point(r.X + r.Width / 2, r.Y + r.Height / 2);
        var circle = new EllipseGeometry(centre, r.Width / 2, r.Height / 2);
        dc.PushClip(circle);
        dc.PushTransform(new ScaleTransform(2, 2, centre.X, centre.Y));
        dc.DrawImage(_baseBitmap ??= px.ToBitmap(), rect);
        dc.Pop();
        dc.Pop();
        dc.DrawGeometry(null, new Pen(ring, Math.Max(2, b.Width)), circle);
    }

    private BitmapSource? _baseBitmapCache;
    private string _baseBitmapKey = "";
    private BitmapSource? _baseBitmap
    {
        get => _baseBitmapKey == _baseKey ? _baseBitmapCache : null;
        set { _baseBitmapCache = value; _baseBitmapKey = _baseKey; }
    }

    private static void Arrow(DrawingContext dc, LineShape l, Brush brush)
    {
        var w = Math.Max(1, l.Width);
        var head = Math.Max(10, w * 3.2);
        var curved = l.Variant == 1;
        var dir = curved ? l.B - l.Quad(0.92) : l.B - l.A;
        if (dir.Length < 0.5) return;
        dir.Normalize();
        var pen = new Pen(brush, w) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Flat, LineJoin = PenLineJoin.Round };
        var tip = l.B;
        var neck = tip - dir * head * 0.8;

        if (l.Variant == 3)
        {
            // Tapered: a wedge from a fine tail to a thick base under the head.
            var n = new Vector(-dir.Y, dir.X);
            var tail = l.A;
            var g = new StreamGeometry();
            using (var ctx = g.Open())
            {
                ctx.BeginFigure(tail + n * 0.5, true, true);
                ctx.LineTo(neck + n * w * 0.9, true, true);
                ctx.LineTo(neck - n * w * 0.9, true, true);
                ctx.LineTo(tail - n * 0.5, true, true);
            }
            dc.DrawGeometry(brush, null, g);
        }
        else if (curved)
        {
            var g = new StreamGeometry();
            using (var ctx = g.Open())
            {
                ctx.BeginFigure(l.A, false, false);
                // Stop the curve where the head starts, so the line doesn't poke through the tip.
                var c = l.Control;
                var end = neck;
                ctx.QuadraticBezierTo(c, end, true, true);
            }
            dc.DrawGeometry(null, pen, g);
        }
        else
        {
            var start = l.A;
            if (l.Variant == 2) start = l.A + dir * head * 0.8;
            dc.DrawLine(pen, start, neck);
        }
        Head(dc, brush, tip, dir, head);
        if (l.Variant == 2) Head(dc, brush, l.A, -dir, head);
    }

    private static void Head(DrawingContext dc, Brush brush, Point tip, Vector dir, double size)
    {
        var n = new Vector(-dir.Y, dir.X);
        var back = tip - dir * size;
        var g = new StreamGeometry();
        using (var ctx = g.Open())
        {
            ctx.BeginFigure(tip, true, true);
            ctx.LineTo(back + n * size * 0.55, true, true);
            ctx.LineTo(tip - dir * size * 0.72, true, true);
            ctx.LineTo(back - n * size * 0.55, true, true);
        }
        g.Freeze();
        dc.DrawGeometry(brush, new Pen(brush, 1) { LineJoin = PenLineJoin.Round }, g);
    }

    public static Color Contrast(Color c) =>
        0.2126 * c.R + 0.7152 * c.G + 0.0722 * c.B > 150 ? Color.FromRgb(0x11, 0x11, 0x11) : Colors.White;

    public FormattedText Format(TextShape t, double ppd, Brush brush)
    {
        var face = t.Variant switch { 5 => Mono, 6 => UiBold, _ => Ui };
        var size = t.Variant == 6 ? t.Size * 1.6 : t.Size;
        var text = string.IsNullOrEmpty(t.Text) ? " " : t.Text;
        return new FormattedText(text, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, face, size, brush, ppd);
    }

    public static Thickness TextPadding(TextShape t) => t.Variant switch
    {
        2 or 3 or 5 => new Thickness(t.Size * 0.45, t.Size * 0.25, t.Size * 0.45, t.Size * 0.25),
        4 => new Thickness(t.Size * 0.7, t.Size * 0.25, t.Size * 0.7, t.Size * 0.25),
        _ => new Thickness(0),
    };

    private void Text(DrawingContext dc, TextShape t, double ppd)
    {
        var c = t.Color;
        var fg = t.Variant switch
        {
            2 or 4 => Contrast(c),
            5 => Color.FromRgb(0xF2, 0xF2, 0xF2),
            _ => c,
        };
        var ft = Format(t, ppd, new SolidColorBrush(fg));
        var pad = TextPadding(t);
        var box = new Rect(t.At, new Size(ft.WidthIncludingTrailingWhitespace + pad.Left + pad.Right, ft.Height + pad.Top + pad.Bottom));
        t.Measured = box.Size;
        var origin = new Point(t.At.X + pad.Left, t.At.Y + pad.Top);
        switch (t.Variant)
        {
            case 1 or 6:
                var geo = ft.BuildGeometry(origin);
                var halo = Contrast(c) == Colors.White ? Colors.White : Color.FromRgb(0x11, 0x11, 0x11);
                halo = Contrast(c) == Colors.White ? Colors.White : Color.FromRgb(0x11, 0x11, 0x11);
                dc.DrawGeometry(null, new Pen(new SolidColorBrush(halo), Math.Max(2, t.Size / 6)) { LineJoin = PenLineJoin.Round }, geo);
                dc.DrawGeometry(new SolidColorBrush(c), null, geo);
                return;
            case 2: dc.DrawRoundedRectangle(new SolidColorBrush(c), null, box, 4, 4); break;
            case 3: dc.DrawRoundedRectangle(Brushes.White, new Pen(new SolidColorBrush(c), 2), box, 4, 4); break;
            case 4: dc.DrawRoundedRectangle(new SolidColorBrush(c), null, box, box.Height / 2, box.Height / 2); break;
            case 5: dc.DrawRoundedRectangle(new SolidColorBrush(Color.FromRgb(0x11, 0x11, 0x11)), null, box, 4, 4); break;
        }
        dc.DrawText(ft, origin);
    }

    private static void Counter(DrawingContext dc, CounterShape n, double ppd)
    {
        var r = n.Radius;
        dc.DrawEllipse(new SolidColorBrush(n.Color), new Pen(Brushes.White, Math.Max(1.5, r / 8)), n.Centre, r, r);
        var ft = new FormattedText(n.Number.ToString(), CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, UiBold, r * 1.05,
            new SolidColorBrush(Contrast(n.Color)), ppd);
        dc.DrawText(ft, new Point(n.Centre.X - ft.Width / 2, n.Centre.Y - ft.Height / 2));
    }

    // Export

    /// <summary>The finished picture at full resolution: images, marks, crop and backdrop.</summary>
    public BitmapSource Export(Document doc)
    {
        var output = doc.Output;
        var dv = new DrawingVisual();
        using (var dc = dv.RenderOpen())
        {
            dc.PushClip(new RectangleGeometry(new Rect(0, 0, output.Width, output.Height)));
            dc.PushTransform(new TranslateTransform(-output.X, -output.Y));
            Draw(dc, doc);
            dc.Pop();
            dc.Pop();
        }
        var flat = Pixels.Render(dv, (int)output.Width, (int)output.Height);
        return doc.Backdrop.On ? Frame(flat, doc.Backdrop) : flat;
    }

    /// <summary>Wraps a picture in padding, rounded corners, an optional shadow and a background.</summary>
    public static BitmapSource Frame(BitmapSource img, Backdrop b)
    {
        var pad = b.Padding;
        double w = img.PixelWidth + pad * 2, h = img.PixelHeight + pad * 2;
        var offset = new Vector(pad, pad);

        // Aspect presets grow the frame to the ratio; the picture stays centred (or balanced).
        var ratio = b.Aspect switch { "16:9" => 16.0 / 9, "4:3" => 4.0 / 3, "1:1" => 1.0, "9:16" => 9.0 / 16, _ => 0 };
        if (ratio > 0)
        {
            if (w / h < ratio) { var nw = h * ratio; offset.X += (nw - w) / 2; w = nw; }
            else { var nh = w / ratio; offset.Y += (nh - h) / 2; h = nh; }
        }
        if (b.AutoBalance) offset = Balance(img, offset, w, h);

        var root = new System.Windows.Controls.Canvas { Width = w, Height = h };
        switch (b.Fill)
        {
            case "Colour": root.Background = new SolidColorBrush((Color)ColorConverter.ConvertFromString(b.Colour)); break;
            case "Gradient" when Gradients.Find(b.Gradient) is { } g:
                root.Background = new ImageBrush(Gradients.Render(g, (int)Math.Round(w), (int)Math.Round(h), b.Grain)) { Stretch = Stretch.Fill }; break;
            case "Image" when b.ImagePath is { } path && System.IO.File.Exists(path):
                root.Background = new ImageBrush(new BitmapImage(new Uri(path))) { Stretch = Stretch.UniformToFill }; break;
        }
        var border = new System.Windows.Controls.Border
        {
            Width = img.PixelWidth, Height = img.PixelHeight, CornerRadius = new CornerRadius(b.Radius),
            Background = new ImageBrush(img) { Stretch = Stretch.Fill },
        };
        if (b.Shadow) border.Effect = new DropShadowEffect { BlurRadius = 40, ShadowDepth = 12, Direction = 270, Opacity = 0.3 };
        System.Windows.Controls.Canvas.SetLeft(border, Math.Round(offset.X));
        System.Windows.Controls.Canvas.SetTop(border, Math.Round(offset.Y));
        root.Children.Add(border);
        root.Measure(new Size(w, h));
        root.Arrange(new Rect(0, 0, w, h));
        root.UpdateLayout();
        return Pixels.Render(root, (int)Math.Round(w), (int)Math.Round(h));
    }

    /// <summary>
    /// Screenshots usually have their weight on one side (a sidebar, a toolbar). Nudges the picture a little away
    /// from its heavier side so the space around it looks even. Never more than a third of the spare room.
    /// </summary>
    private static Vector Balance(BitmapSource img, Vector offset, double w, double h)
    {
        var px = Pixels.From(img);
        double left = 0, right = 0, top = 0, bottom = 0;
        for (var y = 0; y < px.Height; y += 4)
        for (var x = 0; x < px.Width; x += 4)
        {
            var c = px.ColorAt(x, y);
            var ink = 255 - (0.2126 * c.R + 0.7152 * c.G + 0.0722 * c.B);
            if (x < px.Width / 2) left += ink; else right += ink;
            if (y < px.Height / 2) top += ink; else bottom += ink;
        }
        var spareX = w - img.PixelWidth;
        var spareY = h - img.PixelHeight;
        var bx = Math.Clamp((left - right) / Math.Max(1, left + right), -1, 1);
        var by = Math.Clamp((top - bottom) / Math.Max(1, top + bottom), -1, 1);
        return new Vector(Math.Clamp(offset.X + bx * spareX / 6, 0, spareX), Math.Clamp(offset.Y + by * spareY / 6, 0, spareY));
    }
}

/// <summary>Pixel effects for hiding things.</summary>
public static class Effects
{
    /// <summary>One flat colour, so nothing of what was there is left. It takes its shade from the area, a little darker, to sit quietly in the picture.</summary>
    public static Pixels Cover(Pixels src)
    {
        long b = 0, g = 0, r = 0;
        for (var i = 0; i < src.Data.Length; i += 4) { b += src.Data[i]; g += src.Data[i + 1]; r += src.Data[i + 2]; }
        var n = src.Data.Length / 4;
        // Darker on light areas, lighter on dark ones, so it always shows that something was covered.
        var light = (r * 2 + g * 5 + b) / (8 * n) > 110;
        byte Shade(long sum) { var v = sum / (double)n; return (byte)Math.Clamp(light ? v * 0.62 : v * 0.6 + 95, 0, 255); }
        byte cb = Shade(b), cg = Shade(g), cr = Shade(r);
        var d = new Pixels(src.Width, src.Height);
        for (var i = 0; i < d.Data.Length; i += 4) { d.Data[i] = cb; d.Data[i + 1] = cg; d.Data[i + 2] = cr; d.Data[i + 3] = 255; }
        return d;
    }

    /// <summary>Three passes of a box blur, which looks like a Gaussian and is quick.</summary>
    public static Pixels Blur(Pixels src, int radius)
    {
        var a = new Pixels(src.Width, src.Height, (byte[])src.Data.Clone());
        var b = new Pixels(src.Width, src.Height);
        for (var pass = 0; pass < 3; pass++)
        {
            BoxH(a, b, radius);
            BoxV(b, a, radius);
        }
        return a;
    }

    private static void BoxH(Pixels s, Pixels d, int r)
    {
        int w = s.Width, h = s.Height;
        for (var y = 0; y < h; y++)
        {
            int sb = 0, sg = 0, sr = 0, sa = 0, n = 0;
            for (var x = -r; x <= r; x++) { if (x < 0 || x >= w) continue; var i = (y * w + x) * 4; sb += s.Data[i]; sg += s.Data[i + 1]; sr += s.Data[i + 2]; sa += s.Data[i + 3]; n++; }
            for (var x = 0; x < w; x++)
            {
                var o = (y * w + x) * 4;
                d.Data[o] = (byte)(sb / n); d.Data[o + 1] = (byte)(sg / n); d.Data[o + 2] = (byte)(sr / n); d.Data[o + 3] = (byte)(sa / n);
                var x0 = x - r; var x1 = x + r + 1;
                if (x0 >= 0) { var i = (y * w + x0) * 4; sb -= s.Data[i]; sg -= s.Data[i + 1]; sr -= s.Data[i + 2]; sa -= s.Data[i + 3]; n--; }
                if (x1 < w) { var i = (y * w + x1) * 4; sb += s.Data[i]; sg += s.Data[i + 1]; sr += s.Data[i + 2]; sa += s.Data[i + 3]; n++; }
            }
        }
    }

    private static void BoxV(Pixels s, Pixels d, int r)
    {
        int w = s.Width, h = s.Height;
        for (var x = 0; x < w; x++)
        {
            int sb = 0, sg = 0, sr = 0, sa = 0, n = 0;
            for (var y = -r; y <= r; y++) { if (y < 0 || y >= h) continue; var i = (y * w + x) * 4; sb += s.Data[i]; sg += s.Data[i + 1]; sr += s.Data[i + 2]; sa += s.Data[i + 3]; n++; }
            for (var y = 0; y < h; y++)
            {
                var o = (y * w + x) * 4;
                d.Data[o] = (byte)(sb / n); d.Data[o + 1] = (byte)(sg / n); d.Data[o + 2] = (byte)(sr / n); d.Data[o + 3] = (byte)(sa / n);
                var y0 = y - r; var y1 = y + r + 1;
                if (y0 >= 0) { var i = (y0 * w + x) * 4; sb -= s.Data[i]; sg -= s.Data[i + 1]; sr -= s.Data[i + 2]; sa -= s.Data[i + 3]; n--; }
                if (y1 < h) { var i = (y1 * w + x) * 4; sb += s.Data[i]; sg += s.Data[i + 1]; sr += s.Data[i + 2]; sa += s.Data[i + 3]; n++; }
            }
        }
    }

    /// <summary>
    /// Big square blocks, each the average of its pixels plus a little random noise, so the original can't be
    /// worked back out from the blocks.
    /// </summary>
    public static Pixels Pixelate(Pixels src, int block)
    {
        var d = new Pixels(src.Width, src.Height);
        var rnd = new Random();
        for (var by = 0; by < src.Height; by += block)
        for (var bx = 0; bx < src.Width; bx += block)
        {
            long b = 0, g = 0, r = 0; var n = 0;
            for (var y = by; y < Math.Min(by + block, src.Height); y++)
            for (var x = bx; x < Math.Min(bx + block, src.Width); x++)
            {
                var i = (y * src.Width + x) * 4; b += src.Data[i]; g += src.Data[i + 1]; r += src.Data[i + 2]; n++;
            }
            var noise = rnd.Next(-18, 19);
            var cb = (byte)Math.Clamp(b / n + noise, 0, 255);
            var cg = (byte)Math.Clamp(g / n + noise, 0, 255);
            var cr = (byte)Math.Clamp(r / n + noise, 0, 255);
            for (var y = by; y < Math.Min(by + block, src.Height); y++)
            for (var x = bx; x < Math.Min(bx + block, src.Width); x++)
            {
                var i = (y * src.Width + x) * 4; d.Data[i] = cb; d.Data[i + 1] = cg; d.Data[i + 2] = cr; d.Data[i + 3] = 255;
            }
        }
        return d;
    }

    /// <summary>
    /// For the highlighter: finds the line of text at <paramref name="y"/> between x1 and x2, so the marker
    /// snaps to the height of the text rather than wherever the pointer went.
    /// </summary>
    public static (double Top, double Bottom)? TextLine(Pixels px, int x1, int x2, int y)
    {
        x1 = Math.Clamp(x1, 0, px.Width - 1); x2 = Math.Clamp(x2, 0, px.Width - 1);
        if (x2 < x1) (x1, x2) = (x2, x1);
        if (x2 - x1 < 4 || y < 0 || y >= px.Height) return null;
        // The background is the most common colour along the row edges; text is anything far from it.
        var bg = px.ColorAt(x1, Math.Max(0, y - 30));
        bool HasInk(int row)
        {
            if (row < 0 || row >= px.Height) return false;
            var count = 0;
            for (var x = x1; x <= x2; x++)
            {
                var c = px.ColorAt(x, row);
                if (Math.Abs(c.R - bg.R) + Math.Abs(c.G - bg.G) + Math.Abs(c.B - bg.B) > 90) count++;
            }
            return count > Math.Max(1, (x2 - x1) / 60);
        }
        int top = y, bottom = y;
        var limit = 80;
        if (!HasInk(y))
        {
            // Pointer between letters' rows: look a few pixels up and down for the nearest line.
            for (var d = 1; d < 12; d++)
            {
                if (HasInk(y - d)) { top = bottom = y - d; break; }
                if (HasInk(y + d)) { top = bottom = y + d; break; }
                if (d == 11) return null;
            }
        }
        var gap = 0;
        while (top > 0 && y - top < limit) { if (HasInk(top - 1)) { gap = 0; top--; } else if (++gap <= 1) top--; else break; }
        gap = 0;
        while (bottom < px.Height - 1 && bottom - y < limit) { if (HasInk(bottom + 1)) { gap = 0; bottom++; } else if (++gap <= 1) bottom++; else break; }
        var pad = Math.Max(2, (bottom - top) * 0.18);
        return (top - pad, bottom + 1 + pad);
    }
}
