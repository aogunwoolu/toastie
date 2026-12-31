using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Windows;

namespace Toastie.Private;

/// <summary>Something private found in a picture. Key is its letters and digits only, to recognise it again.</summary>
public sealed record Detail(string Kind, string Key, string Text, Rect Area)
{
    /// <summary>For an email address, how much of the key comes before the @. A domain on its own isn't private.</summary>
    public int Name { get; init; }

    /// <summary>How far it could stretch either side before running into another word.</summary>
    public double From { get; init; } = double.NegativeInfinity;
    public double To { get; init; } = double.PositiveInfinity;

    public Detail Moved(double x, double y) => this with { Area = Rect.Offset(Area, x, y), From = From + x, To = To + x };
}

/// <summary>
/// Picks out private details from words read off the screen. This is for covering things up in recordings, so it's far
/// more forgiving of misreadings than <see cref="TextReader.FindPrivate"/>: covering something harmless costs little,
/// and leaving something private showing costs a lot.
/// </summary>
public static class Details
{
    /// <summary>What can be looked for, in the order it's shown.</summary>
    public static readonly string[] Kinds = { "Email address", "Card number", "Phone number", "Password or key", "Bank account", "IP address" };
    public const string Yours = "Your words";

    public const string Unread = "Text that couldn't be read";

    /// <summary>Stands for ink the reader said nothing about.</summary>
    internal const char Gap = '□';

    private const string D = "[0-9OoQlI|SsBøØeg□]"; // digits, and what the reader mistakes them for
    private const string W = @"[\w+\-'&□]";

    private static readonly (string Kind, Regex Pattern, int Digits)[] Patterns =
    {
        ("Email address", R($@"(?:(?<!\w)\w\s)?{W}+(?:\s?\.\s?{W}+)*[@©®]{W}{{2,}}(?:\s?[.,]\s?{W}+)*"), 0),
        ("Email address", R($@"{W}+(?:\s?\.\s?{W}+)*\s?@\s?{W}{{2,}}\s?[.,]\s?{W}{{2,}}(?:\s?[.,]\s?{W}+)*"), 0),
        ("Email address", R(@"[\w.+\-]{2,}[*&€][\w\-]{3,}(?:\s?[.,]\s?[\w\-]{2,})+"), 0), // the @ misread
        ("Email address", R(@"\w\S*(?:gmail|googlemail|outlook|hotmail|yahoo|icloud|proton|protonmail)\s?[.,]\s?(?:com|co|me|net|con|corn)\S*"), 0),
        ("Email address", R(@"[\w.+\-]*□\S*(?:\s?[.\-]\s?(?:co|com|org|net|uk|io|de|fr|eu|me|info))+(?!\w)"), 0), // the middle missed
        ("Card number", R($@"(?<!\d)(?:{D}{{4}}[ \-_]?){{3}}{D}{{0,7}}(?!\w)"), 8),
        ("Card number", R(@"(?<!\w)(?:\d{4}\s?□[\s\d]*\d{4}|\d{4}\s?\d{4}\s?□|□\s?\d{4}\s?\d{4})(?!\w)"), 8),
        ("Card number", R($@"(?<!\d){D}{{4}}[ \-_]?{D}{{6}}[ \-_]?{D}{{5}}(?!\w)"), 10),
        ("Bank account", R(@"(?<!\w)[A-Z]{2}\d{2}\s?(?:[A-Z0-9]{4}\s?){2,7}[A-Z0-9]{0,4}(?!\w)"), 8),
        ("Password or key", R(@"[s5S3prP]k[\s_\-](?:[l1I][i1lI]ve|test)[\s_\-]{0,2}[\w\-□]{6,}"), 0),
        ("Password or key", R(@"(?<!\w)(?:[s5S3]k|pk|rk|whsec)[\s_\-](?:[l1I][i1lI]ve|test|proj|ant)?[\s_\-]{0,2}[\w\-□]{6,}"), 0),
        ("Password or key", R(@"(?:gh[pousr][\s_][\w]{8,}|github[\s_]pat[\s_]\w+|xox[abeprs]\-[\w\-]{6,}|A[KS][Il1]A[A-Z0-9]{8,}|A[Il1]za[\w\-]{8,}|eyJ[\w\-.]{8,})"), 0),
        ("Password or key", R(@"(?:pass(?:word|code|phrase)|passwd|pwd|secret|api[ _\-]?key|access[ _]?key|token)\s?[:=]\s?(?<value>[^\s,;]{4,})", RegexOptions.IgnoreCase), 0),
        ("IP address", R(@"(?<![\d.])\d{1,3}(?:\s?[.,]\s?\d{1,3}){3}(?::\d+)?(?![\d])"), 4),
        ("IP address", R(@"(?<!\w)(?:192.{0,2}68|10[.,]|172[.,])[\d.,\sM_]{2,8}\d"), 6), // a dot missed
        ("IP address", R(@"(?<!\w)(?:[0-9a-f]{1,4}:){3,7}:?[0-9a-f]{1,4}(?!\w)", RegexOptions.IgnoreCase), 1),
        ("Phone number", R($@"(?:\+\s?\d|(?<![\d.])44\s(?=\d))(?:{D}|[\s().\-_]){{4,18}}{D}(?!\w)"), 5),
        ("Phone number", R($@"(?<![\d.,£$€])\(?[0OeøØ]{D}{{2,4}}\)?[\s\-_]?{D}{{3,4}}[\s\-_]?{D}{{3,4}}(?!\w)"), 6),
        ("Phone number", R(@"(?<![\w.])\(?\d{3}\)?[\s.\-]\s?\d{3}[\s.\-]\d{4}(?!\w)"), 10),
        ("Card number", R(@"(?<![\d+])[\d□](?:\s?[\d□]){11,24}(?!\d)"), 9), // read a digit at a time
    };
    private static Regex R(string p, RegexOptions o = RegexOptions.None) => new(p, o | RegexOptions.Compiled | RegexOptions.CultureInvariant);
    private static readonly Regex Token = R(@"[A-Za-z0-9_\-+/=]{20,}");

