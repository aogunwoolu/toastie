using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Windows;
using Toastie;
using Toastie.Capture;
using Toastie.Recording;
using Xunit;

[assembly: CollectionBehavior(DisableTestParallelization = true)]

namespace Toastie.Tests;

internal static class Sandbox
{
    public static readonly string Dir = Path.Combine(Path.GetTempPath(), "toastie-tests-" + Guid.NewGuid().ToString("N"));

    /// <summary>Everything Toastie saves goes here, never to the real history or settings.</summary>
    [ModuleInitializer]
    internal static void Start() => Environment.SetEnvironmentVariable("TOASTIE_DATA", Dir);

    public static void Clean() { if (Directory.Exists(Dir)) Directory.Delete(Dir, true); Directory.CreateDirectory(History.Folder); }
    public static System.Windows.Media.Imaging.BitmapSource Picture(int w = 40, int h = 30) { var p = new Pixels(w, h); p.MakeOpaque(); return p.ToBitmap(); }
}

public class TableTests
{
    private static List<OcrWord> Grid(string[][] rows, double cell = 120, double height = 16)
    {
        var words = new List<OcrWord>();
        for (var y = 0; y < rows.Length; y++)
        for (var x = 0; x < rows[y].Length; x++)
        {
            var at = x * cell;
            foreach (var w in rows[y][x].Split(' ', StringSplitOptions.RemoveEmptyEntries)) { words.Add(new OcrWord(w, new Rect(at, y * 28 + (x % 2), w.Length * 8, height), y * 10 + x)); at += w.Length * 8 + 5; }
        }
        return words;
    }

    [Fact]
    public void Reads_cells_and_keeps_words_in_a_cell_together()
    {
        var t = TableReader.Find(Grid([["Item", "Qty", "Price"], ["Desk lamp", "2", "£38.00"], ["Chair", "1", "£120.00"]]));
        Assert.NotNull(t);
        Assert.Equal(["Desk lamp", "2", "£38.00"], t![1]);
        Assert.Equal("Item\tQty\tPrice\r\nDesk lamp\t2\t£38.00\r\nChair\t1\t£120.00", TableReader.ToText(t));
    }

    [Fact]
    public void Leaves_a_gap_where_a_cell_is_empty()
    {
        var t = TableReader.Find(Grid([["Item", "Qty", "Price"], ["Lamp", "", "£38"], ["Chair", "1", "£120"]]));
        Assert.Equal(["Lamp", "", "£38"], t![1]);
    }

    [Fact]
    public void A_paragraph_is_not_a_table()
    {
        var words = new List<OcrWord>();
        for (var y = 0; y < 6; y++) { double x = 0; foreach (var w in "the quick brown fox jumps over the lazy dog".Split(' ')) { words.Add(new OcrWord(w, new Rect(x, y * 24, w.Length * 8, 16), y)); x += w.Length * 8 + 5; } }
        Assert.Null(TableReader.Find(words));
    }

    [Theory]
    [InlineData("f420.oo", "£420.00")]
    [InlineData("El 36.50", "£136.50")]
    [InlineData("f58.OO", "£58.00")]
    [InlineData("£1,240.00", "£1,240.00")]
    [InlineData("38.oo", "38.00")]
    [InlineData("Oslo", "Oslo")]
    [InlineData("f.oo", "f.oo")]
    [InlineData("v1.10", "v1.10")]
    [InlineData("Ill.oo", "Ill.oo")] // no real digit: not a price
    [InlineData("12:30", "12:30")]
    public void Puts_misread_prices_right_and_nothing_else(string read, string expected)
    {
        var before = System.Globalization.CultureInfo.CurrentCulture;
        try { System.Globalization.CultureInfo.CurrentCulture = new("en-GB"); if (System.Globalization.RegionInfo.CurrentRegion.CurrencySymbol == "£" || !expected.Contains('£') || read[0] == '£') Assert.Equal(expected, TableReader.Amount(read)); }
        finally { System.Globalization.CultureInfo.CurrentCulture = before; }
    }

    [Fact] public void A_list_is_not_a_table() => Assert.Null(TableReader.Find(Grid([["Milk"], ["Bread"], ["Eggs"], ["Butter"], ["Tea"]])));

    [Fact]
    public void Clipboard_html_offsets_point_at_the_table()
    {
        var html = TableReader.ToClipboardHtml([["Café", "<b>"], ["£5", "&"]]);
        var bytes = System.Text.Encoding.UTF8.GetBytes(html);
        int At(string k) => int.Parse(html.Split(k + ":")[1][..10]);
        var part = System.Text.Encoding.UTF8.GetString(bytes[At("StartFragment")..At("EndFragment")]);
        Assert.Equal("<table><tr><td>Caf&#233;</td><td>&lt;b&gt;</td></tr><tr><td>&#163;5</td><td>&amp;</td></tr></table>", part);
        Assert.Equal(bytes.Length, At("EndHTML"));
    }
}

