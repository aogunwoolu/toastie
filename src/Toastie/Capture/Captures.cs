using System;
using System.Collections.Specialized;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using static Toastie.Native;

namespace Toastie.Capture;

/// <summary>Every way of capturing, from the shortcut to the thumbnail. One capture at a time.</summary>
public sealed class Captures
{
    private readonly App _app;
    private bool _busy;

    public Captures(App app) => _app = app;
    private Settings S => _app.Settings;

    public async Task Area() => await Screenshot(windowMode: false);
    public async Task Window() => await Screenshot(windowMode: true);

    public async Task Screen()
    {
        await Run(async () =>
        {
            var m = MonitorAtCursor();
            if (!await Timer(m.Bounds)) return;
            using var _ = Clutter();
            await Settle();
            var px = ScreenGrab.Capture(m.Bounds, S.IncludeCursor);
            Deliver(px.ToBitmap(), "Screen");
        });
    }

    /// <summary>The same area as last time, straight away: for before and after, or a picture every hour.</summary>
    public async Task PreviousArea()
    {
        await Run(async () =>
        {
            var screens = Monitors();
            if (S.LastArea is not { Length: 4 } a || new RECT(a[0], a[1], a[2], a[3]) is var r && (r.Width < 2 || r.Height < 2 || !screens.Any(m => m.Bounds.Left < r.Right && m.Bounds.Right > r.Left && m.Bounds.Top < r.Bottom && m.Bounds.Bottom > r.Top)))
            {
                Notice.Show("There's no last area yet.", "Capture an area first, then this repeats it.");
                return;
            }
            if (!await Timer(r)) return;
            using var _ = Clutter();
            await Settle();
            Deliver(ScreenGrab.Capture(r, S.IncludeCursor).ToBitmap(), "Area");
        });
    }

    private async Task Screenshot(bool windowMode)
    {
        await Run(async () =>
        {
            if (!await Timer(MonitorAtCursor().Bounds)) return;
            using var clutter = Clutter();
            if (clutter is not null) await Settle();
            var sel = await Selector.Run(SelectPurpose.Screenshot, S, windowMode);
            if (sel is null) return;
            if (sel.Window == IntPtr.Zero && !sel.WholeScreen)
            {
                S.LastArea = new[] { sel.Rect.Left, sel.Rect.Top, sel.Rect.Right, sel.Rect.Bottom };
                S.Save();
            }

            if (sel.Window != IntPtr.Zero && S.WindowBackground != "Desktop")
            {
                // Ask the window to draw itself so overlapping windows don't show, then give it the new background.
                var own = ScreenGrab.CaptureWindow(sel.Window) ?? sel.Image!;
                var scale = MonitorOf(sel.Window).Scale;
                own.RoundCorners(8 * scale);
                var colour = (Color)ColorConverter.ConvertFromString(S.WindowBackgroundColour);
                Deliver(WindowBackdrop.Compose(own, S.WindowBackground, colour, S.WindowShadow, scale), sel.Title);
                return;
            }
            Deliver(sel.Image!.ToBitmap(), sel.Title.Length > 0 ? sel.Title : sel.WholeScreen ? "Screen" : "Area");
        });
    }

    public async Task Text()
    {
        await Run(async () =>
        {
            var sel = await Selector.Run(SelectPurpose.Text, S);
            if (sel?.Image is not { } img) return;
            await CopyText(img);
        });
    }

    /// <summary>Reads the text (and any QR codes) in an image and puts it on the clipboard.</summary>
    public static async Task CopyText(Pixels img)
    {
        var qr = TextReader.ReadQr(img);
        if (qr is not null)
        {
            if (!SetClipboardText(qr)) return;
            Notice.Show("Copied the QR code.", qr.Length > 80 ? qr[..80] + "…" : qr);
            return;
        }
        if (!TextReader.OcrAvailable)
        {
            Notice.Show("Couldn't read text.", "Windows has no text recognition for your language. Add one in Settings, Time and language, Language.");
            return;
        }
        var result = await TextReader.ReadAsync(img);
        if (result.Text.Length == 0)
        {
            Notice.Show("No text found in that area.");
            return;
        }
        if (TableReader.Find(result.Words) is { } table)
        {
            var data = new DataObject();
            data.SetText(TableReader.ToText(table), TextDataFormat.UnicodeText);
            data.SetData(DataFormats.Html, TableReader.ToClipboardHtml(table));
            try { Clipboard.SetDataObject(data, true); }
            catch (Exception ex) { App.Log(ex); Notice.Show("Couldn't copy to the clipboard.", "Another app is using it. Try again in a moment."); return; }
            Notice.Show($"Copied a table, {table[0].Length} columns by {table.Length} rows.", "Paste it into a spreadsheet and each value gets its own cell.", 5);
            return;
        }
        if (!SetClipboardText(result.Text)) return;
        var words = result.Words.Count;
        Notice.Show($"Copied {words} word{(words == 1 ? "" : "s")} from the screen.");
    }

