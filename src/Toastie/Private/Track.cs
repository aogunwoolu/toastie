using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;

namespace Toastie.Private;

/// <summary>
/// Follows one private detail from frame to frame by what it looks like, not by reading it again. That's what covers it
/// while it's half off the edge, fading, being typed, or moving too fast to read.
/// </summary>
internal sealed class Track
{
    private const double Alike = 0.72;
    private readonly int _w, _h; // of the frame
    private readonly Patch _first;
    private Patch _latest;
    private (int X, int Y) _speed;
    public int Id { get; }
    public Detail Detail { get; }
    public Rect Area { get; private set; }
    public int Lost { get; private set; }
    public bool Over { get; private set; }
    public Dictionary<int, Rect> At { get; } = new();
    /// <summary>Other places it might have been in a frame.</summary>
    public List<(int Frame, Rect Area)> Also { get; } = new();
    /// <summary>Whether the last frame was a good enough match to be sure it's the same thing.</summary>
    public bool Sure { get; private set; } = true;
    /// <summary>The track this one took over from, if it's certain they were of the same thing.</summary>
    public Track? Before { get; init; }
    /// <summary>Where it began, and where it was when the next one took over.</summary>
    public Point Start { get; private set; }
    public Point End { get; private set; }
    public void HandOver() => End = Area.TopLeft;

    /// <summary>Keeps only some of its width, given as distances from its left edge.</summary>
    public void Narrow(List<(double From, double To)> parts)
    {
        var from = parts.Min(p => p.From);
        var to = parts.Max(p => p.To);
        Rect Cut(Rect r)
        {
            var left = Math.Clamp(r.Left + from, r.Left, r.Right);
            return new Rect(left, r.Top, Math.Clamp(r.Left + to, left, r.Right) - left, r.Height);
        }
        foreach (var k in At.Keys.ToList()) At[k] = Cut(At[k]);
        for (var i = 0; i < Also.Count; i++) Also[i] = (Also[i].Frame, Cut(Also[i].Area));
    }

    public Track(int id, Detail detail, byte[] frame, int w, int h)
    {
        Id = id; Detail = detail; _w = w; _h = h;
        var a = detail.Area;
        Area = new Rect(Math.Floor(a.X), Math.Floor(a.Y), Math.Ceiling(a.Width), Math.Ceiling(a.Height));
        Start = End = Area.TopLeft;
        _first = _latest = new Patch(frame, w, h, Area);
    }

    /// <summary>A piece of picture cut into cells, each compared on its own, so part of it can match when the rest is hidden.</summary>
    private sealed class Patch
    {
        public readonly int W, H, CellW, CellH, Step;
        public readonly int Cells;
        private readonly List<(int X, int Y, float[] Values)> _cells = new();

        public Patch(byte[] f, int w, int h, Rect r)
        {
            W = (int)r.Width; H = (int)r.Height;
            Step = Math.Max(1, H / 40);
            CellH = Math.Clamp(H / 3, 5, 200);
            CellW = Math.Clamp((int)(H * 0.7), 8, 300);
            for (var y = 0; y + CellH <= H; y += CellH)
            for (var x = 0; x + CellW <= W; x += CellW)
                if (Normal(f, w, h, (int)r.X + x, (int)r.Y + y, 5) is { } v) _cells.Add((x, y, v));
            Cells = _cells.Count;
        }

        /// <summary>A cell with its brightness and contrast taken out, or null if it's blank or off the edge.</summary>
        private float[]? Normal(byte[] f, int w, int h, int x, int y, double contrast)
        {
            if (x < 0 || y < 0 || x + CellW > w || y + CellH > h) return null;
            int nx = (CellW + Step - 1) / Step, ny = (CellH + Step - 1) / Step, n = nx * ny, k = 0;
            var v = new float[n];
            float sum = 0;
            for (var j = 0; j < CellH; j += Step) for (var i = 0; i < CellW; i += Step) sum += v[k++] = f[(y + j) * w + x + i];
            var mean = sum / n;
            float sq = 0;
            for (var i = 0; i < n; i++) { v[i] -= mean; sq += v[i] * v[i]; }
            if (sq / n < contrast * contrast) return null;
            var scale = 1 / MathF.Sqrt(sq);
            for (var i = 0; i < n; i++) v[i] *= scale;
            return v;
        }