public class PrivateDetailTests
{
    private static List<string> Kinds(string line)
    {
        double x = 0;
        var words = line.Split(' ').Select(w => { var r = new OcrWord(w, new Rect(x, 0, w.Length * 8, 16), 0); x += w.Length * 8 + 5; return r; }).ToList();
        return TextReader.FindPrivate(new OcrResult(line, words)).Select(f => f.Kind).ToList();
    }

    [Theory]
    [InlineData("Write to robin.hale@example.com today", "email address")]
    [InlineData("4242 4242 4242 4242", "card number")]
    [InlineData("key sk-abcdefghijklmnopqrstuvwx", "key")]
    public void Finds(string line, string kind) => Assert.Contains(kind, Kinds(line));

    [Theory]
    [InlineData("Invoice 2026-12-31 total 1,240.00")]
    [InlineData("1234 5678 9012 3456")] // fails the check digit
    [InlineData("Meet @robin at 14:30")]
    public void Leaves_ordinary_text_alone(string line) => Assert.DoesNotContain(Kinds(line), TextReader.IsCertain);
}

/// <summary>Whatever is hidden has to stay hidden, at any size of text. Checked by trying to read it back.</summary>
public class HidingTests
{
    [Theory]
    [InlineData(14, 0)] [InlineData(14, 1)] [InlineData(14, 2)]
    [InlineData(28, 0)] [InlineData(28, 1)] [InlineData(28, 2)]
    [InlineData(60, 0)] [InlineData(60, 1)] [InlineData(60, 2)]
    [InlineData(110, 0)] [InlineData(110, 1)] [InlineData(110, 2)]
    public async System.Threading.Tasks.Task Hidden_text_cannot_be_read_back(double size, int variant)
    {
        if (!TextReader.OcrAvailable) return;
        const string secret = "4242 4242 4242 4242";
        var text = new System.Windows.Media.FormattedText(secret, System.Globalization.CultureInfo.InvariantCulture, FlowDirection.LeftToRight, new System.Windows.Media.Typeface("Segoe UI"), size, System.Windows.Media.Brushes.Black, 1);
        var dv = new System.Windows.Media.DrawingVisual();
        int w = (int)text.Width + 80, h = (int)text.Height + 80;
        using (var dc = dv.RenderOpen()) { dc.DrawRectangle(System.Windows.Media.Brushes.White, null, new Rect(0, 0, w, h)); dc.DrawText(text, new Point(40, 40)); }
        var s = Editor.Session.FromImage(Pixels.Render(dv, w, h));
        Assert.Contains("4242", (await TextReader.ReadAsync(Pixels.From(s.Renderer.Export(s.Doc)))).Text); // readable to begin with

        s.Doc.Shapes.Add(new Editor.BoxShape { Kind = Editor.BoxKind.Redact, Variant = variant, Width = 4, Rect = new Rect(36, 36, text.Width + 8, text.Height + 8) });
        var after = Pixels.From(s.Renderer.Export(s.Doc));
        var read = (await TextReader.ReadAsync(after)).Text;
        Assert.DoesNotContain("42", read);
        if (variant != 2) return;
        // Covered means one flat colour, with nothing left to work back from.
        var inside = Enumerable.Range(44, w - 88).SelectMany(x => Enumerable.Range(44, h - 88).Select(y => after.At(x, y))).Distinct();
        Assert.Single(inside);
    }
}

public class HistoryTests
{
    [Fact]
    public void A_damaged_list_is_rebuilt_from_the_pictures()
    {
        Sandbox.Clean();
        var h = new History();
        var id = h.AddScreenshot(Sandbox.Picture(), "one").Id;
        File.WriteAllText(Path.Combine(History.Folder, "history.json"), "{ not json");
        var again = new History();
        Assert.Equal(id, Assert.Single(again.Items).Id);
        Assert.Equal(40, again.Items[0].Width);
        Assert.Contains(Directory.GetFiles(History.Folder), f => f.EndsWith(".damaged"));
    }

    [Fact]
    public void Search_needs_every_word_in_any_order()
    {
        var i = new CaptureItem { Text = "Invoice 1042\nTotal £38", Source = "Outlook", Created = new DateTime(2026, 12, 31) };
        Assert.True(HistoryWindow.Matches(i, "total invoice"));
        Assert.True(HistoryWindow.Matches(i, "outlook december"));
        Assert.False(HistoryWindow.Matches(i, "invoice receipt"));
        Assert.False(HistoryWindow.Matches(new CaptureItem(), "invoice")); // not read yet
    }

    [Fact]
    public void Two_captures_in_the_same_second_keep_their_own_files()
    {
        Sandbox.Clean();
        var p = Path.Combine(Sandbox.Dir, "Screenshot 2026-12-31 11.04.00.png");
        Assert.Equal(p, Captures.FreeName(p));
        File.WriteAllText(p, "");
        Assert.Equal(p.Replace(".png", " (2).png"), Captures.FreeName(p));
    }