    public async Task Scrolling()
    {
        await Run(async () =>
        {
            var sel = await Selector.Run(SelectPurpose.Scrolling, S);
            if (sel is null) return;
            var result = await ScrollCapture.Run(sel.Rect);
            if (result is not null) Deliver(result.ToBitmap(), "Scrolling capture");
        });
    }

    public async Task Record(bool gif)
    {
        if (_app.Recording is { } r) { await r.Stop(); return; }
        await Run(async () =>
        {
            var sel = await Selector.Run(SelectPurpose.Record, S);
            if (sel is null) return;
            await _app.StartRecording(sel, gif);
        });
    }

    private async Task Run(Func<Task> action)
    {
        if (_busy) return;
        _busy = true;
        _app.CloseFlyout();
        try { await action(); }
        catch (Exception ex) { Notice.Show("Couldn't capture.", ex.Message); App.Log(ex); }
        finally { _busy = false; }
    }

    private async Task<bool> Timer(RECT area)
    {
        if (S.TimerSeconds <= 0) return true;
        return await Countdown.Run(S.TimerSeconds, area, "Click to cancel.", takeKeyboard: false);
    }

    private DesktopClutter? Clutter() =>
        S.HideDesktopIcons || S.HideWallpaper ? DesktopClutter.Hide(S.HideDesktopIcons, S.HideWallpaper, Color.FromRgb(0xE9, 0xE9, 0xE9)) : null;

    /// <summary>Gives Windows a moment to repaint after menus or windows of ours have closed.</summary>
    private static Task Settle() => Task.Delay(120);

    // After a capture

    /// <summary>Copies, saves and shows a new screenshot, as Settings says.</summary>
    public void Deliver(BitmapSource bmp, string source)
    {
        var item = _app.History.AddScreenshot(bmp, source);
        Finish(item, bmp);
    }

    public void Finish(CaptureItem item, BitmapSource? bmp)
    {
        if (S.PlaySound) Sound.Shutter();
        if (item.Kind == CaptureKind.Screenshot)
        {
            if (S.SaveToFolder) SaveToFolder(item);
            if (S.CopyToClipboard && bmp is not null) CopyImage(item, bmp, quiet: true);
        }
        else if (S.SaveToFolder) SaveToFolder(item);

        _app.Index.Add(item, isNew: true);
        if (item.Kind == CaptureKind.Screenshot && S.OpenEditorStraightAway) { _app.OpenEditor(item); return; }
        if (S.ShowThumbnail) _app.Thumbnails.Add(item);
        else if (S.CopyToClipboard) Announcer.Say("Copied to the clipboard.");
    }

    public bool SaveToFolder(CaptureItem item, bool announce = false)
    {
        try
        {
            Directory.CreateDirectory(S.SaveFolder);
            var ext = item.Kind switch
            {
                CaptureKind.Screenshot => S.ImageFormat == "JPEG" ? ".jpg" : ".png",
                CaptureKind.Gif => ".gif",
                _ => ".mp4",
            };
            var name = (item.Kind == CaptureKind.Screenshot ? "Screenshot " : "Recording ") + item.Created.ToString("yyyy-MM-dd HH.mm.ss") + ext;
            // Saving an edited capture again replaces its own file. Anything else gets a name of its own, so two captures
            // in the same second both survive.
            var path = item.SavedTo is { } mine && File.Exists(mine) && Path.GetExtension(mine).Equals(ext, StringComparison.OrdinalIgnoreCase)
                       && string.Equals(Path.GetDirectoryName(mine), Path.GetFullPath(S.SaveFolder).TrimEnd('\\'), StringComparison.OrdinalIgnoreCase)
                ? mine : FreeName(Path.Combine(S.SaveFolder, name));
            if (item.Kind == CaptureKind.Screenshot && ext == ".jpg")
                Pixels.Save(Pixels.Load(item.File).ToBitmap(), path, "JPEG");
            else
                File.Copy(item.File, path, overwrite: true);
            item.SavedTo = path;
            _app.History.Update(item);
            if (announce) Notice.Show($"Saved to {Path.GetDirectoryName(Shorten(path))}.");
            return true;
        }
        catch (Exception ex)
        {
            Notice.Show("Couldn't save the capture.", $"{S.SaveFolder} isn't available. Choose another folder in Settings.");
            App.Log(ex);
            return false;
        }
    }

