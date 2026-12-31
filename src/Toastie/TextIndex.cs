using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;

namespace Toastie;

/// <summary>
/// Reads the words in each screenshot with Windows' own text recognition, one at a time in the background, so the
/// history can be searched by what's in a picture and private details can be pointed out before it's shared.
/// Nothing leaves the PC; the words are kept in the history and go when the capture does.
/// </summary>
public sealed class TextIndex
{
    private readonly App _app;
    private readonly LinkedList<(CaptureItem Item, bool New)> _waiting = new();
    private bool _running;

    public TextIndex(App app) => _app = app;

    /// <summary>Captures still to be read.</summary>
    public int Waiting => _waiting.Count + (_running ? 1 : 0);

    /// <summary>A capture has been read (raised on the UI thread).</summary>
    public event Action? Read;

    public void Add(CaptureItem item, bool isNew)
    {
        if (item.IsVideo || !TextReader.OcrAvailable) return;
        if (!_app.Settings.SearchableText && !(isNew && _app.Settings.WarnPrivate)) return;
        // What was just captured goes first; older ones wait.
        if (isNew) _waiting.AddFirst((item, true)); else _waiting.AddLast((item, false));
        if (!_running) _ = Run();
    }

    /// <summary>Captures made before Toastie could do this.</summary>
    public async Task Backfill()
    {
        await Task.Delay(TimeSpan.FromSeconds(30)); // after start-up has settled
        if (!_app.Settings.SearchableText) return;
        foreach (var i in _app.History.Items.Where(i => !i.IsVideo && i.Text is null).OrderByDescending(i => i.Created).ToList()) Add(i, isNew: false);
    }

    private async Task Run()
    {
        _running = true;
        try
        {
            var unsaved = 0;
            while (_waiting.First is { } next)
            {
                var (item, isNew) = next.Value;
                _waiting.RemoveFirst();
                while (_app.Recording is not null) await Task.Delay(1000); // never compete with the video encoder
                if (_app.IsQuitting) return;
                if (!item.Exists) continue;
                try
                {
                    var file = item.File;
                    var ocr = await Task.Run(() => TextReader.ReadAsync(Pixels.Load(file)));
                    item.Text = _app.Settings.SearchableText ? ocr.Text.Length > 20000 ? ocr.Text[..20000] : ocr.Text : null;
                    if (isNew && _app.Settings.WarnPrivate)
                    {
                        var found = TextReader.FindPrivate(ocr).Where(f => TextReader.IsCertain(f.Kind)).ToList();
                        if (found.Count > 0) _app.Thumbnails.OfferToHide(item, found);
                    }
                }
                catch (Exception ex) { item.Text = ""; App.Log(ex); } // unreadable: don't try again every start
                if (++unsaved >= 10 || isNew || _waiting.Count == 0) { _app.History.SaveText(); unsaved = 0; }
                Read?.Invoke();
                if (!isNew) await Task.Delay(250);
            }
        }
        finally { _running = false; }
    }

    /// <summary>Pixelates areas of a capture and replaces it everywhere: history, saved file and clipboard. Undo it in the editor.</summary>
    public static bool Hide(App app, CaptureItem item, IReadOnlyList<Rect> areas)
    {
        try
        {
            var s = Editor.Session.Open(item);
            var (_, rect) = s.Renderer.Base(s.Doc);
            foreach (var a in areas)
                s.Doc.Shapes.Add(new Editor.BoxShape { Kind = Editor.BoxKind.Redact, Variant = 1, Width = 4, Rect = Rect.Offset(a, (Vector)rect.TopLeft) });
            var bmp = s.Renderer.Export(s.Doc);
            var project = History.PathFor(item.Id, ".toastie");
            s.Save(project); // first, so the original is safe before the picture changes
            Pixels.Save(bmp, item.File, "PNG");
            item.Project = project;
            item.Text = null;
            if (item.SavedTo is not null && !app.Captures.SaveToFolder(item)) return false;
            app.History.Update(item);
            if (app.Settings.CopyToClipboard) Capture.Captures.CopyImage(item, bmp, quiet: true);
            app.Index.Add(item, isNew: false);
            return true;
        }
        catch (Exception ex) { App.Log(ex); return false; }
    }
}