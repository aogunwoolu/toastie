using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Windows;
using System.Windows.Media.Imaging;

namespace Toastie.Editor;

/// <summary>An open document with its images, undo history and the renderer that draws it.</summary>
public sealed class Session
{
    private readonly List<string> _undo = new();
    private readonly List<string> _redo = new();
    private string _saved;

    public Document Doc { get; private set; }
    public Dictionary<string, BitmapSource> Images { get; } = new();
    public Renderer Renderer { get; }

    public bool CanUndo => _undo.Count > 0;
    public bool CanRedo => _redo.Count > 0;
    public bool Dirty => Doc.ToJson() != _saved;

    private Session(Document doc)
    {
        Doc = doc;
        Renderer = new Renderer(Images);
        _saved = doc.ToJson();
    }

    public static Session FromImage(BitmapSource bmp)
    {
        var s = new Session(new Document());
        s.Images["base"] = Pixels.At96(bmp);
        s.Doc.Shapes.Add(new ImageLayer { Image = "base", Base = true, Rect = new Rect(0, 0, bmp.PixelWidth, bmp.PixelHeight) });
        s._saved = s.Doc.ToJson();
        return s;
    }

    public static Session Open(CaptureItem item)
    {
        if (item.Project is { } p && File.Exists(p))
        {
            try { return Load(p); } catch { }
        }
        return FromImage(Pixels.Load(item.File).ToBitmap());
    }

    // Project files: a zip with document.json and the images as PNGs.

    public static Session Load(string path)
    {
        using var zip = ZipFile.OpenRead(path);
        var entry = zip.GetEntry("document.json") ?? throw new InvalidDataException("Not a Toastie project.");
        using var reader = new StreamReader(entry.Open());
        var s = new Session(Document.FromJson(reader.ReadToEnd()));
        foreach (var e in zip.Entries.Where(e => e.FullName.StartsWith("images/") && e.Name.EndsWith(".png")))
        {
            using var ms = new MemoryStream();
            using (var es = e.Open()) es.CopyTo(ms);
            ms.Position = 0;
            var dec = BitmapDecoder.Create(ms, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad);
            s.Images[Path.GetFileNameWithoutExtension(e.Name)] = Pixels.At96(dec.Frames[0]);
        }
        s._saved = s.Doc.ToJson();
        return s;
    }

    public void Save(string path)
    {
        var tmp = path + ".tmp";
        using (var fs = File.Create(tmp))
        using (var zip = new ZipArchive(fs, ZipArchiveMode.Create))
        {
            var doc = zip.CreateEntry("document.json", CompressionLevel.Fastest);
            using (var w = new StreamWriter(doc.Open())) w.Write(Doc.ToJson());
            foreach (var key in Doc.Layers.Select(l => l.Image).Distinct())
            {
                if (!Images.TryGetValue(key, out var bmp)) continue;
                // The PNG encoder needs a stream it can seek in, and a zip entry being written isn't one.
                var enc = new PngBitmapEncoder();
                enc.Frames.Add(BitmapFrame.Create(bmp));
                using var ms = new MemoryStream();
                enc.Save(ms);
                var e = zip.CreateEntry($"images/{key}.png", CompressionLevel.NoCompression);
                using var es = e.Open();
                ms.Position = 0;
                ms.CopyTo(es);
            }
        }
        File.Move(tmp, path, overwrite: true);
        MarkSaved();
    }

    public void MarkSaved() => _saved = Doc.ToJson();

    // Undo: whole-document snapshots. Documents are small (shapes, not pixels), so this is cheap and can't drift.

    /// <summary>Call before a change, so it can be undone.</summary>
    public void Checkpoint()
    {
        _undo.Add(Doc.ToJson());
        if (_undo.Count > 200) _undo.RemoveAt(0);
        _redo.Clear();
    }

    /// <summary>Forgets the last checkpoint, for a change that turned out not to happen (a click without a drag).</summary>
    public void DropCheckpoint()
    {
        if (_undo.Count > 0) _undo.RemoveAt(_undo.Count - 1);
    }

    public void Undo()
    {
        if (_undo.Count == 0) return;
        _redo.Add(Doc.ToJson());
        Doc = Document.FromJson(_undo[^1]);
        _undo.RemoveAt(_undo.Count - 1);
    }

    public void Redo()
    {
        if (_redo.Count == 0) return;
        _undo.Add(Doc.ToJson());
        Doc = Document.FromJson(_redo[^1]);
        _redo.RemoveAt(_redo.Count - 1);
    }

    /// <summary>Adds another image to the canvas, to the right of what's there, so captures can be combined.</summary>
    public ImageLayer AddImage(BitmapSource bmp, Point? at = null)
    {
        Checkpoint();
        var key = "img" + (Images.Count + 1) + "-" + Guid.NewGuid().ToString("N")[..6];
        Images[key] = Pixels.At96(bmp);
        var canvas = Doc.Canvas;
        var pos = at ?? new Point(canvas.Right + 24, canvas.Top);
        var layer = new ImageLayer { Image = key, Rect = new Rect(pos, new Size(bmp.PixelWidth, bmp.PixelHeight)) };
        var firstMark = Doc.Shapes.FindIndex(s => s is not ImageLayer);
        Doc.Shapes.Insert(firstMark < 0 ? Doc.Shapes.Count : firstMark, layer);
        return layer;
    }
}
