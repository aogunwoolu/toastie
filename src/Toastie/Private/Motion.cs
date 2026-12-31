using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Runtime.Intrinsics;
using System.Windows;

namespace Toastie.Private;

/// <summary>What changed between two frames, and how it moved. Frames are brightness only, one byte a pixel.</summary>
internal static class Motion
{
    public const int Tile = 16;

    /// <summary>Marks each 16-pixel square with a pixel that differs by more than video noise would explain.</summary>
    public static bool Changed(byte[] a, byte[] b, int w, int h, bool[] tiles, int threshold = 12)
    {
        int tw = (w + Tile - 1) / Tile, th = (h + Tile - 1) / Tile;
        var any = 0;
        System.Threading.Tasks.Parallel.For(0, th, ty =>
        {
            var limit = Vector128.Create((byte)threshold);
            for (var tx = 0; tx < tw; tx++)
            {
                int x0 = Math.Min(tx * Tile, Math.Max(0, w - Tile)), y1 = Math.Min(h, (ty + 1) * Tile);
                var most = Vector128<byte>.Zero;
                for (var y = ty * Tile; y < y1; y++)
                {
                    var p = Vector128.LoadUnsafe(ref a[y * w + x0]);
                    var q = Vector128.LoadUnsafe(ref b[y * w + x0]);
                    most = Vector128.Max(most, Vector128.Max(p, q) - Vector128.Min(p, q));
                }
                var changed = Vector128.GreaterThanAny(most, limit);
                tiles[ty * tw + tx] = changed;
                if (changed) System.Threading.Volatile.Write(ref any, 1);
            }
        });
        return any == 1;
    }

    public static int Difference(byte[] a, int ax, int ay, byte[] b, int bx, int by, int w, int limit)
    {
        var sum = 0;
        for (var y = 0; y < Tile; y++)
        {
            var p = Vector128.LoadUnsafe(ref a[(ay + y) * w + ax]);
            var q = Vector128.LoadUnsafe(ref b[(by + y) * w + bx]);
            var d = Vector128.Max(p, q) - Vector128.Min(p, q);
            var (lo, hi) = Vector128.Widen(d);
            sum += Vector128.Sum(lo) + Vector128.Sum(hi);
            if (sum > limit) return int.MaxValue;
        }
        return sum;
    }

    /// <summary>Whether a square has enough going on in it to be recognised somewhere else.</summary>
    private static bool Busy(byte[] l, int x, int y, int w)
    {
        int min = 255, max = 0;
        for (var j = 0; j < Tile; j++) for (var i = 0; i < Tile; i++) { var v = l[(y + j) * w + x + i]; if (v < min) min = v; if (v > max) max = v; }
        return max - min > 30;
    }

    private const int Same = Tile * Tile * 6; // a little noise is allowed

    /// <summary>The likeliest movements from one frame to the next, as (dx, dy), most agreed-on first.</summary>
    public static List<(int X, int Y)> Find(byte[] prev, byte[] cur, int w, int h, bool[] tiles, IEnumerable<(int X, int Y)> hints)
    {
        var tw = (w + Tile - 1) / Tile;
        var busy = new List<(int X, int Y)>();
        for (var i = 0; i < tiles.Length; i++)
        {
            int x = i % tw * Tile, y = i / tw * Tile;
            if (tiles[i] && x + Tile <= w && y + Tile <= h && Busy(cur, x, y, w)) busy.Add((x, y));
        }
        if (busy.Count == 0) return new();
        const int samples = 24;
        var step = Math.Max(1.0, busy.Count / (double)samples);
        var chosen = Enumerable.Range(0, Math.Min(samples, busy.Count)).Select(i => busy[(int)(i * step)]).ToList();
        var guesses = hints.Distinct().ToList();
        var votes = new System.Collections.Concurrent.ConcurrentDictionary<(int, int), int>();
        System.Threading.Tasks.Parallel.ForEach(chosen, t =>
        {
            var best = Same;
            (int X, int Y) at = (0, 0);
            void Try(int dx, int dy)
            {
                int sx = t.X - dx, sy = t.Y - dy;
                if (sx < 0 || sy < 0 || sx + Tile > w || sy + Tile > h) return;
                var d = Difference(cur, t.X, t.Y, prev, sx, sy, w, best);
                if (d < best) { best = d; at = (dx, dy); }
            }
            foreach (var g in guesses) for (var j = -2; j <= 2; j++) for (var i = -2; i <= 2; i++) Try(g.X + i, g.Y + j);
            if (best > Same / 3) for (var dy = -h; dy < h; dy++) Try(0, dy);
            if (best > Same / 3) for (var dx = -w; dx < w; dx++) Try(dx, 0);
            if (best > Same / 3) for (var dy = -40; dy <= 40; dy++) for (var dx = -40; dx <= 40; dx++) Try(dx, dy);
            if (best < Same) votes.AddOrUpdate(at, 1, (_, n) => n + 1);
        });
        var need = chosen.Count > 6 ? 2 : 1;
        return votes.Where(v => v.Key != (0, 0) && v.Value >= need).OrderByDescending(v => v.Value).Take(4).Select(v => v.Key).ToList();
    }

    /// <summary>
    /// True if everything that changed is something from the frame before that has moved, apart from what a movement brought
    /// in from outside. Anything else is new, and has to be read.
    /// </summary>
    public static bool Explains(byte[] prev, byte[] cur, int w, int h, bool[] tiles, List<(int X, int Y)> moves)
    {
        if (moves.Count == 0) return false;
        var tw = (w + Tile - 1) / Tile;
        int l = int.MaxValue, t = int.MaxValue, r = 0, b = 0;
        for (var i = 0; i < tiles.Length; i++)
        {
            if (!tiles[i]) continue;
            int x = i % tw * Tile, y = i / tw * Tile;
            l = Math.Min(l, x); t = Math.Min(t, y); r = Math.Max(r, x + Tile); b = Math.Max(b, y + Tile);
        }
        int odd = 0, total = 0;
        for (var i = 0; i < tiles.Length; i++)
        {
            int x = i % tw * Tile, y = i / tw * Tile;
            if (!tiles[i] || x + Tile > w || y + Tile > h || !Busy(cur, x, y, w)) continue;
            total++;
            var ok = false;
            var incoming = false;
            foreach (var (dx, dy) in moves)
            {
                int sx = x - dx, sy = y - dy;
                if (sx < l || sy < t || sx + Tile > r || sy + Tile > b) incoming = true;
                if (sx < 0 || sy < 0 || sx + Tile > w || sy + Tile > h) continue;
                if (Difference(cur, x, y, prev, sx, sy, w, Same * 2) <= Same * 2) { ok = true; break; }
            }
            // Squares on the rim are part moving and part still, under a fixed header for example, so they never match whole.
            if (!ok && !incoming && !Rim(i)) odd++;
        }
        return odd <= total * 0.02;

        bool Rim(int i)
        {
            int x = i % tw, y = i / tw, th = tiles.Length / tw;
            return x == 0 || y == 0 || x == tw - 1 || y == th - 1 || !tiles[i - 1] || !tiles[i + 1] || !tiles[i - tw] || !tiles[i + tw];
        }
    }
}
