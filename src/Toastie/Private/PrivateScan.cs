using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using Toastie.Recording;

namespace Toastie.Private;

/// <summary>
/// Finds the private details in a recording, in every frame they appear in. It all happens on your PC.
///
/// First every frame is compared with the last one that was read. New things are read thoroughly; things that have only
/// moved are read every so often on the way. Then each detail found is followed through the frames before and after by
/// what it looks like. Where there's doubt, it covers more.
/// </summary>
public sealed class PrivateScan
{
    private sealed record Job(int Frame, int X, int Y, Task<ScreenReader.Reading> Reading);

    private readonly string _raw;
    private readonly string[] _yours;
    private readonly IProgress<double>? _progress;
    private readonly CancellationToken _cancel;
    private readonly List<long> _times = new();
    private readonly List<bool[]?> _changed = new();          // against the frame before; null is no change at all
    private readonly List<List<(int X, int Y)>> _moves = new(); // from the frame before
    private readonly List<Job> _jobs = new();
    private int _w, _h, _tw, _th;

    /// <summary>For tests and tuning: how many pieces of picture were read.</summary>
    public int Reads => _jobs.Count;

    private PrivateScan(string raw, IEnumerable<string> yours, IProgress<double>? progress, CancellationToken cancel)
    {
        _raw = raw;
        _yours = yours.Where(y => y.Trim().Length > 1).ToArray();
        _progress = progress;
        _cancel = cancel;
    }

    /// <summary>How the last look went, for tuning.</summary>
    internal static string LastRun = "";
    internal static Action<string>? Trace;

    public static bool Available => TextReader.OcrAvailable;

    /// <summary>Looks through a whole recording. Throws rather than return something incomplete.</summary>
    public static PrivateMap Run(string raw, IEnumerable<string> yours, IProgress<double>? progress = null, CancellationToken cancel = default)
    {
        if (!Available) throw new InvalidOperationException("Windows has no text recognition installed, so private details can't be found.");
        var scan = new PrivateScan(raw, yours, progress, cancel);
        var clock = System.Diagnostics.Stopwatch.StartNew();
        scan.ReadThrough();
        var reading = clock.Elapsed.TotalSeconds;
        var map = scan.Follow();
        LastRun = $"{scan.Reads} reads {reading:F1}s, following {clock.Elapsed.TotalSeconds - reading:F1}s";
        map.Words = Scramble(yours);
        progress?.Report(1);
        return map;
    }