    private static readonly Regex Tail = R(@"(?:[\w.+\-]{2,}@|(?:\d{4}[ \-_]?){1,3})$"), Head = R(@"^(?:\d{4}[ \-_]?){1,3}(?!\d)");

    /// <summary>What's between two words: 0 nothing, 1 an underscore, 2 something unread, with the clear space either side of it.</summary>
    internal readonly record struct Between(int Kind, double Before, double After);

    /// <summary>One line as read, with which word each character came from.</summary>
    internal sealed record Line(string Text, int[] Word, IReadOnlyList<OcrWord> Words, double Pitch)
    {
        public Rect Area(int start, int length)
        {
            var r = Rect.Empty;
            for (var i = start; i < start + length; i++) if (Word[i] >= 0) r.Union(Words[Word[i]].Bounds);
            return r;
        }

        /// <summary>The edges of the words either side of a piece of it, where there's a real space between.</summary>
        public (double From, double To) Room(int start, int length)
        {
            var area = Area(start, length);
            double from = double.NegativeInfinity, to = double.PositiveInfinity;
            int a = start - 1, b = start + length;
            if (a > 0 && Word[a] < 0 && Word[a - 1] >= 0) from = (Words[Word[a - 1]].Bounds.Right + area.Left) / 2;
            if (b + 1 < Word.Length && Word[b] < 0 && Word[b + 1] >= 0) to = (Words[Word[b + 1]].Bounds.Left + area.Right) / 2;
            return (from, to);
        }
    }