        private static float Dot(float[] a, float[] b)
        {
            var n = System.Numerics.Vector<float>.Count;
            var sum = 0f;
            var i = 0;
            for (; i + n <= a.Length; i += n) sum += System.Numerics.Vector.Dot(new System.Numerics.Vector<float>(a, i), new System.Numerics.Vector<float>(b, i));
            for (; i < a.Length; i++) sum += a[i] * b[i];
            return sum;
        }

        /// <summary>How many cells match with the patch at (x, y), and how many could have been seen there.</summary>
        public (int Matched, int Seen) Compare(byte[] f, int w, int h, int x, int y)
        {
            int matched = 0, seen = 0, sampled = 0;
            // Look at a few cells spread along it first; if none of them match, the rest won't either.
            if (_cells.Count > 12)
            {
                var step = _cells.Count / 6;
                for (var i = step / 2; i < _cells.Count; i += step)
                {
                    var c = _cells[i];
                    if (x + c.X < 0 || y + c.Y < 0 || x + c.X + CellW > w || y + c.Y + CellH > h) continue;
                    sampled++;
                    if (Normal(f, w, h, x + c.X, y + c.Y, 1.4) is { } v && Dot(v, c.Values) > Alike) { sampled = -1; break; }
                }
                if (sampled >= 4) return (0, sampled);
            }
            foreach (var c in _cells)
            {
                int cx = x + c.X, cy = y + c.Y;
                if (cx < 0 || cy < 0 || cx + CellW > w || cy + CellH > h) continue;
                seen++;
                if (Normal(f, w, h, cx, cy, 1.4) is { } v && Dot(v, c.Values) > Alike) matched++;
            }
            return (matched, seen);
        }
    }

