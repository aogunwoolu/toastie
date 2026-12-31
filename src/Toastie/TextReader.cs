using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices.WindowsRuntime;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Windows;
using WinImaging = Windows.Graphics.Imaging;
using WinOcr = Windows.Media.Ocr;

namespace Toastie;

public sealed record OcrWord(string Text, Rect Bounds, int Line);
public sealed record OcrResult(string Text, IReadOnlyList<OcrWord> Words);

/// <summary>
/// Reads text and QR codes in images with Windows' built-in OCR and ZXing. Everything runs on your PC.
/// Languages are the ones installed in Windows (Settings, Time and language, Language).
/// </summary>
public static class TextReader
{
    private static WinOcr.OcrEngine? _engine;

    public static bool OcrAvailable => Engine() is not null;

    private static WinOcr.OcrEngine? Engine()
    {
        if (_engine is not null) return _engine;
        try { _engine = WinOcr.OcrEngine.TryCreateFromUserProfileLanguages(); } catch { }
        return _engine;
    }

    public static IEnumerable<string> Languages()
    {
        try { return WinOcr.OcrEngine.AvailableRecognizerLanguages.Select(l => l.DisplayName); }
        catch { return Array.Empty<string>(); }
    }

    public static async Task<OcrResult> ReadAsync(Pixels image)
    {
        if (Engine() is not { } engine) return new OcrResult("", Array.Empty<OcrWord>());

        // Very large images are scaled down to what the engine accepts; small text is scaled up, which helps it a lot.
        var max = (double)WinOcr.OcrEngine.MaxImageDimension;
        var scale = Math.Min(max / image.Width, max / image.Height);
        // Lone digits and small text are often missed at their own size, so anything up to about a laptop screen is doubled.
        scale = Math.Min(scale, (long)image.Width * image.Height < 2_500_000 ? 2.0 : 1.0);
        var src = image;
        if (Math.Abs(scale - 1) > 0.01) src = Resize(image, scale);

        using var bitmap = WinImaging.SoftwareBitmap.CreateCopyFromBuffer(src.Data.AsBuffer(), WinImaging.BitmapPixelFormat.Bgra8,
            src.Width, src.Height, WinImaging.BitmapAlphaMode.Premultiplied);
        var result = await engine.RecognizeAsync(bitmap);

        var words = new List<OcrWord>();
        var text = new StringBuilder();
        var line = 0;
        foreach (var l in result.Lines)
        {
            foreach (var w in l.Words)
            {
                var r = w.BoundingRect;
                words.Add(new OcrWord(w.Text, new Rect(r.X / scale, r.Y / scale, r.Width / scale, r.Height / scale), line));
            }
            text.AppendLine(l.Text);
            line++;
        }
        return new OcrResult(text.ToString().Trim(), words);
    }

    public static string? ReadQr(Pixels image)
    {
        try
        {
            var source = new ZXing.RGBLuminanceSource(image.Data, image.Width, image.Height, ZXing.RGBLuminanceSource.BitmapFormat.BGRA32);
            var reader = new ZXing.BarcodeReaderGeneric { AutoRotate = true, Options = { TryHarder = true } };
            var results = reader.DecodeMultiple(source);
            return results is { Length: > 0 } ? string.Join("\n", results.Select(r => r.Text)) : null;
        }
        catch { return null; }
    }

    private static Pixels Resize(Pixels p, double scale)
    {
        var bmp = new System.Windows.Media.Imaging.TransformedBitmap(p.ToBitmap(), new System.Windows.Media.ScaleTransform(scale, scale));
        return Pixels.From(bmp);
    }

    // Private details: things you'd usually want hidden before sharing a screenshot.

    private static readonly (string Kind, Regex Pattern)[] Private =
    {
        ("email address", new Regex(@"^[\w.+-]+@[\w-]+(\.[\w-]+)+$", RegexOptions.Compiled)),
        ("IP address", new Regex(@"^(\d{1,3}\.){3}\d{1,3}(:\d+)?$", RegexOptions.Compiled)),
        ("key", new Regex(@"^(sk|pk|rk|ghp|gho|github_pat|xox[abpr]|AKIA|AIza|eyJ)[\w\-\.]{10,}$", RegexOptions.Compiled)),
        ("long token", new Regex(@"^[A-Za-z0-9_\-]{32,}$", RegexOptions.Compiled)),
        ("phone number", new Regex(@"^\+?\d[\d\s().-]{8,}\d$", RegexOptions.Compiled)),
    };

    /// <summary>Areas that look like emails, card numbers, IP addresses or API keys. Offered for hiding, never hidden silently.</summary>
    public static List<(string Kind, Rect Area)> FindPrivate(OcrResult ocr)
    {
        var found = new List<(string, Rect)>();
        foreach (var w in ocr.Words)
        {
            var t = w.Text.Trim(',', ';', ')', '(', '"', '\'');
            foreach (var (kind, re) in Private)
                if (re.IsMatch(t)) { found.Add((kind, Inflate(w.Bounds))); break; }
        }
        // Card numbers are usually split into groups of four words on one line.
        foreach (var line in ocr.Words.GroupBy(w => w.Line))
        {
            var groups = line.Where(w => Regex.IsMatch(w.Text, @"^\d{4}$")).ToList();
            for (var i = 0; i + 3 < groups.Count; i++)
            {
                var digits = string.Concat(groups.Skip(i).Take(4).Select(g => g.Text));
                if (!Luhn(digits)) continue;
                var r = groups[i].Bounds;
                for (var k = 1; k < 4; k++) r.Union(groups[i + k].Bounds);
                found.Add(("card number", Inflate(r)));
                i += 3;
            }
        }
        return found;
    }

    /// <summary>Kinds that are rarely a false alarm, worth pointing out without being asked.</summary>
    public static bool IsCertain(string kind) => kind is "email address" or "card number" or "key";

    private static Rect Inflate(Rect r)
    {
        // Room for tails and for letters the reader boxed a little tightly.
        var m = Math.Max(3, r.Height * 0.2);
        r.Inflate(m, m);
        return r;
    }

    private static bool Luhn(string digits)
    {
        var sum = 0;
        var alt = false;
        for (var i = digits.Length - 1; i >= 0; i--)
        {
            var n = digits[i] - '0';
            if (alt) { n *= 2; if (n > 9) n -= 9; }
            sum += n;
            alt = !alt;
        }
        return sum % 10 == 0;
    }
}