    /// <summary>
    /// Puts words back into lines by where they are, not by how the reader grouped them: it often breaks a line in two when it
    /// misses a word. Pieces with no real space between them are joined back into one word.
    /// </summary>
    /// <param name="between">What's in the space between two words: nothing, an underscore, or something the reader missed.</param>
    internal static List<Line> Lines(IReadOnlyList<OcrWord> words, Func<Rect, Between>? between = null)
    {
        var rows = new List<List<OcrWord>>();
        foreach (var w in words.Where(w => w.Text.Length > 0 && w.Bounds.Width > 0).OrderBy(w => w.Bounds.X))
        {
            var row = rows.LastOrDefault(r =>
            {
                var last = r[^1].Bounds;
                var h = Math.Max(last.Height, w.Bounds.Height);
                var overlap = Math.Min(last.Bottom, w.Bounds.Bottom) - Math.Max(last.Top, w.Bounds.Top);
                return overlap > 0.5 * Math.Min(last.Height, w.Bounds.Height) && w.Bounds.Left - last.Right < h * 4 && w.Bounds.Left - last.Right > -h * 0.5;
            });
            if (row is null) rows.Add(new() { w }); else row.Add(w);
        }

        var lines = new List<Line>();
        foreach (var row in rows)
        {
            var h = row.Max(w => w.Bounds.Height);
            // In a fixed-width font even the letters of one word stand well apart.
            var pitches = row.Where(w => w.Text.Length >= 4).Select(w => w.Bounds.Width / w.Text.Length).ToList();
            var pitch = pitches.Count > 0 ? pitches.Average() : 0;
            var even = pitches.Count > 1 && pitches.All(p => Math.Abs(p - pitch) < pitch * (pitches.Count > 2 ? 0.07 : 0.035));
            var space = even ? pitch * 0.8 : h * 0.2;
            var text = new StringBuilder();
            var map = new List<int>();
            for (var i = 0; i < row.Count; i++)
            {
                if (i > 0 && row[i].Bounds.Left - row[i - 1].Bounds.Right is var gap && gap > h * 0.12)
                {
                    var top = Math.Min(row[i].Bounds.Top, row[i - 1].Bounds.Top);
                    var bottom = Math.Max(row[i].Bounds.Bottom, row[i - 1].Bounds.Bottom);
                    var what = between?.Invoke(new Rect(row[i - 1].Bounds.Right, top, gap, bottom - top)) ?? default;
                    if (what.Kind == 1) { text.Append('_'); map.Add(i); }
                    else if (what.Kind == 2)
                    {
                        if (what.Before >= space) { text.Append(' '); map.Add(-1); }
                        text.Append(Gap); map.Add(i);
                        if (what.After >= space) { text.Append(' '); map.Add(-1); }
                    }
                    else if (gap >= space) { text.Append(' '); map.Add(-1); }
                }
                foreach (var c in row[i].Text) { text.Append(c); map.Add(i); }
            }
            lines.Add(new Line(text.ToString(), map.ToArray(), row, even ? pitch : 0));
        }
        return lines;
    }

    public static List<Detail> Find(IReadOnlyList<OcrWord> words, IReadOnlyCollection<string>? yours = null) => Find(Lines(words), yours);

    internal static List<Detail> Find(List<Line> lines, IReadOnlyCollection<string>? yours)
    {
        var found = new List<Detail>();
        foreach (var line in lines)
        {
            foreach (var (kind, re, digits) in Patterns)
                foreach (Match m in re.Matches(line.Text))
                {
                    var g = m.Groups["value"] is { Success: true } v ? (Group)v : m;
                    if (digits > 0 && g.Value.Count(char.IsDigit) < digits) continue;
                    // Rows of circles and bars get read as noughts and ones.
                    if (kind is "Phone number" or "Card number" or "Bank account" && (g.Value.Where(char.IsDigit).Distinct().Count() < (kind == "Phone number" ? 3 : 2) || g.Value.Count(ch => ch is >= '2' and <= '9') < (kind == "Card number" ? 1 : 3))) continue;
                    if (kind == "Email address" && !g.Value.Any(char.IsLetter)) continue;
                    Add(kind, line, g.Index, g.Length);
                }
            foreach (Match m in Token.Matches(line.Text))
                if (m.Value.Count(char.IsDigit) >= 4 && m.Value.Count(char.IsLetter) >= 4) Add("Password or key", line, m.Index, m.Length);
            if (yours is not null)
                foreach (var y in yours) foreach (var (at, length) in Like(line, Key(y), wholeWords: true)) Add(Yours, line, at, length);
        }
        // Things that carry on over a line break.
        foreach (var a in lines)
        {
            var end = Tail.Match(a.Text);
            if (!end.Success) continue;
            var (box, tall) = (a.Area(0, a.Text.Length), a.Words.Max(w => w.Bounds.Height));
            var next = lines.Where(b => b != a && b.Words[0].Bounds.Top > box.Top + tall * 0.6 && b.Words[0].Bounds.Top < box.Bottom + tall * 1.6 && b.Words[0].Bounds.Left < box.Right && b.Words[^1].Bounds.Right > box.Left)
                .OrderBy(b => b.Words[0].Bounds.Top).FirstOrDefault();
            if (end.Value.Contains('@')) { Add("Email address", a, end.Index, end.Length); continue; }
            if (next is null || Head.Match(next.Text) is not { Success: true } start) continue;
            if ((end.Value + start.Value).Count(char.IsDigit) is < 12 or > 19) continue;
            Add("Card number", a, end.Index, end.Length);
            Add("Card number", next, start.Index, start.Length);
        }
        return found;

        void Add(string kind, Line line, int at, int length)
        {
            var area = line.Area(at, length);
            if (area.IsEmpty) return;
            var text = line.Text.Substring(at, length);
            // Two patterns often find the same thing; the first one names it.
            if (found.Any(f => { var both = Rect.Intersect(f.Area, area); return !both.IsEmpty && both.Width * both.Height > 0.9 * area.Width * area.Height; })) return;
            var at2 = kind == "Email address" ? text.IndexOfAny(new[] { '@', '©', '®' }) : -1;
            var (from, to) = line.Room(at, length);
            found.Add(new Detail(kind, Key(text), text, area) { Name = at2 > 0 ? Key(text[..at2]).Length : 0, From = from, To = to });
        }
    }

