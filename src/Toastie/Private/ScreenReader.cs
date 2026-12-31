using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices.WindowsRuntime;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using WinImaging = Windows.Graphics.Imaging;
using WinOcr = Windows.Media.Ocr;

namespace Toastie.Private;

/// <summary>A run of ink with no real gap in it: usually one word. Transitions counts the strokes along it.</summary>
internal readonly record struct Ink(Rect Area, int Strokes);

/// <summary>
/// Reads a picture as thoroughly as Windows' reader allows. On its own the reader drops whole words, and even lines,
/// without saying so, and which ones depends on the size of the text. So this reads at several sizes, looks for ink the
/// reader said nothing about, and reads those pieces again one by one.
/// </summary>
public static class ScreenReader
{
    [ThreadStatic] private static WinOcr.OcrEngine? _engine;

    private static List<OcrWord> Read(Pixels image, double scale, Vector offset)
    {
        var max = (double)WinOcr.OcrEngine.MaxImageDimension;
        scale = Math.Min(scale, Math.Min(max / image.Width, max / image.Height));
        // The reader refuses very small pictures.
        if (image.Width * scale < 40 || image.Height * scale < 40) return new();
        var src = image;
        if (Math.Abs(scale - 1) > 0.01) src = Pixels.From(new TransformedBitmap(image.ToBitmap(), new ScaleTransform(scale, scale)));
        double sx = src.Width / (double)image.Width, sy = src.Height / (double)image.Height;
        _engine ??= WinOcr.OcrEngine.TryCreateFromUserProfileLanguages() ?? throw new InvalidOperationException("Windows has no text recognition installed.");
        using var bitmap = WinImaging.SoftwareBitmap.CreateCopyFromBuffer(src.Data.AsBuffer(), WinImaging.BitmapPixelFormat.Bgra8, src.Width, src.Height, WinImaging.BitmapAlphaMode.Premultiplied);
        var result = _engine.RecognizeAsync(bitmap).AsTask().GetAwaiter().GetResult();
        var words = new List<OcrWord>();
        var line = 0;
        foreach (var l in result.Lines)
        {
            foreach (var w in l.Words)
            {
                var r = w.BoundingRect;
                words.Add(new OcrWord(w.Text, new Rect(r.X / sx + offset.X, r.Y / sy + offset.Y, r.Width / sx, r.Height / sy), line));
            }
            line++;
        }
        return words;
    }

    /// <summary>What was read, once per size it was read at, and the ink it was read from.</summary>
    internal sealed record Reading(List<List<Details.Line>> Passes, List<Ink> Ink, List<Rect> Unread);

    /// <param name="thorough">Look again at everything that was missed, not just the longest few.</param>
    /// <param name="top">The top of this is the top of the screen, so what's there might be cut in half. The same for the bottom.</param>
    internal static Reading Read(Pixels image, bool thorough, bool top = false, bool bottom = false)
    {
        for (var i = 3; i < image.Data.Length; i += 4) image.Data[i] = 255; // video frames have no transparency
        var luma = Luma(image);
        var ink = FindInk(luma, image.Width, image.Height);
        var wide = ink.Where(IsWord).ToList();
        if (wide.Count == 0) return new Reading(new(), ink, new());
        Reading Done(List<List<OcrWord>> read, List<Rect> unread) =>
            new(read.Select(w => Details.Lines(w, r => Between(luma, image.Width, image.Height, r))).ToList(), ink, unread);

        // The reader does best when letters are around 25 to 45 pixels tall.
        var scales = new SortedSet<double>();
        foreach (var h in wide.Select(k => k.Area.Height).Distinct())
        {
            var (a, b) = h < 11 ? (2.0, 3.0) : h < 19 ? (1.5, 2.0) : h < 32 ? (1.0, 1.5) : h < 64 ? (0.5, 1.0) : h < 130 ? (0.25, 0.5) : (0.125, 0.25);
            scales.Add(a); scales.Add(b);
        }
        var passes = scales.Select(s => Read(image, s, default)).ToList();
        // Half a line of text gets misread as something harmless, so what was read there doesn't count.
        bool Cut(Rect r) => top && r.Top <= 2 || bottom && r.Bottom >= image.Height - 2;
        List<Rect> Unaccounted() => Missed(Chains(ink), passes, Cut)
            .Where(r => LooksLikeText(luma, image.Width, image.Height, r, Cut(r))
                // Two lines seen as one: each has been looked at by itself.
                && !ink.Any(k => k.Area.Height < r.Height * 0.55 && IsWord(k) && r.Contains(new Point(k.Area.X + k.Area.Width / 2, k.Area.Y + k.Area.Height / 2)))).ToList();

        // Ink nobody has accounted for.
        var again = 0;
        foreach (var r in Unaccounted().OrderByDescending(r => r.Width / r.Height))
        {
            if (++again > (thorough ? 60 : 12)) break;
            var k = new Ink(r, 0);
            var h = k.Area.Height;
            var crop = image.Clip(new Int32Rect((int)(k.Area.X - h * 2), (int)(k.Area.Y - h * 0.8), (int)(k.Area.Width + h * 4), (int)(h * 2.6)));
            var piece = image.Crop(crop);
            foreach (var height in new[] { 26.0, 34, 44 })
            {
                var words = Read(piece, height / h, new Vector(crop.X, crop.Y));
                if (words.Count > 0) passes.Add(words);
                if (Share(k.Area, passes) > 0.9) break;
            }
        }
        // Long unbroken pieces that still can't be read might be anything, such as a key.
        return Done(passes, Unaccounted());
    }

