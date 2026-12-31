using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Text;

namespace Toastie;

/// <summary>
/// Finds a table in recognised text from where the words sit, so it can be pasted into a spreadsheet as cells.
/// Paragraphs, lists and single columns aren't tables and come back as null.
/// </summary>
public static class TableReader
{
    public static string[][]? Find(IReadOnlyList<OcrWord> words)
    {
        if (words.Count < 4) return null;
        var heights = words.Select(w => w.Bounds.Height).OrderBy(h => h).ToList();
        var line = heights[heights.Count / 2];
        if (line <= 0) return null;

        // Rows: words whose middles are level. The recogniser's own lines can't be used, as it often reads each cell as a line.
        var rows = new List<List<OcrWord>>();
        double middle = 0;
        foreach (var w in words.OrderBy(w => w.Bounds.Y + w.Bounds.Height / 2))
        {
            var y = w.Bounds.Y + w.Bounds.Height / 2;
            if (rows.Count == 0 || y - middle > line * 0.6) { rows.Add(new()); middle = y; }
            else middle = (middle * rows[^1].Count + y) / (rows[^1].Count + 1);
            rows[^1].Add(w);
        }
        if (rows.Count < 2) return null;

        // Cells: words closer than a gap that's clearly wider than a space.
        var cells = rows.Select(r =>
        {
            var list = new List<(double Left, double Right, string Text)>();
            foreach (var w in r.OrderBy(w => w.Bounds.X))
            {
                if (list.Count > 0 && w.Bounds.X - list[^1].Right < line * 1.2)
                    list[^1] = (list[^1].Left, Math.Max(list[^1].Right, w.Bounds.Right), list[^1].Text + " " + w.Text);
                else list.Add((w.Bounds.X, w.Bounds.Right, w.Text));
            }
            return list;
        }).ToList();

        // Leave out a title above or a note below: rows with one cell at either end.
        while (cells.Count > 0 && cells[0].Count < 2) cells.RemoveAt(0);
        while (cells.Count > 0 && cells[^1].Count < 2) cells.RemoveAt(cells.Count - 1);
        if (cells.Count < 2) return null;

        // Columns: cells that overlap from side to side, whichever row they're in.
        var columns = new List<(double Left, double Right)>();
        foreach (var c in cells.SelectMany(r => r).OrderBy(c => c.Left))
        {
            if (columns.Count > 0 && c.Left < columns[^1].Right) columns[^1] = (columns[^1].Left, Math.Max(columns[^1].Right, c.Right));
            else columns.Add((c.Left, c.Right));
        }
        if (columns.Count < 2 || cells.Count * columns.Count < 6) return null;

        var table = cells.Select(r => columns.Select(col =>
            string.Join(" ", r.Where(c => c.Left < col.Right && c.Right > col.Left).Select(c => c.Text))).ToArray()).ToArray();
        foreach (var r in table) for (var i = 0; i < r.Length; i++) r[i] = Amount(r[i]);
        // Mostly filled in, or it's a page layout that happens to have gaps.
        var filled = table.Sum(r => r.Count(c => c.Length > 0));
        return filled >= table.Length * columns.Count * 0.6 ? table : null;
    }

    private static readonly System.Text.RegularExpressions.Regex Price =
        new(@"^([£€$fFE]?)([\dlIOo]{1,3}(?:[,]?[\dlIOo]{3})*|[\dlIOo]+)\.([\dOo]{2})$", System.Text.RegularExpressions.RegexOptions.Compiled);

    /// <summary>
    /// Puts right the usual misreadings in a price, such as "f420.oo" for £420.00. Only cells that have the shape of an
    /// amount with two decimals and at least one real digit are touched; everything else is left exactly as read.
    /// </summary>
    public static string Amount(string cell)
    {
        var m = Price.Match(cell.Replace(" ", ""));
        if (!m.Success || !m.Groups[2].Value.Any(char.IsDigit)) return cell;
        static string Digits(string s) => s.Replace('l', '1').Replace('I', '1').Replace('O', '0').Replace('o', '0');
        var sign = m.Groups[1].Value;
        if (sign is "f" or "F" or "E")
        {
            // A pound or euro sign read as a letter. Which one it was depends on where you are; elsewhere, leave it.
            var local = System.Globalization.RegionInfo.CurrentRegion.CurrencySymbol;
            if (local is not ("£" or "€")) return cell;
            sign = local;
        }
        return sign + Digits(m.Groups[2].Value) + "." + Digits(m.Groups[3].Value);
    }

    /// <summary>One row per line with tabs between cells: what spreadsheets read as plain text.</summary>
    public static string ToText(string[][] table) =>
        string.Join("\r\n", table.Select(r => string.Join("\t", r.Select(c => c.Replace('\t', ' ')))));

    /// <summary>An HTML table in the clipboard's own format, for documents and email.</summary>
    public static string ToClipboardHtml(string[][] table)
    {
        var body = "<table>" + string.Concat(table.Select(r => "<tr>" + string.Concat(r.Select(c => $"<td>{WebUtility.HtmlEncode(c)}</td>")) + "</tr>")) + "</table>";
        const string start = "<html><body><!--StartFragment-->", end = "<!--EndFragment--></body></html>";
        const string header = "Version:0.9\r\nStartHTML:{0:D10}\r\nEndHTML:{1:D10}\r\nStartFragment:{2:D10}\r\nEndFragment:{3:D10}\r\n";
        var head = Encoding.UTF8.GetByteCount(string.Format(header, 0, 0, 0, 0));
        var from = head + Encoding.UTF8.GetByteCount(start);
        var to = from + Encoding.UTF8.GetByteCount(body);
        return string.Format(header, head, to + Encoding.UTF8.GetByteCount(end), from, to) + start + body + end;
    }
}