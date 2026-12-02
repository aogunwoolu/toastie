using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Toastie;

/// <summary>A gradient background for screenshots and recordings. Content only: never used in Toastie's own windows.</summary>
public sealed record Gradient(string Id, string Name, string[] Colours, double Angle);

/// <summary>
/// Gradient backgrounds for the editor's and Studio's frames. Each is two or three colours that sit well together,
/// with a soft light from one corner and a fine grain, so they look printed rather than flat and don't band when a
/// video or GIF is compressed. There's deliberately no purple-to-blue: it's the gradient every generated page uses.
/// </summary>
public static class Gradients
{
    public static readonly Gradient[] All =
    {
        new("dusk", "Dusk", new[] { "#D9825B", "#5B3A52", "#16213A" }, 135),
        new("sea-glass", "Sea glass", new[] { "#A9D8C4", "#2F7F7A", "#0E3B47" }, 135),
        new("ember", "Ember", new[] { "#F2A65A", "#A8381F", "#24100F" }, 150),
        new("moss", "Moss", new[] { "#B7C98A", "#3E6B45", "#16281D" }, 120),
        new("sand", "Sand", new[] { "#F3E7D6", "#E2C7A3", "#C79B76" }, 135),
        new("peach", "Peach", new[] { "#FBE3D3", "#F2B49B", "#D9777A" }, 145),
        new("slate", "Slate", new[] { "#9BAFC0", "#425567", "#1C2530" }, 125),
        new("citrus", "Citrus", new[] { "#F7D46B", "#F29A4E", "#D9573B" }, 140),
        new("graphite", "Graphite", new[] { "#5C5C5C", "#2A2A2A", "#0B0B0B" }, 135),
    };

    /// <summary>The presets, then the gradients you made.</summary>
    public static IEnumerable<Gradient> Everything => All.Concat(Custom);

    public static IReadOnlyList<Gradient> Custom => Application.Current is App app ? app.Settings.CustomGradients : Array.Empty<Gradient>();

    public static Gradient? Find(string? id) => All.FirstOrDefault(g => g.Id == id) ?? Custom.FirstOrDefault(g => g.Id == id);

    private static Color C(string hex) => (Color)ColorConverter.ConvertFromString(hex);

    private static LinearGradientBrush Linear(Gradient g)
    {
        // Angles work as in CSS: 0 runs upwards, 90 to the right, 135 from top left to bottom right.
        var rad = g.Angle * Math.PI / 180;
        var dx = Math.Sin(rad) / 2;
        var dy = -Math.Cos(rad) / 2;
        var brush = new LinearGradientBrush { StartPoint = new Point(0.5 - dx, 0.5 - dy), EndPoint = new Point(0.5 + dx, 0.5 + dy) };
        for (var i = 0; i < g.Colours.Length; i++)
            brush.GradientStops.Add(new GradientStop(C(g.Colours[i]), g.Colours.Length == 1 ? 0 : i / (double)(g.Colours.Length - 1)));
        brush.Freeze();
        return brush;
    }

    /// <summary>A small brush for swatches.</summary>
    public static Brush Swatch(Gradient g) => Linear(g);

    private static readonly Dictionary<(string, int, int), BitmapSource> Cache = new();

    private static string Key(Gradient g, bool grain) => $"{string.Join(",", g.Colours)}|{g.Angle}|{grain}";

    /// <summary>The background at a given size, with its light and grain. Cached, as it's reused for every video frame.</summary>
    public static BitmapSource Render(Gradient g, int width, int height, bool grain = true)
    {
        width = Math.Max(1, width);
        height = Math.Max(1, height);
        lock (Cache)
        {
            if (Cache.TryGetValue((Key(g, grain), width, height), out var hit)) return hit;
            if (Cache.Count > 12) Cache.Clear();
        }

        // Drawn by hand rather than with WPF, so it works on Studio's export thread too.
        var stops = g.Colours.Select(C).ToArray();
        var rad = g.Angle * Math.PI / 180;
        double ux = Math.Sin(rad), uy = -Math.Cos(rad);
        // Project the corners onto the direction to find where the gradient starts and ends.
        var proj = new[] { 0.0, width * ux, height * uy, width * ux + height * uy };
        double min = proj.Min(), span = Math.Max(1, proj.Max() - proj.Min());
        var diag = Math.Sqrt(width * (double)width + height * (double)height);
        var px = new Pixels(width, height);
        var rnd = new Random(width * 31 + height);
        for (var y = 0; y < height; y++)
        for (var x = 0; x < width; x++)
        {
            var t = (x * ux + y * uy - min) / span * (stops.Length - 1);
            var k = Math.Clamp((int)t, 0, stops.Length - 2);
            var f = Math.Clamp(t - k, 0, 1);
            f = f * f * (3 - 2 * f); // eased, so the stops blend without visible seams
            double r = stops[k].R + (stops[k + 1].R - stops[k].R) * f;
            double gg = stops[k].G + (stops[k + 1].G - stops[k].G) * f;
            double b = stops[k].B + (stops[k + 1].B - stops[k].B) * f;

            // Soft light from the top left, a little shade bottom right.
            var dl = Math.Sqrt(Math.Pow(x - width * 0.15, 2) + Math.Pow(y - height * 0.1, 2)) / (diag * 0.9);
            var light = Math.Max(0, 1 - dl) * 0.22;
            var ds = Math.Sqrt(Math.Pow(x - width * 0.95, 2) + Math.Pow(y - height * 1.0, 2)) / (diag * 0.8);
            var shade = Math.Max(0, 1 - ds) * 0.18;
            r = r + (255 - r) * light - r * shade;
            gg = gg + (255 - gg) * light - gg * shade;
            b = b + (255 - b) * light - b * shade;

            // Fine grain: a fixed pattern (the same every frame) that also hides banding.
            var n = grain ? rnd.Next(-5, 6) : 0;
            var i = (y * width + x) * 4;
            px.Data[i] = (byte)Math.Clamp(b + n, 0, 255);
            px.Data[i + 1] = (byte)Math.Clamp(gg + n, 0, 255);
            px.Data[i + 2] = (byte)Math.Clamp(r + n, 0, 255);
            px.Data[i + 3] = 255;
        }        var bmp = px.ToBitmap();
        lock (Cache) Cache[(Key(g, grain), width, height)] = bmp;
        return bmp;
    }
}