    /// <summary>Runs of ink joined across gaps as wide as those between letters in a fixed-width font.</summary>
    internal static List<Ink> Chains(List<Ink> ink)
    {
        var chains = new List<Ink>();
        foreach (var k in ink.OrderBy(k => k.Area.Left))
        {
            var i = chains.FindLastIndex(c =>
                Math.Min(c.Area.Bottom, k.Area.Bottom) - Math.Max(c.Area.Top, k.Area.Top) > 0.5 * Math.Min(c.Area.Height, k.Area.Height)
                && (k.Area.Height < 2.2 * c.Area.Height || c.Area.Width < c.Area.Height * 2)
                && k.Area.Left - c.Area.Right < 0.5 * Math.Max(c.Area.Height, k.Area.Height) && k.Area.Right > c.Area.Left);
            if (i < 0) chains.Add(k); else chains[i] = new Ink(Rect.Union(chains[i].Area, k.Area), chains[i].Strokes + k.Strokes);
        }
        return chains;
    }

    /// <summary>
    /// Text is one colour on another, crossed by about two strokes a letter. That tells it from the edges in a photo or a drawing.
    /// </summary>
    private static bool LooksLikeText(byte[] l, int w, int h, Rect r, bool cut = false)
    {
        int x0 = Math.Max(0, (int)r.Left), x1 = Math.Min(w, (int)r.Right), y0 = Math.Max(0, (int)r.Top), y1 = Math.Min(h, (int)r.Bottom);
        if (x1 - x0 < 8 || y1 - y0 < 3) return false;
        var tones = new int[32];
        for (var y = y0; y < y1; y++) for (var x = x0; x < x1; x++) tones[l[y * w + x] / 8]++;
        var paper = Array.IndexOf(tones, tones.Max());
        var all = (x1 - x0) * (y1 - y0);
        var near = tones[paper] + (paper > 0 ? tones[paper - 1] : 0) + (paper < 31 ? tones[paper + 1] : 0);
        if (near < all * 0.33) return false;
        // Letters are drawn in one ink: the darkest or the lightest thing there, all on one side of the paper.
        int below = tones.Take(Math.Max(0, paper - 1)).Sum(), above = tones.Skip(paper + 2).Sum();
        if (Math.Min(below, above) > 0.25 * Math.Max(below, above)) return false;
        var crossings = new List<int>();
        for (var k = 0.3; k < 0.75; k += 0.1)
        {
            var y = Math.Min(y1 - 1, (int)(y0 + (y1 - y0) * k));
            var n = 0;
            var on = false;
            for (var x = x0; x < x1; x++) { var ink = Math.Abs(l[y * w + x] - paper * 8 - 4) > 14; if (ink && !on) n++; on = ink; }
            crossings.Add(n);
        }
        crossings.Sort();
        return cut ? crossings[^1] > 4 : crossings[^2] > Math.Max(5, r.Width / r.Height * 0.9); // a sliver shows only the tops of the letters
    }