    /// <summary>Letters and digits only, with characters the reader confuses made the same.</summary>
    public static string Key(string text)
    {
        var b = new StringBuilder(text.Length);
        foreach (var c in text.ToLowerInvariant())
        {
            if (!char.IsLetterOrDigit(c)) continue;
            b.Append(c switch { 'o' or 'q' or 'ø' => '0', 'l' or 'i' or 'j' => '1', 's' => '5', 'b' => '8', 'z' => '2', 'g' => '9', _ => c });
        }
        return b.ToString();
    }

    /// <summary>
    /// Finds words in a line that are part of something already known to be private, even if only some of it was read or some
    /// of it was read wrongly.
    /// </summary>
    internal static List<(int At, int Length)> Like(Line line, string key, bool wholeWords = false, int name = 0)
    {
        var list = new List<(int, int)>();
        if (key.Length < 2) return list;
        // The line's own key, with where each character came from.
        var text = new StringBuilder();
        var from = new List<int>();
        for (var i = 0; i < line.Text.Length; i++) { var k = Key(line.Text[i].ToString()); if (k.Length == 1) { text.Append(k); from.Add(i); } }
        var s = text.ToString();
        if (wholeWords)
        {
            for (var i = s.IndexOf(key, StringComparison.Ordinal); i >= 0; i = s.IndexOf(key, i + 1, StringComparison.Ordinal))
            {
                var a = from[i];
                var b = from[i + key.Length - 1];
                if (a > 0 && char.IsLetterOrDigit(line.Text[a - 1]) && line.Word[a - 1] == line.Word[a] && key.Length < 5) continue; // part of a longer word
                list.Add((a, b - a + 1));
            }
            if (list.Count > 0 || key.Length < 6) return list;
        }
        var need = Math.Max(wholeWords ? 5 : 4, (int)Math.Ceiling(key.Length * (wholeWords ? 0.7 : 0.4)));
        // A few digits in common are easily a coincidence.
        if (key.All(char.IsDigit)) need = Math.Max(need, 6);
        if (s.Length < need) return list;
        // The longest run they share.
        var prev = new int[key.Length + 1];
        int best = 0, end = 0, start = 0;
        for (var i = 1; i <= s.Length; i++)
        {
            var row = new int[key.Length + 1];
            for (var j = 1; j <= key.Length; j++)
                if (s[i - 1] == key[j - 1]) { row[j] = prev[j - 1] + 1; if (row[j] > best) { best = row[j]; end = i; start = j - row[j]; } }
            prev = row;
        }
        if (best >= need && (name == 0 || start <= Math.Max(0, name - 3))) { var a = from[end - best]; var b = from[end - 1]; list.Add((a, b - a + 1)); }
        return list;
    }

    /// <summary>How alike two keys are, 0 to 1: the longest run they share over the shorter one.</summary>
    public static double Alike(string a, string b)
    {
        if (a.Length == 0 || b.Length == 0) return 0;
        var prev = new int[b.Length + 1];
        var best = 0;
        for (var i = 1; i <= a.Length; i++)
        {
            var row = new int[b.Length + 1];
            for (var j = 1; j <= b.Length; j++) if (a[i - 1] == b[j - 1]) best = Math.Max(best, row[j] = prev[j - 1] + 1);
            prev = row;
        }
        return best / (double)Math.Min(a.Length, b.Length);
    }

    /// <summary>What to call something in a list without showing it: the first letter or last digits.</summary>
    public static string Label(string kind, string text)
    {
        text = text.Trim();
        if (kind is "Card number" or "Phone number" or "Bank account" && text.Count(char.IsLetterOrDigit) >= 6)
            return "ending " + new string(text.Where(char.IsLetterOrDigit).TakeLast(kind == "Card number" ? 4 : 2).ToArray());
        if (kind == "Email address" && text.IndexOf('@') is > 0 and var at) return text[0] + "…@" + string.Concat(text[(at + 1)..].TrimStart().Take(1)) + "…";
        return text.Length > 0 ? text[..1] + "…" : "";
    }
}
