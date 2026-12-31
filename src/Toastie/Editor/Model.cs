using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Windows;
using System.Windows.Media;

namespace Toastie.Editor;

public enum Tool { Select, Arrow, Rectangle, Ellipse, Line, Pen, Text, Highlight, Redact, Counter, Magnify, Spotlight, Crop }

/// <summary>
/// An annotation. Everything is kept as an object, never burned into the pixels, so it can be moved or changed
/// later, including after the project is saved and opened again.
/// </summary>
[JsonPolymorphic(TypeDiscriminatorPropertyName = "type")]
[JsonDerivedType(typeof(LineShape), "line")]
[JsonDerivedType(typeof(BoxShape), "box")]
[JsonDerivedType(typeof(PenShape), "pen")]
[JsonDerivedType(typeof(TextShape), "text")]
[JsonDerivedType(typeof(CounterShape), "counter")]
[JsonDerivedType(typeof(ImageLayer), "image")]
public abstract class Shape
{
    public string Colour { get; set; } = "#E5372B";
    public double Width { get; set; } = 4;
    public int Variant { get; set; }

    [JsonIgnore] public Color Color => (Color)ColorConverter.ConvertFromString(Colour);
    [JsonIgnore] public abstract Rect Bounds { get; }
    public abstract void Offset(Vector v);
    public virtual bool Hit(Point p, double tolerance) { var b = Bounds; b.Inflate(tolerance, tolerance); return b.Contains(p); }
    public Shape Clone() => JsonSerializer.Deserialize<Shape>(JsonSerializer.Serialize(this, Document.JsonOptions), Document.JsonOptions)!;
}

/// <summary>Arrows and lines. Variant for arrows: 0 straight, 1 curved, 2 both ends, 3 tapered.</summary>
public sealed class LineShape : Shape
{
    public bool Arrow { get; set; }
    public Point A { get; set; }
    public Point B { get; set; }
    /// <summary>Bend point for curved arrows, as an offset from the middle of A and B.</summary>
    public Vector Bend { get; set; }

    [JsonIgnore] public Point Control => new Point((A.X + B.X) / 2, (A.Y + B.Y) / 2) + Bend;
    public override Rect Bounds { get { var r = new Rect(A, B); r.Union(Control); return r; } }
    public override void Offset(Vector v) { A += v; B += v; }

    public override bool Hit(Point p, double tol)
    {
        var steps = 24;
        var prev = A;
        for (var i = 1; i <= steps; i++)
        {
            var t = i / (double)steps;
            var q = Arrow && Variant == 1 ? Quad(t) : A + (B - A) * t;
            if (DistanceToSegment(p, prev, q) <= tol + Width / 2) return true;
            prev = q;
        }
        return false;
    }

    public Point Quad(double t)
    {
        var c = Control;
        var u = 1 - t;
        return new Point(u * u * A.X + 2 * u * t * c.X + t * t * B.X, u * u * A.Y + 2 * u * t * c.Y + t * t * B.Y);
    }

    public static double DistanceToSegment(Point p, Point a, Point b)
    {
        var ab = b - a;
        var len = ab.LengthSquared;
        if (len < 0.001) return (p - a).Length;
        var t = Math.Clamp(Vector.Multiply(p - a, ab) / len, 0, 1);
        return (p - (a + ab * t)).Length;
    }
}

public enum BoxKind { Rectangle, Ellipse, Highlight, Redact, Magnify, Spotlight }

/// <summary>
/// Anything that fills a rectangle. Rectangle variant 1 is filled. Redact variant 0 blurs, 1 pixelates, 2 covers.
/// Spotlight variant 0 is a rectangle, 1 an ellipse. Magnify shows what's under it at twice the size.
/// </summary>
public sealed class BoxShape : Shape
{
    public BoxKind Kind { get; set; }
    public Rect Rect { get; set; }
    public override Rect Bounds => Rect;
    public override void Offset(Vector v) => Rect = Rect.Offset(Rect, v);

