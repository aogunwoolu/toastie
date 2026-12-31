using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Windows.Media.Imaging;

namespace Toastie;

public enum CaptureKind { Screenshot, Recording, Gif }

/// <summary>One capture in the history. Files live in the history folder until they're older than the limit.</summary>
public sealed class CaptureItem
{
    public string Id { get; set; } = "";
    public CaptureKind Kind { get; set; }
    public DateTime Created { get; set; }
    public int Width { get; set; }
    public int Height { get; set; }
    public double Seconds { get; set; }
    /// <summary>The finished file: a PNG for screenshots, an MP4 or GIF for recordings.</summary>
    public string File { get; set; } = "";
    /// <summary>For recordings: the untouched recording and its cursor, click and key log, which Studio edits.</summary>
    public string? Raw { get; set; }
    /// <summary>Editable project (annotations kept as objects), if it has been opened in the editor.</summary>
    public string? Project { get; set; }
    /// <summary>Where it was saved for you, if it was.</summary>
    public string? SavedTo { get; set; }
    public string? Link { get; set; }
    public string Source { get; set; } = "";
    /// <summary>Words read from the picture, for searching. Null until it has been read.</summary>
    public string? Text { get; set; }

    [JsonIgnore] public bool IsVideo => Kind != CaptureKind.Screenshot;
    [JsonIgnore] public bool Exists => System.IO.File.Exists(File);

    /// <summary>"Capture from 14:32, 1280 by 720": what a screen reader says for it.</summary>
    [JsonIgnore]
    public string Description => Kind == CaptureKind.Screenshot
        ? $"Screenshot from {Created:HH:mm}, {Width} by {Height}"
        : $"Recording from {Created:HH:mm}, {Format.Duration(Seconds)} long";

    public BitmapSource? Thumbnail(int maxWidth)
    {
        try
        {
            var path = Kind == CaptureKind.Screenshot ? File : Path.ChangeExtension(Raw ?? File, ".poster.png");
            if (!System.IO.File.Exists(path)) return null;
            var bmp = new BitmapImage();
            bmp.BeginInit();
            bmp.CacheOption = BitmapCacheOption.OnLoad;
            // IgnoreImageCache: WPF caches images by path, and an edited capture keeps its path.
            bmp.CreateOptions = BitmapCreateOptions.IgnoreColorProfile | BitmapCreateOptions.IgnoreImageCache;
            bmp.DecodePixelWidth = maxWidth;
            bmp.UriSource = new Uri(path);
            bmp.EndInit();
            bmp.Freeze();
            return bmp;
        }
        catch { return null; }
    }
}

public sealed class History
{
    private readonly List<CaptureItem> _items;