    /// <summary>
    /// The stretches of a line, of about eight letters or more, that no pass read a word in. Unread pieces that follow one
    /// another count as one: the reader says nothing at all about some card numbers, and each group in one is short.
    /// </summary>
    private static List<Rect> Missed(List<Ink> chains, List<List<OcrWord>> passes, Func<Rect, bool> cut)
    {
        List<Rect> list = new(), pieces = new();
        foreach (var c in chains.Where(c => cut(c.Area) ? c.Area.Height >= 4 && c.Strokes > 5 : c.Area.Height >= 6 && c.Area.Width > c.Area.Height && c.Strokes > c.Area.Width / c.Area.Height * 1.1))
        {
            var a = c.Area;
            if (a.Height > 160) continue; // nothing this big goes unread
            if (cut(a)) { pieces.Add(a); continue; }
            var from = a.Left;
            var words = passes.SelectMany(p => p).Select(w => w.Bounds)
                .Where(b => Math.Min(b.Bottom, a.Bottom) - Math.Max(b.Top, a.Top) > 0.4 * Math.Min(b.Height, a.Height) && b.Right > a.Left && b.Left < a.Right)
                .OrderBy(b => b.Left).Append(new Rect(a.Right, a.Top, 1, a.Height));
            foreach (var b in words)
            {
                if (b.Left - from > a.Height) pieces.Add(new Rect(from, a.Top, b.Left - from, a.Height));
                from = Math.Max(from, b.Right);
            }
        }
        pieces.Sort((p, q) => p.Left.CompareTo(q.Left));
        for (var i = 0; i < pieces.Count; i++)
        {
            var r = pieces[i];
            for (var j = i + 1; j < pieces.Count; j++)
            {
                var q = pieces[j];
                if (Math.Min(q.Bottom, r.Bottom) - Math.Max(q.Top, r.Top) < 0.6 * Math.Max(q.Height, r.Height) || q.Left - r.Right > r.Height * 1.1) continue;
                r.Union(q);
                pieces.RemoveAt(j--);
            }
            if (r.Width > r.Height * 3.5) list.Add(r);
        }
        return list;
    }

    /// <summary>Looks at the picture itself between two words, because the reader leaves things out without saying so.</summary>
    private static Details.Between Between(byte[] l, int w, int h, Rect gap)
    {
        var tall = gap.Height;
        int x0 = (int)Math.Ceiling(gap.Left) + 1, x1 = (int)Math.Floor(gap.Right) - 1;
        int y0 = Math.Max(0, (int)(gap.Top - tall * 0.05)), y1 = Math.Min(h - 2, (int)(gap.Bottom + tall * 0.3)), low = (int)(gap.Bottom - tall * 0.22);
        x0 = Math.Max(0, x0); x1 = Math.Min(w - 2, x1);
        if (x1 <= x0 || y1 <= y0) return default;
        bool Edge(int x, int y) { var i = y * w + x; return Math.Abs(l[i] - l[i + 1]) > 14 || Math.Abs(l[i] - l[i + w]) > 14; }
        int inked = 0, under = 0, first = -1, last = -1;
        for (var x = x0; x <= x1; x++)
        {
            bool high = false, below = false;
            for (var y = y0; y <= y1 && !high; y++) if (Edge(x, y)) { if (y < low) high = true; else below = true; }
            if (high) { inked++; if (first < 0) first = x; last = x; }
            else if (below) under++;
        }
        if (inked >= Math.Max(2, tall * 0.25)) return new(2, first - gap.Left, gap.Right - last);
        if (under < (x1 - x0 + 1) * 0.5) return default;
        // A line that carries on under the words either side is an underline, not an underscore.
        var reach = (int)tall;
        for (var y = low; y <= y1; y++)
        {
            var all = true;
            for (var x = Math.Max(0, x0 - reach); x <= Math.Min(w - 2, x1 + reach) && all; x++) all = Edge(x, y);
            if (all) return default;
        }
        return new(1, 0, 0);
    }

    /// <summary>How much of an area's width the words read cover, 0 to 1, in the best single pass.</summary>
    internal static double Share(Rect area, IEnumerable<List<OcrWord>> passes)
    {
        var best = 0.0;
        foreach (var words in passes)
        {
            double covered = 0, to = area.Left;
            foreach (var w in words.Where(w => Math.Min(w.Bounds.Bottom, area.Bottom) - Math.Max(w.Bounds.Top, area.Top) > 0.4 * Math.Min(w.Bounds.Height, area.Height)).OrderBy(w => w.Bounds.Left))
            {
                var a = Math.Max(to, w.Bounds.Left);
                var b = Math.Min(area.Right, w.Bounds.Right);
                if (b > a) { covered += b - a; to = b; }
            }
            best = Math.Max(best, covered / Math.Max(1, area.Width));
        }
        return best;
    }

    /// <summary>Shaped like a word of four letters or more: long, and with about as many strokes as letters would have.</summary>
    internal static bool IsWord(Ink k) => k.Area.Height >= 6 && k.Area.Width > k.Area.Height * 1.8 && k.Strokes > k.Area.Width / k.Area.Height;