    public override bool Hit(Point p, double tol)
    {
        var outer = Rect; outer.Inflate(tol + Width / 2, tol + Width / 2);
        if (!outer.Contains(p)) return false;
        if (Kind is BoxKind.Highlight or BoxKind.Redact or BoxKind.Magnify or BoxKind.Spotlight || Variant == 1) return true;
        var inner = Rect; inner.Inflate(-(tol + Width / 2), -(tol + Width / 2));
        return inner.IsEmpty || !inner.Contains(p);
    }
}

public sealed class PenShape : Shape
{
    public List<Point> Points { get; set; } = new();
    public override Rect Bounds
    {
        get
        {
            if (Points.Count == 0) return Rect.Empty;
            var r = new Rect(Points[0], Points[0]);
            foreach (var p in Points) r.Union(p);
            return r;
        }
    }
    public override void Offset(Vector v) { for (var i = 0; i < Points.Count; i++) Points[i] += v; }
    public override bool Hit(Point p, double tol)
    {
        for (var i = 1; i < Points.Count; i++)
            if (LineShape.DistanceToSegment(p, Points[i - 1], Points[i]) <= tol + Width / 2) return true;
        return false;
    }

    /// <summary>Evens out a hand-drawn line: Chaikin's corner cutting, twice, after dropping points too close together.</summary>
    public void Smooth()
    {
        if (Points.Count < 3) return;
        var pts = new List<Point> { Points[0] };
        foreach (var p in Points.Skip(1)) if ((p - pts[^1]).Length >= 2) pts.Add(p);
        if ((Points[^1] - pts[^1]).Length > 0) pts.Add(Points[^1]);
        for (var pass = 0; pass < 2; pass++)
        {
            var next = new List<Point> { pts[0] };
            for (var i = 0; i < pts.Count - 1; i++)
            {
                var a = pts[i]; var b = pts[i + 1];
                next.Add(a + (b - a) * 0.25);
                next.Add(a + (b - a) * 0.75);
            }
            next.Add(pts[^1]);
            pts = next;
        }
        Points = pts;
    }
}

/// <summary>Text. Variants are the seven presets in <see cref="TextShape.Presets"/>.</summary>
public sealed class TextShape : Shape
{
    public static readonly string[] Presets = { "Plain", "Outlined", "Label", "Light label", "Rounded label", "Code", "Heading" };

    public Point At { get; set; }
    public string Text { get; set; } = "";
    public double Size { get; set; } = 20;
    [JsonIgnore] public Size Measured { get; set; }
    public override Rect Bounds => new(At, Measured.IsEmpty ? new Size(Size * 4, Size * 1.4) : Measured);
    public override void Offset(Vector v) => At += v;
}

/// <summary>Numbered step markers: 1, 2, 3 in order, for instructions.</summary>
public sealed class CounterShape : Shape
{
    public Point Centre { get; set; }
    public int Number { get; set; } = 1;
    [JsonIgnore] public double Radius => Math.Max(11, Width * 3.5);
    public override Rect Bounds => new(Centre.X - Radius, Centre.Y - Radius, Radius * 2, Radius * 2);
    public override void Offset(Vector v) => Centre += v;
}

/// <summary>An image on the canvas: the capture itself, or another one you dragged in.</summary>
public sealed class ImageLayer : Shape
{
    public string Image { get; set; } = "";
    public Rect Rect { get; set; }
    public bool Base { get; set; }
    public override Rect Bounds => Rect;
    public override void Offset(Vector v) { if (!Base) Rect = Rect.Offset(Rect, v); }
}

/// <summary>Padding, corners and a backdrop around the finished picture, for docs and posts.</summary>
public sealed class Backdrop
{
    public bool On { get; set; }
    /// <summary>"Transparent", "Colour", "Gradient", "Image".</summary>
    public string Fill { get; set; } = "Colour";
    public string Gradient { get; set; } = "dusk";
    public bool Grain { get; set; } = true;
    public string Colour { get; set; } = "#4C7BA8";
    public string? ImagePath { get; set; }
    public double Padding { get; set; } = 64;
    public double Radius { get; set; } = 8;
    public bool Shadow { get; set; }
    /// <summary>"Auto", "16:9", "4:3", "1:1", "9:16".</summary>
    public string Aspect { get; set; } = "Auto";
    /// <summary>Adds room on the side where the screenshot is visually lighter, so it sits balanced in the frame.</summary>
    public bool AutoBalance { get; set; } = true;
}

