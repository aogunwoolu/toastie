using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;

namespace Toastie.Recording;

public sealed class Span2 { public double Start { get; set; } public double End { get; set; } }

public sealed class ZoomSpan
{
    public double Start { get; set; }
    public double End { get; set; }
    public double Scale { get; set; } = 2;
    /// <summary>Where to zoom, 0 to 1 across the recording. Null follows the pointer.</summary>
    public double? X { get; set; }
    public double? Y { get; set; }
}

/// <summary>
/// How a recording is turned into the finished video. Studio edits this; without Studio the defaults come from
/// Settings. Saved next to the recording, so edits can be changed again later.
/// </summary>
public sealed class StudioProject
{
    // Timeline, in seconds of the original recording
    public double In { get; set; }
    public double Out { get; set; } = -1;
    public List<Span2> Cuts { get; set; } = new();
    /// <summary>Points where the recording was split (S), dividing it into segments that can be cut.</summary>
    public List<double> Splits { get; set; } = new();
    public List<ZoomSpan> Zooms { get; set; } = new();

    // Frame
    /// <summary>"None", "Colour", "Gradient" or "Image".</summary>
    public string Background { get; set; } = "None";
    public string Gradient { get; set; } = "dusk";
    public bool Grain { get; set; } = true;
    public string Colour { get; set; } = "#4C7BA8";
    public string? Image { get; set; }
    public double Padding { get; set; }
    public double Radius { get; set; }
    public bool Shadow { get; set; }
    /// <summary>"Source", "16:9", "1:1", "9:16".</summary>
    public string Aspect { get; set; } = "Source";

    // Output
    public string Format { get; set; } = "MP4";
    /// <summary>Output height in pixels for MP4. 0 keeps the recording's size.</summary>
    public int Height { get; set; }
    public int GifFps { get; set; } = 15;
    public int GifWidth { get; set; } = 960;

    // Cursor
    public bool ShowCursor { get; set; } = true;
    public double CursorSize { get; set; } = 1;
    public bool SmoothCursor { get; set; }
    public bool ShowClicks { get; set; } = true;
    public bool MotionBlur { get; set; }

    // Zoom
    public bool ZoomOnClicks { get; set; }
    public double ZoomLevel { get; set; } = 1.8;

    // Camera
    public bool ShowCamera { get; set; } = true;
    /// <summary>"Circle" or "Rounded".</summary>
    public string CameraShape { get; set; } = "Circle";
    /// <summary>Camera height as a share of the video's height.</summary>
    public double CameraSize { get; set; } = 0.24;
    public string CameraCorner { get; set; } = "BottomRight";

    // Keystrokes
    public bool ShowKeys { get; set; }
    public string KeysPosition { get; set; } = "Bottom";

    // Audio
    public double SystemVolume { get; set; } = 1;
    public double MicVolume { get; set; } = 1;

    public static StudioProject FromSettings(Settings s, bool gif) => new()
    {
        Format = gif ? "GIF" : "MP4",
        GifWidth = s.GifMaxWidth,
        ShowCursor = s.RecordCursor,
        ShowClicks = s.ShowClicks,
        ShowKeys = s.ShowKeystrokes,
    };

    public static StudioProject Load(string path, Settings s, bool gif)
    {
        try { if (File.Exists(path)) return JsonSerializer.Deserialize<StudioProject>(File.ReadAllText(path)) ?? FromSettings(s, gif); }
        catch { }
        return FromSettings(s, gif);
    }

    public void Save(string path) => File.WriteAllText(path, JsonSerializer.Serialize(this, new JsonSerializerOptions { WriteIndented = true }));

    public StudioProject Copy() => JsonSerializer.Deserialize<StudioProject>(JsonSerializer.Serialize(this))!;

    /// <summary>The parts of the recording that are kept, in order: the in-to-out range minus the cuts.</summary>
    public List<(double Start, double End)> Kept(double length)
    {
        var end = Out < 0 ? length : Math.Min(Out, length);
        var list = new List<(double, double)> { (Math.Max(0, In), end) };
        foreach (var c in Cuts.OrderBy(c => c.Start))
        {
            var next = new List<(double, double)>();
            foreach (var (s, e) in list)
            {
                if (c.End <= s || c.Start >= e) { next.Add((s, e)); continue; }
                if (c.Start > s) next.Add((s, c.Start));
                if (c.End < e) next.Add((c.End, e));
            }
            list = next;
        }
        return list.Where(r => r.Item2 - r.Item1 > 0.02).ToList();
    }

    public double Length(double source) => Kept(source).Sum(r => r.End - r.Start);

    /// <summary>Maps a time in the finished video back to the original recording.</summary>
    public double ToSource(double t, double source)
    {
        foreach (var (s, e) in Kept(source))
        {
            if (t <= e - s) return s + t;
            t -= e - s;
        }
        var k = Kept(source);
        return k.Count > 0 ? k[^1].End : 0;
    }

    /// <summary>Maps a time in the original recording to the finished video (cut parts map to where the cut is).</summary>
    public double ToOutput(double t, double source)
    {
        var acc = 0.0;
        foreach (var (s, e) in Kept(source))
        {
            if (t < s) return acc;
            if (t <= e) return acc + t - s;
            acc += e - s;
        }
        return acc;
    }

    /// <summary>Zooms made automatically around clusters of clicks.</summary>
    public static List<ZoomSpan> ZoomsFromClicks(RecordingInfo info, double level)
    {
        var zooms = new List<ZoomSpan>();
        foreach (var c in info.Clicks.Where(c => c[3] == 0).OrderBy(c => c[0]))
        {
            var t = c[0];
            if (zooms.Count > 0 && t - zooms[^1].End < 1.5) { zooms[^1].End = t + 1.8; continue; }
            zooms.Add(new ZoomSpan { Start = Math.Max(0, t - 0.6), End = t + 1.8, Scale = level });
        }
        return zooms;
    }
}