    /// <summary>A drawn line, such as a border.</summary>
    private static bool Rule(Ink k) => k.Area.Width > 60 && k.Area.Height < 8 && k.Strokes <= 2;

    internal static byte[] Luma(Pixels p)
    {
        var l = new byte[p.Width * p.Height];
        for (int i = 0, j = 0; i < l.Length; i++, j += 4) l[i] = (byte)((p.Data[j] * 29 + p.Data[j + 1] * 150 + p.Data[j + 2] * 77) >> 8);
        return l;
    }

    /// <summary>
    /// Finds runs of ink from the edges in the picture, without reading anything. Text of any size is found by looking at
    /// the picture at full, half, quarter and eighth size, where big letters are as small as small print.
    /// </summary>
    internal static List<Ink> FindInk(byte[] luma, int w, int h)
    {
        List<Ink> found = new(), keep = new();
        for (var level = 1; level <= 16 && w >= 16 && h >= 8; level *= 2)
        {
            var coarse = new List<Ink>();
            Runs(luma, w, h, level, coarse);
            // Seen from far enough away a paragraph looks like one big letter, and a line of text runs into the border beside it.
            foreach (var k in coarse)
                if (!found.Any(f => (f.Area.Height < k.Area.Height * 0.6 && IsWord(f) || Rule(f) && f.Area.Width > k.Area.Width * 0.5) && k.Area.Contains(new Point(f.Area.X + f.Area.Width / 2, f.Area.Y + f.Area.Height / 2)))) keep.Add(k);
            found.AddRange(keep);
            keep.Clear();
            var hw = w / 2;
            var hh = h / 2;
            if (hw < 16 || hh < 8) break;
            var half = new byte[hw * hh];
            for (var y = 0; y < hh; y++)
            for (var x = 0; x < hw; x++)
            {
                var i = y * 2 * w + x * 2;
                half[y * hw + x] = (byte)((luma[i] + luma[i + 1] + luma[i + w] + luma[i + w + 1] + 2) >> 2);
            }
            luma = half; w = hw; h = hh;
        }
        return found;
    }

    private static void Runs(byte[] l, int w, int h, int level, List<Ink> found)
    {
        const int threshold = 14, gap = 3;
        // Rows of joined-up edge pixels, tied to the ones they touch in the row above.
        var parent = new List<int>();
        var box = new List<(int L, int T, int R, int B, int Strokes)>();
        int Root(int i) { while (parent[i] != i) i = parent[i] = parent[parent[i]]; return i; }
        var above = new List<(int L, int R, int Id)>();
        for (var y = 0; y < h; y++)
        {
            var row = new List<(int L, int R, int Id)>();
            int start = -1, last = -10, strokes = 0;
            var was = false;
            for (var x = 0; x <= w; x++)
            {
                var edge = false;
                if (x < w)
                {
                    var i = y * w + x;
                    edge = x + 1 < w && Math.Abs(l[i] - l[i + 1]) > threshold || y + 1 < h && Math.Abs(l[i] - l[i + w]) > threshold;
                }
                if (edge) { if (start < 0) { start = x; strokes = 0; } if (!was) strokes++; last = x; }
                else if (start >= 0 && (x - last > gap || x == w))
                {
                    var id = parent.Count;
                    parent.Add(id);
                    box.Add((start, y, last + 1, y + 1, strokes));
                    foreach (var a in above)
                    {
                        if (a.R < start - 1 || a.L > last + 1) continue;
                        int p = Root(a.Id), q = Root(id);
                        if (p == q) continue;
                        parent[q] = p;
                        var (b, c) = (box[p], box[q]);
                        box[p] = (Math.Min(b.L, c.L), Math.Min(b.T, c.T), Math.Max(b.R, c.R), Math.Max(b.B, c.B), b.Strokes + c.Strokes);
                    }
                    row.Add((start, last, id));
                    start = -1;
                }
                was = edge;
            }
            above = row;
        }
        for (var i = 0; i < parent.Count; i++)
        {
            if (parent[i] != i) continue;
            var b = box[i];
            var bh = b.B - b.T;
            if (bh > 24) continue;
            if (level > 1 && bh < 11) continue; // seen better one size up
            // Strokes were added up over every row; letters have ink in rather more than half of theirs.
            found.Add(new Ink(new Rect(b.L * level, b.T * level, (b.R - b.L + 1) * level, (bh + 1) * level), (int)(b.Strokes / (bh * 0.6))));
        }
    }

