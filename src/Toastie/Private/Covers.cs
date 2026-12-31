using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Windows;
using Toastie.Recording;

namespace Toastie.Private;

/// <summary>
/// Covers private details in a recording's frames as they're read from the file, before anything else is done with them.
/// The preview, the MP4, the GIF, the poster and the pictures in a guide are all made from frames that have been through here.
/// </summary>
public sealed class Covers
{
    private readonly PrivateMap? _map;
    private readonly List<Rect>[]? _byFrame;
    private readonly List<HiddenArea> _areas;

    private Covers(PrivateMap? map, StudioProject p)
    {
        _areas = p.HideAreas.Where(a => a.On).ToList();
        if (!p.HidePrivate || map is null) return;
        _map = map;
        _byFrame = new List<Rect>[map.Times.Count];
        foreach (var f in map.Items)
        {
            if (p.HideOff.Contains(f.Id)) continue;
            var grow = p.HideAdjust.GetValueOrDefault(f.Id);
            foreach (var r in f.Runs)
            {
                var rect = new Rect(r[2], r[3], r[4], r[5]);
                if (grow is { Length: 4 }) rect = Adjusted(rect, grow);
                for (var i = Math.Max(0, r[0]); i <= Math.Min(r[1], _byFrame.Length - 1); i++) (_byFrame[i] ??= new()).Add(rect);
            }
        }
    }

    /// <summary>An area with its left, top, right and bottom edges moved out by so many pixels (or in, if negative).</summary>
    public static Rect Adjusted(Rect r, int[] by) =>
        new(r.X - by[0], r.Y - by[1], Math.Max(4, r.Width + by[0] + by[2]), Math.Max(4, r.Height + by[1] + by[3]));

    /// <summary>What to cover in a recording as the project has it, or null if nothing.</summary>
    public static Covers? For(string raw, StudioProject p)
    {
        if (!p.HidePrivate && p.HideAreas.Count == 0) return null;
        return new Covers(p.HidePrivate ? PrivateMap.Load(raw) : null, p);
    }

    /// <summary>
    /// Makes sure a recording has been looked through before anything is made from it. If it can't be, this throws, and
    /// nothing is made: better no video than one that shows what it was asked to hide.
    /// </summary>
    public static void Prepare(string raw, StudioProject p, IProgress<double>? progress, CancellationToken cancel)
    {
        if (!p.HidePrivate || IsReady(raw, p)) return;
        PrivateScan.Run(raw, p.HideWords, progress, cancel).Save(PrivateMap.PathFor(raw));
        // What was turned off or adjusted belonged to the last look.
        p.HideOff.Clear();
        p.HideAdjust.Clear();
    }

    public static bool IsReady(string raw, StudioProject p) => PrivateMap.Load(raw) is { } m && m.Words == PrivateScan.Scramble(p.HideWords);

    /// <summary>The areas covered at a time in the recording, in its own pixels.</summary>
    public List<Rect> At(long time)
    {
        var list = new List<Rect>();
        if (_map is not null)
        {
            var i = _map.FrameAt(time);
            void Add(int k) { if (k >= 0 && k < _byFrame!.Length && _byFrame[k] is { } r) list.AddRange(r); }
            Add(i);
            // Not a time that was looked at. It should be impossible, but then what's covered either side is covered here.
            if (Math.Abs(_map.Times[i] - time) > 20000) { Add(i - 1); Add(i + 1); }
        }
        foreach (var a in _areas) if (a.At(time) is { } r) list.Add(r);
        return list;
    }

    /// <summary>Paints over the areas with one flat colour each, so there's nothing underneath to bring back.</summary>
    public void Apply(byte[] bgra, int w, int h, long time)
    {
        if (time < 0) return;
        var areas = At(time).Select(r =>
        {
            int l = Math.Clamp((int)Math.Floor(r.Left), 0, w), t = Math.Clamp((int)Math.Floor(r.Top), 0, h);
            return (L: l, T: t, R: Math.Clamp((int)Math.Ceiling(r.Right), l, w), B: Math.Clamp((int)Math.Ceiling(r.Bottom), t, h));
        }).Where(r => r.R > r.L && r.B > r.T).ToList();
        if (areas.Count == 0) return;
        // Areas that touch are one shape, so they get one colour.
        var group = Enumerable.Range(0, areas.Count).ToArray();
        for (var again = true; again;)
        {
            again = false;
            for (var i = 0; i < areas.Count; i++) for (var j = 0; j < i; j++)
            {
                if (group[i] == group[j] || areas[i].L > areas[j].R || areas[j].L > areas[i].R || areas[i].T > areas[j].B || areas[j].T > areas[i].B) continue;
                group[i] = group[j] = Math.Min(group[i], group[j]);
                again = true;
            }
        }
        var shades = areas.Select((r, i) => (Area: r, Group: group[i])).GroupBy(x => x.Group).ToDictionary(g => g.Key, g =>
            Colour(bgra, w, h, g.Min(x => x.Area.L), g.Min(x => x.Area.T), g.Max(x => x.Area.R), g.Max(x => x.Area.B)));
        var colours = group.Select(g => shades[g]).ToList();
        for (var i = 0; i < areas.Count; i++)
        {
            var r = areas[i];
            var span = System.Runtime.InteropServices.MemoryMarshal.Cast<byte, uint>(bgra.AsSpan());
            for (var y = r.T; y < r.B; y++) span.Slice(y * w + r.L, r.R - r.L).Fill(colours[i]);
        }
    }

    /// <summary>
    /// A shade that sits quietly in the picture but shows something was covered. It comes only from what's around the area,
    /// so it says nothing about what was in it.
    /// </summary>
    private static uint Colour(byte[] p, int w, int h, int l, int t, int r, int b)
    {
        List<byte> bs = new(), gs = new(), rs = new();
        void Take(int x, int y) { if (x < 0 || y < 0 || x >= w || y >= h) return; var i = (y * w + x) * 4; bs.Add(p[i]); gs.Add(p[i + 1]); rs.Add(p[i + 2]); }
        for (var x = l; x < r; x += 5) { Take(x, t - 2); Take(x, b + 1); }
        for (var y = t; y < b; y += 5) { Take(l - 2, y); Take(r + 1, y); }
        if (bs.Count == 0) return 0xFF808080;
        static int Middle(List<byte> v) { v.Sort(); return v[v.Count / 2] / 8 * 8; } // in steps, so it doesn't shimmer
        int cb = Middle(bs), cg = Middle(gs), cr = Middle(rs);
        var light = (cr * 2 + cg * 5 + cb) / 8 > 110;
        uint Shade(int v) => (uint)Math.Clamp(light ? v * 0.62 : v * 0.6 + 95, 0, 255);
        return 0xFF000000 | Shade(cr) << 16 | Shade(cg) << 8 | Shade(cb);
    }
}