/// <summary>The whole editable capture. Saved as a .toastie project: this as JSON plus the images.</summary>
public sealed class Document
{
    public int Version { get; set; } = 1;
    public List<Shape> Shapes { get; set; } = new();
    public Rect? Crop { get; set; }
    public Backdrop Backdrop { get; set; } = new();

    public IEnumerable<ImageLayer> Layers => Shapes.OfType<ImageLayer>();
    public IEnumerable<Shape> Marks => Shapes.Where(s => s is not ImageLayer);

    /// <summary>The area covered by images: the canvas.</summary>
    public Rect Canvas
    {
        get
        {
            var r = Rect.Empty;
            foreach (var l in Layers) r.Union(l.Rect);
            return r.IsEmpty ? new Rect(0, 0, 1, 1) : r;
        }
    }

    /// <summary>The part that is exported: the canvas, cut down by the crop if there is one.</summary>
    public Rect Output
    {
        get
        {
            var c = Canvas;
            if (Crop is { } crop) { c.Intersect(crop); if (c.IsEmpty) c = Canvas; }
            return new Rect(Math.Round(c.X), Math.Round(c.Y), Math.Max(1, Math.Round(c.Width)), Math.Max(1, Math.Round(c.Height)));
        }
    }

    public int NextCounter() => Shapes.OfType<CounterShape>().Select(c => c.Number).DefaultIfEmpty(0).Max() + 1;

    public string ToJson() => JsonSerializer.Serialize(this, JsonOptions);
    public static Document FromJson(string json) => JsonSerializer.Deserialize<Document>(json, JsonOptions) ?? new Document();

    public static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = false,
        Converters = { new PointConverter(), new VectorConverter(), new RectConverter() },
    };
}

// WPF's geometry types written as short number arrays, so empty or infinite values can't break a project file.

internal sealed class PointConverter : JsonConverter<Point>
{
    public override Point Read(ref Utf8JsonReader r, Type t, JsonSerializerOptions o)
    {
        var a = JsonSerializer.Deserialize<double[]>(ref r) ?? new double[2];
        return new Point(a[0], a[1]);
    }
    public override void Write(Utf8JsonWriter w, Point v, JsonSerializerOptions o) => JsonSerializer.Serialize(w, new[] { Math.Round(v.X, 2), Math.Round(v.Y, 2) });
}

internal sealed class VectorConverter : JsonConverter<Vector>
{
    public override Vector Read(ref Utf8JsonReader r, Type t, JsonSerializerOptions o)
    {
        var a = JsonSerializer.Deserialize<double[]>(ref r) ?? new double[2];
        return new Vector(a[0], a[1]);
    }
    public override void Write(Utf8JsonWriter w, Vector v, JsonSerializerOptions o) => JsonSerializer.Serialize(w, new[] { Math.Round(v.X, 2), Math.Round(v.Y, 2) });
}

internal sealed class RectConverter : JsonConverter<Rect>
{
    public override Rect Read(ref Utf8JsonReader r, Type t, JsonSerializerOptions o)
    {
        var a = JsonSerializer.Deserialize<double[]>(ref r) ?? new double[4];
        return new Rect(a[0], a[1], Math.Max(0, a[2]), Math.Max(0, a[3]));
    }
    public override void Write(Utf8JsonWriter w, Rect v, JsonSerializerOptions o) =>
        JsonSerializer.Serialize(w, v.IsEmpty ? new double[4] : new[] { Math.Round(v.X, 2), Math.Round(v.Y, 2), Math.Round(v.Width, 2), Math.Round(v.Height, 2) });
}