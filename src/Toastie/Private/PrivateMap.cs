using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Windows;

namespace Toastie.Private;

/// <summary>One private detail in a recording, everywhere it appears.</summary>
public sealed class Found
{
    public string Id { get; set; } = "";
    public string Kind { get; set; } = "";
    /// <summary>Enough to tell it from the others in a list, without showing it.</summary>
    public string Label { get; set; } = "";
    /// <summary>First frame, last frame, x, y, width, height, in the recording's own pixels.</summary>
    public List<int[]> Runs { get; set; } = new();
}

/// <summary>
/// Where the private details are in a recording, frame by frame. Saved next to the recording. It says where things are
/// and what sort they are, never what they said.
/// </summary>
public sealed class PrivateMap
{
    public const int Current = 1;
    public int Version { get; set; } = Current;
    public int Width { get; set; }
    public int Height { get; set; }
    /// <summary>The words of your own this was made with, scrambled, to know when it's out of date.</summary>
    public string Words { get; set; } = "";
    /// <summary>When each frame is shown, in 100 ns units, as read back from the recording.</summary>
    public List<long> Times { get; set; } = new();
    public List<Found> Items { get; set; } = new();

    public static string PathFor(string raw) => Path.ChangeExtension(raw, ".private.json");

    public void Save(string path)
    {
        File.WriteAllText(path + ".tmp", JsonSerializer.Serialize(this));
        File.Move(path + ".tmp", path, overwrite: true);
    }

    /// <summary>The saved map, or null if there isn't one or it can't be used for this recording.</summary>
    public static PrivateMap? Load(string raw)
    {
        try
        {
            var path = PathFor(raw);
            if (!File.Exists(path) || JsonSerializer.Deserialize<PrivateMap>(File.ReadAllText(path)) is not { Version: Current } map) return null;
            return map.Times.Count > 0 ? map : null;
        }
        catch { return null; }
    }

    /// <summary>The frame shown at a time: the last one that starts at or before it.</summary>
    public int FrameAt(long time)
    {
        var i = Times.BinarySearch(time);
        if (i < 0) i = ~i - 1;
        // Times are the same whenever the file is read; allow a little for rounding all the same.
        if (i + 1 < Times.Count && Times[i + 1] - time < 5000) i++;
        return Math.Clamp(i, 0, Math.Max(0, Times.Count - 1));
    }

    public static IEnumerable<Rect> At(Found f, int frame)
    {
        foreach (var r in f.Runs)
            if (r[0] <= frame && r[1] >= frame) yield return new Rect(r[2], r[3], r[4], r[5]);
    }
}