    /// <summary>Moves on to the next frame. <paramref name="changed"/> marks squares that differ from the frame before.</summary>
    public void Step(int frame, Func<byte[]> pixels, bool[]? changed, List<(int X, int Y)> moves)
    {
        if (Lost == 0 && (changed is null || !Touches(changed, Area))) { At[frame] = Area; return; }
        var f = pixels();
        int x = (int)Area.X, y = (int)Area.Y;
        double best = 0;
        var to = (X: x, Y: y);
        var full = false;
        var cells = 0;

        void Try(int tx, int ty)
        {
            foreach (var p in ReferenceEquals(_first, _latest) ? new[] { _latest } : new[] { _latest, _first })
            {
                if (p.Cells == 0) continue;
                var (m, seen) = p.Compare(f, _w, _h, tx, ty);
                if (m < Math.Min(2, p.Cells)) continue;
                // Prefer agreement among what can be seen, but not from one or two cells at the edge.
                var score = m / (double)Math.Max(seen, Math.Min(p.Cells, 4));
                if (score > best + 1e-9) { best = score; to = (tx, ty); full = seen == p.Cells; cells = m; }
            }
        }

        Try(x, y);
        if (best < 0.9) foreach (var (dx, dy) in moves) Try(x + dx, y + dy);
        if (best < 0.9 && _speed != (0, 0)) Try(x + _speed.X, y + _speed.Y);
        if (best is > 0.2 and < 0.9) { var c = to; for (var j = -2; j <= 2; j++) for (var i = -2; i <= 2; i++) Try(c.X + i, c.Y + j); }
        if (best < 0.5 && Lost < 3)
        {
            for (var j = -12; j <= 12; j += 2) for (var i = -12; i <= 12; i += 2) Try(x + i, y + j);
            if (best > 0) { var c = to; for (var j = -1; j <= 1; j++) for (var i = -1; i <= 1; i++) Try(c.X + i, c.Y + j); }
        }

        if (best >= 0.25)
        {
            var moved = new Rect(to.X, to.Y, Area.Width, Area.Height);
            // It was somewhere between the two. Close by, cover everything between; far apart, both ends and the points on the way.
            var near = Math.Abs(moved.X - Area.X) + Math.Abs(moved.Y - Area.Y) < Area.Height * 1.5;
            for (var k = 1; k <= Lost; k++)
            {
                var f2 = frame + (frame > _last ? -k : k);
                if (near) { Cover(f2, Rect.Union(Area, moved)); continue; }
                var part = k / (double)(Lost + 1);
                Also.Add((f2, moved));
                Also.Add((f2, new Rect(moved.X + (Area.X - moved.X) * part, moved.Y + (Area.Y - moved.Y) * part, moved.Width, moved.Height)));
            }
            Sure = best >= 0.8 && cells >= 6;
            _speed = (to.X - x, to.Y - y);
            Lost = 0;
            Area = moved;
            At[frame] = Area;
            if (full && best > 0.6) _latest = new Patch(f, _w, _h, Area);
            _last = frame;
            return;
        }

        // Nothing recognisable. If it was on its way off the edge there may be too little left to compare; let it go on.
        var gone = Lost == 0 && moves.Count > 0 ? Rect.Offset(Area, moves[0].X, moves[0].Y) : Area;
        var screen = new Rect(0, 0, _w, _h);
        var visible = Rect.Intersect(gone, screen);
        if (visible.IsEmpty || visible.Width < 2 || visible.Height < 2) { if (Lost == 0) Cover(frame, Area); Over = true; return; }
        if (visible.Height < Area.Height * 0.99 || visible.Width < Area.Width * 0.99)
        {
            if (Lost == 0) { Cover(frame, Area); Area = gone; }
            Cover(frame, Area);
        }
        else if (Lost < 4) { Cover(frame, Area); Also.Add((frame, gone)); }
        if (Lost == 0) _last = frame + (frame > _last ? -1 : 1);
        if (++Lost > 10) Over = true;
    }

    private int _last = -1;
    public void Begin(int frame) { At[frame] = Area; _last = frame; }

    private void Cover(int frame, Rect r) => At[frame] = At.TryGetValue(frame, out var had) ? Rect.Union(had, r) : r;

    /// <summary>It was read again here, so carry on from exactly there.</summary>
    public void Seen(int frame, Rect area, byte[] pixels)
    {
        area = new Rect(Math.Floor(area.X), Math.Floor(area.Y), Math.Ceiling(area.Width), Math.Ceiling(area.Height));
        // A shorter read of the same thing doesn't make it shorter, unless it has really moved on.
        var both = Rect.Union(area, Area);
        if (both.Width * both.Height < 1.5 * Math.Max(area.Width * area.Height, Detail.Area.Width * Detail.Area.Height)) area = both;
        Cover(frame, area);
        if (area != Area) { Area = area; _latest = new Patch(pixels, _w, _h, area); }
        Lost = 0;
        _last = frame;
    }

    private bool Touches(bool[] changed, Rect r)
    {
        const int T = Motion.Tile;
        int tw = (_w + T - 1) / T, th = (_h + T - 1) / T;
        int x0 = Math.Clamp((int)r.Left / T, 0, tw - 1), x1 = Math.Clamp((int)r.Right / T, 0, tw - 1), y0 = Math.Clamp((int)r.Top / T, 0, th - 1), y1 = Math.Clamp((int)r.Bottom / T, 0, th - 1);
        for (var y = y0; y <= y1; y++) for (var x = x0; x <= x1; x++) if (changed[y * tw + x]) return true;
        return false;
    }
}