    public static string Folder =>
#if DEBUG
        Environment.GetEnvironmentVariable("TOASTIE_DATA") is { Length: > 0 } demo ? Path.Combine(demo, "history") :
#endif
        Path.Combine(StorePackage.DataFolder(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Toastie")), "History");
    private static string IndexPath => Path.Combine(Folder, "history.json");

    public event Action? Changed;

    public History()
    {
        Directory.CreateDirectory(Folder);
        try
        {
            _items = System.IO.File.Exists(IndexPath)
                ? JsonSerializer.Deserialize<List<CaptureItem>>(System.IO.File.ReadAllText(IndexPath)) ?? new()
                : new();
        }
        catch (Exception ex)
        {
            // Damaged: keep it aside, and list the pictures that are still in the folder rather than losing sight of them.
            App.Log(ex);
            try { System.IO.File.Move(IndexPath, $"{IndexPath}.{DateTime.Now:yyyyMMdd-HHmmss}.damaged", overwrite: true); } catch { }
            _items = Rebuild();
        }
        _items.RemoveAll(i => !i.Exists);
    }

    private static List<CaptureItem> Rebuild()
    {
        var items = new List<CaptureItem>();
        foreach (var f in Directory.EnumerateFiles(Folder, "*.png"))
        {
            var id = Path.GetFileNameWithoutExtension(f);
            if (!DateTime.TryParseExact(id, "yyyyMMdd-HHmmss-fff", null, System.Globalization.DateTimeStyles.None, out var created)) continue;
            try
            {
                using var fs = System.IO.File.OpenRead(f);
                var frame = BitmapDecoder.Create(fs, BitmapCreateOptions.DelayCreation, BitmapCacheOption.None).Frames[0];
                var project = PathFor(id, ".toastie");
                items.Add(new CaptureItem
                {
                    Id = id, Created = created, File = f, Width = frame.PixelWidth, Height = frame.PixelHeight, Source = "Screenshot",
                    Project = System.IO.File.Exists(project) ? project : null,
                });
            }
            catch { } // not a picture we can read
        }
        return items;
    }

    /// <summary>Recordings on disk that never reached the history, because Toastie or the PC stopped first.</summary>
    public List<string> UnfinishedRecordings()
    {
        var known = _items.Select(i => i.Id).ToHashSet();
        return Directory.EnumerateFiles(Folder, "*.raw.mp4").Where(f => !known.Contains(Path.GetFileName(f)[..^".raw.mp4".Length])).ToList();
    }

    public IReadOnlyList<CaptureItem> Items => _items;
    public int Count => _items.Count;
    public int Today => _items.Count(i => i.Created.Date == DateTime.Today);

    public IEnumerable<CaptureItem> Recent(int n) => _items.OrderByDescending(i => i.Created).Take(n);

    public CaptureItem? Find(string id) => _items.FirstOrDefault(i => i.Id == id);

    public static string NewId() => DateTime.Now.ToString("yyyyMMdd-HHmmss-fff");

    public static string PathFor(string id, string extension) => Path.Combine(Folder, id + extension);

    public CaptureItem AddScreenshot(BitmapSource bmp, string source)
    {
        var id = NewId();
        var file = PathFor(id, ".png");
        Pixels.Save(bmp, file, "PNG");
        var item = new CaptureItem
        {
            Id = id, Kind = CaptureKind.Screenshot, Created = DateTime.Now, File = file,
            Width = bmp.PixelWidth, Height = bmp.PixelHeight, Source = source,
        };
        _items.Add(item);
        Save();
        return item;
    }

    public void Add(CaptureItem item)
    {
        _items.Add(item);
        Save();
    }

    public void Update(CaptureItem item)
    {
        if (!_items.Contains(item)) _items.Add(item);
        Save();
    }

    public void Delete(CaptureItem item)
    {
        _items.Remove(item);
        foreach (var f in Files(item)) TryDelete(f);
        Save();
    }

    /// <summary>Removes captures older than the limit. Files you saved elsewhere are left alone.</summary>
    public void Prune(int days)
    {
        if (days <= 0) return;
        var cutoff = DateTime.Now.AddDays(-days);
        var old = _items.Where(i => i.Created < cutoff).ToList();
        foreach (var item in old)
        {
            _items.Remove(item);
            foreach (var f in Files(item)) TryDelete(f);
        }
        if (old.Count > 0) Save();
    }

    public void Clear()
    {
        foreach (var item in _items.ToList()) foreach (var f in Files(item)) TryDelete(f);
        _items.Clear();
        Save();
    }

    public long Bytes() =>
        new DirectoryInfo(Folder).EnumerateFiles("*", SearchOption.AllDirectories).Sum(f => f.Length);

    private static IEnumerable<string> Files(CaptureItem item)
    {
        if (item.File.StartsWith(Folder, StringComparison.OrdinalIgnoreCase)) yield return item.File;
        if (item.Raw is { } raw)
        {
            yield return raw;
            yield return Path.ChangeExtension(raw, ".json");
            yield return Path.ChangeExtension(raw, ".poster.png");
            yield return Path.ChangeExtension(raw, ".studio.json");
        }
        if (item.Project is { } p && p.StartsWith(Folder, StringComparison.OrdinalIgnoreCase)) yield return p;
    }

    private static void TryDelete(string path)
    {
        try { if (System.IO.File.Exists(path)) System.IO.File.Delete(path); } catch { }
    }

    private void Save()
    {
        Write();
        Changed?.Invoke();
    }

    /// <summary>Saves without telling the windows, for words read in the background.</summary>
    public void SaveText() => Write();

    private void Write()
    {
        try
        {
            var tmp = IndexPath + ".tmp";
            System.IO.File.WriteAllText(tmp, JsonSerializer.Serialize(_items, new JsonSerializerOptions { WriteIndented = true }));
            System.IO.File.Move(tmp, IndexPath, overwrite: true);
        }
        catch (Exception ex) { App.Log(ex); }
    }
}

public static class Format
{
    public static string Duration(double seconds)
    {
        var t = TimeSpan.FromSeconds(Math.Max(0, seconds));
        return t.TotalHours >= 1 ? t.ToString(@"h\:mm\:ss") : t.ToString(@"m\:ss");
    }

    /// <summary>"01:12" for the recording timer.</summary>
    public static string Timer(double seconds)
    {
        var t = TimeSpan.FromSeconds(Math.Max(0, seconds));
        return t.TotalHours >= 1 ? t.ToString(@"h\:mm\:ss") : t.ToString(@"mm\:ss");
    }

    /// <summary>"3 min 12 s".</summary>
    public static string Long(double seconds)
    {
        var t = TimeSpan.FromSeconds(Math.Round(Math.Max(0, seconds)));
        if (t.TotalMinutes < 1) return $"{t.Seconds} s";
        if (t.TotalHours < 1) return t.Seconds == 0 ? $"{t.Minutes} min" : $"{t.Minutes} min {t.Seconds} s";
        return $"{(int)t.TotalHours} h {t.Minutes} min";
    }

    public static string Size(int w, int h) => $"{w} × {h}";

    public static string Bytes(long b) => b switch
    {
        < 1024 * 1024 => $"{b / 1024.0:N0} KB",
        < 1024L * 1024 * 1024 => $"{b / 1024.0 / 1024.0:N1} MB",
        _ => $"{b / 1024.0 / 1024.0 / 1024.0:N2} GB",
    };

    public static string Hex(System.Windows.Media.Color c) => $"#{c.R:X2}{c.G:X2}{c.B:X2}";
}