    /// <summary>
    /// The private details in a picture. Each area is grown to the whole run of ink it belongs to, so a few letters the
    /// reader left off the end are covered too.
    /// </summary>
    internal static List<Detail> Find(Reading read, IReadOnlyCollection<string>? yours, IReadOnlyCollection<Detail>? known = null)
    {
        var all = new List<Detail>();
        foreach (var lines in read.Passes)
        {
            all.AddRange(Details.Find(lines, yours));
            if (known is { Count: > 0 })
                foreach (var line in lines)
                    foreach (var k in known)
                        foreach (var (at, length) in Details.Like(line, k.Key, name: k.Name))
                        {
                            var (from, to) = line.Room(at, length);
                            all.Add(k with { Area = line.Area(at, length), From = from, To = to });
                        }
        }
        foreach (var r in read.Unread)
        {
            all.Add(new Detail(Details.Unread, "", "", r));
        }
        return all.Select(d => d with { Area = Grow(d.Area, read, d.From, d.To) }).ToList();
    }

    /// <summary>
    /// How far apart the letters are if they're evenly spaced, as in a fixed-width font, or 0. There, a gap that would end a
    /// word anywhere else is only the space around a narrow letter.
    /// </summary>
    private static double Pitch(Rect area, Reading read)
    {
        var pitches = read.Passes.SelectMany(p => p).Where(l => l.Pitch > 0 && l.Words.Any(w => Math.Min(w.Bounds.Bottom, area.Bottom) - Math.Max(w.Bounds.Top, area.Top) > 0.5 * Math.Min(w.Bounds.Height, area.Height) && w.Bounds.Right > area.Left - area.Height * 12 && w.Bounds.Left < area.Right + area.Height * 12)).Select(l => l.Pitch).Order().ToList();
        if (pitches.Count > 0) return pitches[pitches.Count / 2];
        var middles = read.Ink.Where(k => k.Area.Width < area.Height * 1.1 && k.Area.Height > area.Height * 0.4 && k.Area.Height < area.Height * 1.6 && k.Area.Right > area.Left - area.Height * 10 && k.Area.Left < area.Right + area.Height * 10
            && Math.Min(k.Area.Bottom, area.Bottom) - Math.Max(k.Area.Top, area.Top) > 0.5 * k.Area.Height).Select(k => k.Area.Left + k.Area.Width / 2).Order().ToList();
        if (middles.Count < 6) return 0;
        var steps = middles.Zip(middles.Skip(1), (a, b) => b - a).Where(d => d > area.Height * 0.25).Order().ToList();
        if (steps.Count < 5) return 0;
        var pitch = steps[steps.Count / 3];
        var off = steps.Average(d => Math.Abs(d / pitch - Math.Round(d / pitch)));
        return off < 0.11 ? pitch : 0;
    }

    internal static Rect Grow(Rect area, Reading read, double from, double to)
    {
        var ink = read.Ink;
        var pitch = Pitch(area, read);
        if (pitch > 0) (from, to) = (double.NegativeInfinity, double.PositiveInfinity);
        // Never further than about forty letters.
        from = Math.Max(from, area.Left - area.Height * 24);
        to = Math.Min(to, area.Right + area.Height * 24);
        var r = area;
        var gap = Math.Max(area.Height * 0.16, pitch * 0.85);
        for (var pass = 0; pass < 6; pass++)
            foreach (var k in ink)
            {
                if (k.Area.Height > area.Height * 2.2) continue;
                // A rule or the edge of a box isn't part of a word, however close it runs.
                if (k.Area.Width > area.Height * 3 && k.Strokes < k.Area.Width / area.Height * 0.6) continue;
                // Underscores sit below the letters they join.
                var overlap = Math.Min(k.Area.Bottom, area.Bottom + (k.Area.Height < area.Height * 0.4 ? area.Height * 0.4 : 0)) - Math.Max(k.Area.Top, area.Top);
                if (overlap < 0.4 * Math.Min(k.Area.Height, area.Height)) continue;
                if (k.Area.Left > r.Right + gap || k.Area.Right < r.Left - gap) continue;
                if (k.Area.Left < from && k.Area.Right < area.Left || k.Area.Right > to && k.Area.Left > area.Right) continue; // that's the next word
                r.Union(k.Area);
            }
        if (r.Left < from) { r.Width -= Math.Min(from, area.Left) - r.Left; r.X = Math.Min(from, area.Left); }
        if (r.Right > to) r.Width = Math.Max(to, area.Right) - r.Left;
        // Room for tails, for boxes drawn a little tightly, and for the softening that video adds around letters.
        r.Inflate(Math.Max(4, area.Height * 0.3), Math.Max(4, area.Height * 0.28));
        return r;
    }
}