    [Fact]
    public void A_failed_save_leaves_the_old_picture()
    {
        Sandbox.Clean();
        var p = Path.Combine(Sandbox.Dir, "a.png");
        Pixels.Save(Sandbox.Picture(), p, "PNG");
        var before = File.ReadAllBytes(p);
        using (File.Open(p, FileMode.Open, FileAccess.Read, FileShare.None)) Assert.ThrowsAny<Exception>(() => Pixels.Save(Sandbox.Picture(90, 90), p, "PNG"));
        Assert.Equal(before, File.ReadAllBytes(p));
        Assert.False(File.Exists(p + ".tmp"));
    }
}

public class RecordingTests
{
    /// <summary>A still, silent screen makes a tiny file, which Windows couldn't move around in while it was crash-proof.</summary>
    [Theory]
    [InlineData(false, 0, 30)]
    [InlineData(false, 0, 60)]
    [InlineData(false, 0, 180)]
    [InlineData(true, 0, 180)]
    [InlineData(false, 1, 180)]
    [InlineData(true, 2, 300)]
    public void Every_kind_of_recording_can_be_read_from_any_point(bool moving, int tracks, int frames)
    {
        Sandbox.Clean();
        const int w = 640, h = 360, fps = 30;
        var raw = History.PathFor("20261231-110400-002", ".raw.mp4");
        using (var writer = new VideoWriter(raw, w, h, fps, tracks, 8_000_000, crashProof: true))
        {
            var px = new byte[w * h * 4];
            var sound = new short[3200];
            for (var i = 0; i < frames; i++)
            {
                for (var k = 0; k < px.Length; k += 4) { px[k] = (byte)(moving ? i + k / 2560 : 90); px[k + 3] = 255; }
                writer.WriteVideo(px, i * Media.Second / fps);
                for (var t = 0; t < tracks; t++) writer.WriteAudio(t, sound, sound.Length, (long)i * 1600 * Media.Second / VideoWriter.AudioRate);
            }
            writer.Finish();
        }

        void ReadsFromAnywhere(double slack)
        {
            var frame = new byte[w * h * 4];
            using var video = new VideoReader(raw);
            foreach (var at in new[] { 0, frames / 2, 0, frames - 5, 3 })
            {
                var want = at * Media.Second / fps;
                video.Seek(want);
                long time;
                do time = video.ReadFrame(frame); while (time >= 0 && time < want - Media.Second / fps / 2);
                Assert.InRange(time, want - Media.Second / fps, want + (long)(slack * Media.Second));
            }
        }

        Assert.True(Mp4.IsInPieces(raw));
        ReadsFromAnywhere(0.3); // as a crash would leave it, with Windows' own rough times
        Assert.True(Mp4.MakeOrdinary(raw, Enumerable.Range(0, frames - 7).Select(i => i / (double)fps).ToList())); // the last few weren't noted

        Assert.False(Mp4.IsInPieces(raw));
        ReadsFromAnywhere(2.0 / fps);
        Assert.Equal(tracks, VideoReader.AudioTracks(raw));
        using var after = new VideoReader(raw);
        // Every frame is still there, ending when it should. The length written in the file is looser: encoders pad the sound.
        var all = new byte[w * h * 4];
        var (count, last) = (0, 0L);
        for (long time; (time = after.ReadFrame(all)) >= 0; count++)
        {
            Assert.InRange(time, count * Media.Second / fps - 20000, count * Media.Second / fps + 20000); // within 2 ms of when it was recorded
            last = time;
        }
        Assert.Equal(frames, count);
        Assert.InRange(last, (frames - 2) * Media.Second / fps, frames * Media.Second / fps);
        Assert.InRange(after.Duration / (double)Media.Second, frames / 30.0 - 0.1, frames / 30.0 + 0.5);
    }

    [Fact]
    public void A_recording_that_was_never_finished_can_still_be_read()
    {
        Sandbox.Clean();
        const int w = 640, h = 360, fps = 30;
        var raw = History.PathFor("20261231-110400-000", ".raw.mp4");
        var copy = History.PathFor("20261231-110400-001", ".raw.mp4");
        var writer = new VideoWriter(raw, w, h, fps, 2, 4_000_000, crashProof: true);
        var px = new byte[w * h * 4];
        var sound = new short[3200];
        for (var i = 0; i < 180; i++)
        {
            for (var k = 0; k < px.Length; k += 4) { px[k] = (byte)(i + k / 2560); px[k + 3] = 255; }
            writer.WriteVideo(px, i * Media.Second / fps);
            for (var t = 0; t < 2; t++) writer.WriteAudio(t, sound, sound.Length, (long)i * 1600 * Media.Second / VideoWriter.AudioRate);
        }
        System.Threading.Thread.Sleep(500);
        // What a crash leaves behind: the file as it is now, without Finish.
        using (var from = new FileStream(raw, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete)) using (var to = File.Create(copy)) from.CopyTo(to);
        writer.Dispose();

        var info = (RecordingInfo)typeof(Recorder).GetMethod("Examine", BindingFlags.NonPublic | BindingFlags.Static)!.Invoke(null, [copy, Path.ChangeExtension(copy, ".json")])!;
        Assert.Equal((w, h), (info.Width, info.Height));
        Assert.InRange(info.Seconds, 3, 6.1);
        Assert.Contains(copy, new History().UnfinishedRecordings());
    }
}