    /// <summary>A fingerprint of a list of words, so the words themselves aren't written down twice.</summary>
    public static string Scramble(IEnumerable<string> words) =>
        Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(string.Join("\n", words))))[..16];

    // Reading

    private void ReadThrough()
    {
        using var video = new VideoReader(_raw);
        _w = video.Width; _h = video.Height;
        _tw = (_w + Motion.Tile - 1) / Motion.Tile; _th = (_h + Motion.Tile - 1) / Motion.Tile;
        var length = Math.Max(1, video.Duration);
        byte[] frame = new byte[_w * _h * 4], before = new byte[frame.Length];
        byte[] luma = new byte[_w * _h], prev = new byte[luma.Length], read = new byte[luma.Length];
        var tiles = new bool[_tw * _th];
        var unread = new bool[_tw * _th];
        var workers = Math.Clamp(Environment.ProcessorCount - 2, 2, 6);
        using var slots = new SemaphoreSlim(workers + 1);

        // Reads what differs from the last time each part was read.
        bool Read(byte[] picture, byte[] brightness, int index, bool thorough)
        {
            if (index == 0) Array.Fill(unread, true);
            else if (!Motion.Changed(brightness, read, _w, _h, unread)) return false;
            foreach (var r in Regions(unread))
            {
                slots.Wait(_cancel);
                var crop = new Pixels(_w, _h, picture).Crop(r);
                _jobs.Add(new Job(index, r.X, r.Y, Task.Run(() =>
                {
                    var priority = Thread.CurrentThread.Priority;
                    try { Thread.CurrentThread.Priority = ThreadPriority.BelowNormal; return ScreenReader.Read(crop, thorough, r.Y == 0, r.Y + r.Height >= _h); }
                    finally { Thread.CurrentThread.Priority = priority; slots.Release(); }
                })));
                for (var y = r.Y; y < r.Y + r.Height; y++) Buffer.BlockCopy(brightness, y * _w + r.X, read, y * _w + r.X, r.Width);
            }
            return true;
        }

        var index = -1;
        var skipped = false;          // the frame before has something in it that hasn't been read
        var light = false;            // the last read wasn't a thorough one
        double travelled = 0;
        var since = 0;
        (int X, int Y) heading = (0, 0);
        var hints = new List<(int X, int Y)>();
        for (long time; (time = video.ReadFrame(frame)) >= 0;)
        {
            _cancel.ThrowIfCancellationRequested();
            index++;
            _times.Add(time);
            Brightness(frame, luma, _w, _h);
            if (index == 0)
            {
                _changed.Add(null); _moves.Add(new());
                Read(frame, luma, 0, thorough: true);
            }
            else if (!Motion.Changed(luma, prev, _w, _h, tiles))
            {
                _changed.Add(null); _moves.Add(new());
                // Things have settled, so take a proper look at whatever was only glanced at.
                if (skipped || light)
                {
                    if (light) Array.Clear(read);
                    Read(frame, luma, index, thorough: true);
                    skipped = light = false; since = 0; travelled = 0;
                }
                else Read(frame, luma, index, thorough: true);
            }
            else
            {
                _changed.Add((bool[])tiles.Clone());
                var moves = Motion.Find(prev, luma, _w, _h, tiles, hints);
                _moves.Add(moves);
                hints = moves.Count > 0 ? moves : hints;
                var known = Motion.Explains(prev, luma, _w, _h, tiles, moves);
                var main = moves.Count > 0 ? moves[0] : (X: 0, Y: 0);
                var turned = known && (main.X * heading.X < 0 || main.Y * heading.Y < 0);
                // Whatever came in while things were moving is about to go; read it from the frame before.
                if (skipped && (!known || turned)) { Read(before, prev, index - 1, thorough: true); skipped = false; since = 0; travelled = 0; }
                if (known)
                {
                    since++;
                    travelled += Math.Max(Math.Abs(main.X) / (double)_w, Math.Abs(main.Y) / (double)_h);
                    if (travelled > 0.18 || since >= 8) { light |= Read(frame, luma, index, thorough: false); skipped = false; since = 0; travelled = 0; }
                    else skipped = true;
                }
                else { Read(frame, luma, index, thorough: true); skipped = false; since = 0; travelled = 0; }
                heading = main;
            }
            (prev, luma) = (luma, prev);
            (before, frame) = (frame, before);
            _progress?.Report(Math.Min(0.7, 0.7 * time / length));
        }
        if (index < 0) throw new InvalidDataException("There's nothing in this recording.");
        if (skipped) Read(before, prev, index, thorough: true);
        Task.WaitAll(_jobs.Select(j => (Task)j.Reading).ToArray(), _cancel);
        _progress?.Report(0.8);
    }

    private static void Brightness(byte[] bgra, byte[] luma, int w, int h) => Parallel.For(0, h, y =>
    {
        for (int i = y * w, j = i * 4, end = i + w; i < end; i++, j += 4) luma[i] = (byte)((bgra[j] * 29 + bgra[j + 1] * 150 + bgra[j + 2] * 77) >> 8);
    });

    /// <summary>The areas to read: around everything marked, with enough either side to take in whole words.</summary>
    private List<Int32Rect> Regions(bool[] tiles)
    {
        var seen = new bool[tiles.Length];
        var list = new List<Rect>();
        for (var i = 0; i < tiles.Length; i++)
        {
            if (!tiles[i] || seen[i]) continue;
            int l = _tw, t = _th, r = 0, b = 0;
            var todo = new Stack<int>();
            todo.Push(i); seen[i] = true;
            while (todo.Count > 0)
            {
                var k = todo.Pop();
                int x = k % _tw, y = k / _tw;
                l = Math.Min(l, x); r = Math.Max(r, x); t = Math.Min(t, y); b = Math.Max(b, y);
                for (var dy = -2; dy <= 2; dy++) for (var dx = -4; dx <= 4; dx++)
                {
                    int nx = x + dx, ny = y + dy;
                    if (nx < 0 || ny < 0 || nx >= _tw || ny >= _th) continue;
                    var n = ny * _tw + nx;
                    if (tiles[n] && !seen[n]) { seen[n] = true; todo.Push(n); }
                }
            }
            // Room above and below for tall letters, and along the line for the rest of an address being typed.
            var tall = Math.Max(48, (b - t + 1) * Motion.Tile * 0.5);
            list.Add(Rect.Intersect(new Rect(0, 0, _w, _h), new Rect(l * Motion.Tile - 480, t * Motion.Tile - tall, (r - l + 1) * Motion.Tile + 960, (b - t + 1) * Motion.Tile + tall * 2)));
        }
        // Areas that overlap are read once.
        for (var again = true; again;)
        {
            again = false;
            for (var i = 0; i < list.Count && !again; i++)
            for (var j = i + 1; j < list.Count && !again; j++)
                if (list[i].IntersectsWith(list[j])) { list[i] = Rect.Union(list[i], list[j]); list.RemoveAt(j); again = true; }
        }
        return list.Select(r => new Int32Rect((int)r.X, (int)r.Y, (int)r.Width, (int)r.Height)).ToList();
    }

    // Following

    private PrivateMap Follow()
    {
        var count = _times.Count;
        // Something read clearly once is enough to recognise it anywhere else, however badly it was read there.
        var first = _jobs.Select(j => ScreenReader.Find(j.Reading.Result, _yours)).ToList();
        var known = first.SelectMany(f => f).Where(d => d.Kind != Details.Unread && d.Key.Length >= 6).GroupBy(d => d.Key).Select(g => g.First()).ToList();
        var seen = new List<Detail>?[count];
        Parallel.For(0, _jobs.Count, k =>
        {
            var j = _jobs[k];
            foreach (var d in ScreenReader.Find(j.Reading.Result, _yours, known))
            {
                var placed = d.Moved(j.X, j.Y);
                lock (seen) (seen[j.Frame] ??= new()).Add(placed);
            }
        });
        for (var i = 0; i < count; i++) if (seen[i] is { } s) seen[i] = Merge(s);

        // Everything read in each frame, to see whether something unreadable here was read, and harmless, there.
        var words = new List<Rect>?[count];
        foreach (var j in _jobs)
            (words[j.Frame] ??= new()).AddRange(j.Reading.Result.Passes.SelectMany(l => l).SelectMany(l => l.Words).Where(w => w.Text.Length > 1).Select(w => Rect.Offset(w.Bounds, j.X, j.Y)));
        var harmless = new HashSet<Detail>(ReferenceEqualityComparer.Instance);
        var partly = new Dictionary<Detail, List<(double From, double To)>>(ReferenceEqualityComparer.Instance);

        if (Trace is not null)
        {
            foreach (var j in _jobs) Trace($"read {j.Frame} at {j.X},{j.Y}");
            for (var i = 0; i < count; i++) if (seen[i] is { } s) foreach (var d in s) Trace($"seen {i} {d.Kind} {d.Text} {d.Area}");
        }
        var tracks = new List<Track>();
        if (seen.Any(s => s is not null))
        {
            using var frames = new Frames(_raw, _times, _changed, _w, _h);
            tracks.AddRange(Sweep(seen, words, harmless, partly, frames, 1));
            tracks.AddRange(Sweep(seen, words, harmless, partly, frames, -1));
            if (Trace is not null) foreach (var t in tracks) Trace($"track {t.Id} {t.Detail.Kind} {t.Detail.Text} born {t.Detail.Area} frames {t.At.Keys.Min()}-{t.At.Keys.Max()}{(harmless.Contains(t.Detail) ? " HARMLESS" : "")}");
            tracks.RemoveAll(t => harmless.Contains(t.Detail));
            foreach (var t in tracks) if (partly.TryGetValue(t.Detail, out var parts)) t.Narrow(parts);
        }
        return Build(tracks, count);
    }

    /// <summary>The same thing found at several sizes, as one.</summary>
    private static List<Detail> Merge(List<Detail> list)
    {
        var merged = new List<Detail>();
        foreach (var d in list.OrderBy(d => d.Kind == Details.Unread ? 1 : 0).ThenByDescending(d => d.Area.Width * d.Area.Height))
        {
            var i = merged.FindIndex(m => Shared(m.Area, d.Area) > 0.5);
            if (i < 0) merged.Add(d);
            else merged[i] = merged[i] with { Area = Rect.Union(merged[i].Area, d.Area) };
        }
        return merged;
    }

    /// <summary>How much of the smaller area the two have in common, 0 to 1.</summary>
    private static double Shared(Rect a, Rect b)
    {
        var both = Rect.Intersect(a, b);
        return both.IsEmpty ? 0 : both.Width * both.Height / Math.Max(1, Math.Min(a.Width * a.Height, b.Width * b.Height));
    }

    private List<Track> Sweep(List<Detail>?[] seen, List<Rect>?[] words, HashSet<Detail> harmless, Dictionary<Detail, List<(double From, double To)>> partly, Frames frames, int way)
    {
        var all = new List<Track>();
        var live = new List<Track>();
        var count = seen.Length;
        for (var n = 0; n < count; n++)
        {
            _cancel.ThrowIfCancellationRequested();
            var i = way > 0 ? n : count - 1 - n;
            if (live.Count > 0)
            {
                // Going backwards, the change to undo is the one that led to the frame after.
                var k = way > 0 ? i : i + 1;
                var moves = way > 0 ? _moves[k] : _moves[k].Select(m => (-m.X, -m.Y)).ToList();
                var pixels = new Lazy<byte[]>(() => frames.Get(i));
                if (live.Count > 3) Parallel.ForEach(live, t => t.Step(i, () => pixels.Value, _changed[k], moves));
                else foreach (var t in live) t.Step(i, () => pixels.Value, _changed[k], moves);
                live.RemoveAll(t => t.Over);
                // What was read in this frame, and what was found in it, which has its own covers. The same doubt again doesn't settle a doubt.
                List<Rect> Accounted(Track t) => seen[i] is { } also
                    ? words[i]!.Concat(also.Where(d => d.Kind != Details.Unread || d.Area.Width < t.Area.Width * 0.6).Select(d => d.Area)).ToList() : words[i]!;
                if (words[i] is not null)
                {
                    foreach (var t in live)
                        if (t.Detail.Kind == Details.Unread && t.Lost == 0 && t.Sure && t.Area.Top > 1 && t.Area.Bottom < _h - 1 && Read(t.Area, Accounted(t)) > 0.85) // anything private in it was found just now, and is followed on its own
                            {
                            // If part of it turned out to be private, that part stays covered in the frames where it couldn't be read.
                            var parts = (seen[i] ?? new()).Where(d => d.Kind != Details.Unread && Shared(d.Area, t.Area) > 0.2).Select(d => (From: d.Area.Left - t.Area.Left, To: d.Area.Right - t.Area.Left)).ToList();
                            var shift = 0.0;
                            t.HandOver();
                            for (var b = t; b is not null; shift += b.Before is { } earlier ? b.Start.X - earlier.End.X : 0, b = b.Before)
                                if (parts.Count == 0) { if (!partly.ContainsKey(b.Detail)) harmless.Add(b.Detail); }
                                else
                                {
                                    harmless.Remove(b.Detail);
                                    if (!partly.TryGetValue(b.Detail, out var had)) partly[b.Detail] = had = new();
                                    // One might have started further left than the one it took over from.
                                    had.AddRange(parts.Select(p => (p.From + shift, p.To + shift)));
                                }
                        }
                }
            }
            if (seen[i] is { } found)
                foreach (var d in found)
                {
                    var t = live.Where(t => Shared(t.Area, d.Area) > 0.5).OrderByDescending(t => Shared(t.Area, d.Area)).FirstOrDefault();
                    // Something unreadable stands on its own each time, so finding out that one was harmless doesn't excuse another.
                    var fresh = t is not null && t.Detail.Kind == Details.Unread;
                    if (t is not null && !fresh) { t.Seen(i, d.Area, frames.Get(i)); continue; }
                    if (fresh) { t!.HandOver(); live.Remove(t); }
                    t = new Track(all.Count, d, frames.Get(i), _w, _h) { Before = fresh && t!.Sure && d.Kind == Details.Unread ? t : null };
                    t.Begin(i);
                    all.Add(t);
                    live.Add(t);
                }
            if (n % 50 == 0) _progress?.Report((way > 0 ? 0.8 : 0.9) + 0.1 * n / count);
        }
        return all;
    }

    /// <summary>How much of an area's width has words over it, 0 to 1, leaving out the margin around it.</summary>
    private static double Read(Rect area, List<Rect> words)
    {
        double m = Math.Min(area.Width * 0.2, area.Height * 0.25), from = area.Left + m, to = area.Right - m, covered = 0, at = from;
        foreach (var w in words.Where(w => Math.Min(w.Bottom, area.Bottom) - Math.Max(w.Top, area.Top) > 0.6 * Math.Min(w.Height, area.Height)).OrderBy(w => w.Left))
        {
            var a = Math.Max(at, w.Left - area.Height * 0.25);
            var b = Math.Min(to, w.Right + area.Height * 0.25);
            if (b > a) { covered += b - a; at = b; }
        }
        return covered / Math.Max(1, to - from);
    }

    private const int Before = 3, After = 3; // frames covered either side, in case it was there but too faint to match

    private PrivateMap Build(List<Track> tracks, int count)
    {
        // Tracks of the same thing belong together: the same words, or the same place at the same time.
        var parent = Enumerable.Range(0, tracks.Count).ToArray();
        int Root(int i) { while (parent[i] != i) i = parent[i] = parent[parent[i]]; return i; }
        for (var i = 0; i < tracks.Count; i++)
        for (var j = i + 1; j < tracks.Count; j++)
        {
            if (Root(i) == Root(j)) continue;
            Detail a = tracks[i].Detail, b = tracks[j].Detail;
            var same = a.Kind != Details.Unread && b.Kind == a.Kind && Math.Min(a.Key.Length, b.Key.Length) >= 4 && Details.Alike(a.Key, b.Key) > 0.7;
            if (!same)
            {
                var (s, l) = tracks[i].At.Count < tracks[j].At.Count ? (tracks[i], tracks[j]) : (tracks[j], tracks[i]);
                // Two different things only pass close by each other; an unreadable one might be either.
                var alike = Math.Max(a.Area.Width, b.Area.Width) < 1.4 * Math.Min(a.Area.Width, b.Area.Width);
                if ((a.Kind == Details.Unread || b.Kind == Details.Unread) && alike || Details.Alike(a.Key, b.Key) > 0.5)
                    same = s.At.Count(p => l.At.TryGetValue(p.Key, out var r) && Shared(p.Value, r) > 0.6) > s.At.Count / 2;
            }
            if (same) parent[Root(j)] = Root(i);
        }

        var map = new PrivateMap { Width = _w, Height = _h, Times = _times };
        var screen = new Rect(0, 0, _w, _h);
        foreach (var group in tracks.Select((t, i) => (Track: t, Group: Root(i))).GroupBy(t => t.Group, t => t.Track))
        {
            var where = new Dictionary<int, List<Rect>>();
            void Put(int frame, Rect r)
            {
                if (frame < 0 || frame >= count) return;
                r.Intersect(screen);
                if (r.IsEmpty || r.Width < 1 || r.Height < 1) return;
                if (!where.TryGetValue(frame, out var list)) where[frame] = list = new();
                for (var i = 0; i < list.Count; i++) if (Shared(list[i], r) > 0.7) { list[i] = Rect.Union(list[i], r); return; }
                list.Add(r);
            }
            foreach (var t in group)
            {
                foreach (var (frame, r) in t.At) Put(frame, r);
                foreach (var (frame, r) in t.Also) Put(frame, r);
                int a = t.At.Keys.Min(), b = t.At.Keys.Max();
                for (var k = 1; k <= Before; k++) Put(a - k, t.At[a]);
                for (var k = 1; k <= After; k++) Put(b + k, t.At[b]);
            }
            var best = group.Select(t => t.Detail).OrderBy(d => d.Kind == Details.Unread ? 1 : 0).ThenBy(d => Array.IndexOf(Details.Kinds, d.Kind)).ThenByDescending(d => d.Key.Length).First();
            map.Items.Add(new Found { Kind = best.Kind, Label = Details.Label(best.Kind, best.Text), Runs = Runs(where) });
        }
        map.Items = map.Items.Where(i => i.Runs.Count > 0).OrderBy(i => i.Runs[0][0]).ToList();
        for (var i = 0; i < map.Items.Count; i++) map.Items[i].Id = "f" + (i + 1);
        return map;
    }

    private static List<int[]> Runs(Dictionary<int, List<Rect>> where)
    {
        var runs = new List<int[]>();
        var open = new List<int[]>();
        foreach (var frame in where.Keys.Order())
        {
            var next = new List<int[]>();
            foreach (var r in where[frame])
            {
                int x = (int)Math.Floor(r.X), y = (int)Math.Floor(r.Y), w = (int)Math.Ceiling(r.Right) - x, h = (int)Math.Ceiling(r.Bottom) - y;
                var run = open.FirstOrDefault(o => o[1] == frame - 1 && o[2] == x && o[3] == y && o[4] == w && o[5] == h);
                if (run is null) runs.Add(run = new[] { frame, frame, x, y, w, h }); else run[1] = frame;
                next.Add(run);
            }
            open = next;
        }
        return runs;
    }

    /// <summary>Frames of the recording in any order, a stretch at a time so a long recording doesn't fill the memory.</summary>
    private sealed class Frames : IDisposable
    {
        private readonly VideoReader _video;
        private readonly List<long> _times;
        private readonly List<bool[]?> _changed;
        private readonly int _w, _h, _size;
        private readonly byte[] _buffer;
        private int _start = -1;
        private byte[][] _held = Array.Empty<byte[]>();

        public Frames(string raw, List<long> times, List<bool[]?> changed, int w, int h)
        {
            _video = new VideoReader(raw);
            _times = times; _changed = changed; _w = w; _h = h;
            _size = (int)Math.Clamp(250_000_000L / (w * (long)h), 8, 200);
            _buffer = new byte[w * h * 4];
        }

        public byte[] Get(int index)
        {
            var start = index / _size * _size;
            if (start != _start) Fill(start);
            return _held[index - start];
        }

        private void Fill(int start)
        {
            _held = Array.Empty<byte[]>();
            var n = Math.Min(_size, _times.Count - start);
            var held = new byte[n][];
            _video.Seek(_times[start]);
            long time;
            do time = _video.ReadFrame(_buffer); while (time >= 0 && time < _times[start] - 2000);
            for (var i = 0; i < n; i++)
            {
                if (i > 0) time = _video.ReadFrame(_buffer);
                if (time < 0 || Math.Abs(time - _times[start + i]) > 20000) throw new InvalidDataException("The recording couldn't be read the same way twice.");
                if (i > 0 && _changed[start + i] is null) { held[i] = held[i - 1]; continue; }
                Brightness(_buffer, held[i] = new byte[_w * _h], _w, _h);
            }
            _held = held;
            _start = start;
        }

        public void Dispose() => _video.Dispose();
    }
}