    /// <summary>The path itself, or with " (2)", " (3)" and so on if something is already there.</summary>
    public static string FreeName(string path)
    {
        var free = path;
        for (var n = 2; File.Exists(free); n++)
            free = Path.Combine(Path.GetDirectoryName(path)!, $"{Path.GetFileNameWithoutExtension(path)} ({n}){Path.GetExtension(path)}");
        return free;
    }

    public static string Shorten(string path)
    {
        var pictures = Environment.GetFolderPath(Environment.SpecialFolder.MyPictures);
        return path.StartsWith(pictures, StringComparison.OrdinalIgnoreCase) ? "Pictures" + path[pictures.Length..] : path;
    }

    /// <summary>
    /// Puts an image on the clipboard three ways: as a bitmap, as PNG (keeps transparency for apps that read it)
    /// and as a file, which is what chat apps and email take when you paste.
    /// </summary>
    public static void CopyImage(CaptureItem item, BitmapSource bmp, bool quiet = false)
    {
        try
        {
            var data = new DataObject();
            data.SetImage(Pixels.Flatten(bmp, Colors.White));
            using var png = new MemoryStream();
            var enc = new PngBitmapEncoder();
            enc.Frames.Add(BitmapFrame.Create(bmp));
            enc.Save(png);
            data.SetData("PNG", new MemoryStream(png.ToArray()));
            var files = new StringCollection { item.SavedTo ?? item.File };
            data.SetFileDropList(files);
            Clipboard.SetDataObject(data, true);
            if (!quiet) Notice.Show("Copied to the clipboard.");
        }
        catch (Exception ex)
        {
            Notice.Show("Couldn't copy to the clipboard.", "Another app is using it. Try again in a moment.");
            App.Log(ex);
        }
    }

    public static void CopyFile(string path)
    {
        try
        {
            Clipboard.SetFileDropList(new StringCollection { path });
            Notice.Show("Copied to the clipboard.", "Paste it into a chat, an email or a folder.");
        }
        catch { Notice.Show("Couldn't copy to the clipboard.", "Another app is using it. Try again in a moment."); }
    }

    /// <returns>False, having said so, if another app wouldn't let go of the clipboard.</returns>
    public static bool SetClipboardText(string text)
    {
        for (var i = 0; i < 5; i++)
        {
            try { Clipboard.SetText(text); return true; }
            catch { System.Threading.Thread.Sleep(40); }
        }
        Notice.Show("Couldn't copy to the clipboard.", "Another app is using it. Try again in a moment.");
        return false;
    }
}

/// <summary>The optional capture sound: a short, soft click made on the spot. No sound files are shipped.</summary>
public static class Sound
{
    private static byte[]? _wav;

    public static void Shutter()
    {
        try
        {
            _wav ??= Make();
            using var ms = new MemoryStream(_wav);
            new System.Media.SoundPlayer(ms).Play();
        }
        catch { }
    }

    private static byte[] Make()
    {
        const int rate = 44100;
        var n = rate * 70 / 1000;
        var samples = new short[n];
        var rnd = new Random(7);
        for (var i = 0; i < n; i++)
        {
            var t = (double)i / rate;
            var env = Math.Exp(-t * 90) + 0.6 * Math.Exp(-Math.Pow((t - 0.035) * 220, 2));
            var tone = Math.Sin(2 * Math.PI * 1800 * t) * 0.3 + (rnd.NextDouble() * 2 - 1) * 0.5;
            samples[i] = (short)(Math.Clamp(tone * env, -1, 1) * 9000);
        }
        using var ms = new MemoryStream();
        using var w = new BinaryWriter(ms);
        w.Write("RIFF"u8.ToArray()); w.Write(36 + n * 2); w.Write("WAVEfmt "u8.ToArray());
        w.Write(16); w.Write((short)1); w.Write((short)1); w.Write(rate); w.Write(rate * 2); w.Write((short)2); w.Write((short)16);
        w.Write("data"u8.ToArray()); w.Write(n * 2);
        foreach (var s in samples) w.Write(s);
        return ms.ToArray();
    }
}
