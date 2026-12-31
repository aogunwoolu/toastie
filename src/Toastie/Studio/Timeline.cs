using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Toastie.Recording;

namespace Toastie.Studio;

/// <summary>
/// The timeline: a ruler, the video track (with frame thumbnails, cuts hatched), the zoom track and the
/// sound's waveform. Times are in seconds of the original recording. Monochrome throughout.
/// </summary>
public sealed class Timeline : FrameworkElement
{
    private const double Ruler = 26, VideoTop = 34, VideoHeight = 40, ZoomTop = 82, ZoomHeight = 24, AudioTop = 114, AudioHeight = 24, Side = 16;

    public StudioProject Project { get; set; } = new();
    public double Length { get; set; } = 1;
    public double Playhead { get; private set; }
    public List<(double Time, BitmapSource Image)> Thumbs { get; } = new();
    public float[]? Peaks { get; set; }

    /// <summary>Selected segment (index into Segments) or zoom (index into Zooms).</summary>
    public int SelectedSegment { get; private set; } = -1;
    public int SelectedZoom { get; private set; } = -1;

    public event Action<double>? Seek;
    public event Action? Editing;   // before a change, for undo
    public event Action? Changed;   // after a change
    public event Action? SelectionChanged;

    private enum Drag { None, Playhead, In, Out, ZoomMove, ZoomStart, ZoomEnd }
    private Drag _drag;
    private double _grab;
    private bool _edited;
    private static readonly Typeface Ui = new(SystemFonts.MessageFontFamily, FontStyles.Normal, FontWeights.Normal, FontStretches.Normal);

    public Timeline()
    {
        Height = AudioTop + AudioHeight + 10;
        Focusable = true;
        FocusVisualStyle = null;
        System.Windows.Automation.AutomationProperties.SetName(this, "Timeline");
    }

    private double Width0 => Math.Max(1, ActualWidth - Side * 2);
    private double X(double t) => Side + t / Math.Max(0.001, Length) * Width0;
    private double T(double x) => Math.Clamp((x - Side) / Width0 * Length, 0, Length);
    /// <summary>Where a zoom ends on the timeline. A saved project can hold one that outlasts the recording.</summary>
    private double ZoomRight(ZoomSpan z) => X(Math.Min(z.End, Length));
    private double OutPoint => Project.Out < 0 ? Length : Project.Out;

    public void SetPlayhead(double t)
    {
        Playhead = Math.Clamp(t, 0, Length);
        InvalidateVisual();
    }

    /// <summary>Segments between the in point, each split and the out point.</summary>
    public List<(double Start, double End)> Segments()
    {
        var points = new List<double> { Project.In };
        points.AddRange(Project.Splits.Where(s => s > Project.In && s < OutPoint).OrderBy(s => s));
        points.Add(OutPoint);
        var list = new List<(double, double)>();
        for (var i = 0; i + 1 < points.Count; i++) list.Add((points[i], points[i + 1]));
        return list;
    }

    public bool IsCut(double start, double end) => Project.Cuts.Any(c => c.Start <= start + 0.001 && c.End >= end - 0.001);

    protected override void OnRender(DrawingContext dc)
    {
        var ink = Palette.Brush("Ink");
        var ink2 = Palette.Brush("Ink2");
        var ink3 = Palette.Brush("Ink3");
        var line = Palette.Brush("Line");
        var paper = Palette.Brush("Paper");
        var surface = Palette.Brush("Surface");
        var ppd = VisualTreeHelper.GetDpi(this).PixelsPerDip;
        dc.DrawRectangle(surface, null, new Rect(0, 0, ActualWidth, ActualHeight));
        dc.DrawRectangle(line, null, new Rect(0, 0, ActualWidth, 1));

        // Ruler: a label every so many seconds, sized to the width.
        var step = new[] { 1, 2, 5, 10, 15, 30, 60, 120, 300 }.FirstOrDefault(s => Width0 / (Length / s) >= 70, 600);
        for (double t = 0; t <= Length + 0.001; t += step)
        {
            var x = Math.Round(X(t)) + 0.5;
            dc.DrawLine(new Pen(line, 1), new Point(x, Ruler - 6), new Point(x, Ruler));
            var ft = new FormattedText(Format.Duration(t), CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, Ui, 12, ink2, ppd);
            dc.DrawText(ft, new Point(Math.Min(x + 3, ActualWidth - ft.Width - 2), 5)); // the last one stays inside
        }

        // Video track: thumbnails, then hatching over cut parts and outside the in and out points.
        var video = new Rect(X(0), VideoTop, X(Length) - X(0), VideoHeight);
        dc.PushClip(new RectangleGeometry(video, 4, 4));
        dc.DrawRectangle(paper, null, video);
        if (Thumbs.Count > 0)
        {
            var w = VideoHeight * Thumbs[0].Image.PixelWidth / Math.Max(1.0, Thumbs[0].Image.PixelHeight);
            for (var x = video.X; x < video.Right; x += w)
            {
                var t = T(x + w / 2);
                var thumb = Thumbs.OrderBy(th => Math.Abs(th.Time - t)).First().Image;
                dc.DrawImage(thumb, new Rect(x, VideoTop, w, VideoHeight));
            }
        }
        foreach (var (s, e) in Segments().Where(seg => IsCut(seg.Start, seg.End)))
            Hatch(dc, new Rect(X(s), VideoTop, X(e) - X(s), VideoHeight), "Cut");
        if (Project.In > 0) Hatch(dc, new Rect(X(0), VideoTop, X(Project.In) - X(0), VideoHeight), null);
        if (OutPoint < Length) Hatch(dc, new Rect(X(OutPoint), VideoTop, X(Length) - X(OutPoint), VideoHeight), null);
        dc.Pop();
        dc.DrawRoundedRectangle(null, new Pen(line, 1), video, 4, 4);

        // Splits, the selected segment, and the trim handles.
        foreach (var s in Project.Splits.Where(s => s > Project.In && s < OutPoint))
            dc.DrawLine(new Pen(surface, 2), new Point(X(s), VideoTop), new Point(X(s), VideoTop + VideoHeight));
        var segs = Segments();
        if (SelectedSegment >= 0 && SelectedSegment < segs.Count)
        {
            var (s, e) = segs[SelectedSegment];
            dc.DrawRoundedRectangle(null, new Pen(ink, 2), new Rect(X(s) + 1, VideoTop + 1, X(e) - X(s) - 2, VideoHeight - 2), 3, 3);
        }
        dc.DrawRoundedRectangle(ink, null, new Rect(X(Project.In) - 3, VideoTop, 6, VideoHeight), 2, 2);
        dc.DrawRoundedRectangle(ink, null, new Rect(X(OutPoint) - 3, VideoTop, 6, VideoHeight), 2, 2);

        // Zoom track.
        for (var i = 0; i < Project.Zooms.Count; i++)
        {
            var z = Project.Zooms[i];
            var left = Math.Min(X(z.Start), X(Length) - 6);
            var r = new Rect(left, ZoomTop, Math.Max(6, ZoomRight(z) - left), ZoomHeight);
            dc.DrawRoundedRectangle(paper, new Pen(i == SelectedZoom ? ink : ink2, i == SelectedZoom ? 2 : 1), r, 4, 4);
            var label = new FormattedText($"{z.Scale:0.#}×", CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, Ui, 12, ink, ppd);
            if (label.Width + 12 < r.Width) dc.DrawText(label, new Point(r.X + 6, r.Y + (ZoomHeight - label.Height) / 2));
        }
        if (Project.Zooms.Count == 0)
        {
            var hint = new FormattedText(Project.ZoomOnClicks ? "Zooms on clicks" : "Press Z to add a zoom at the playhead", CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, Ui, 12, ink2, ppd);
            dc.DrawText(hint, new Point(Side + 4, ZoomTop + (ZoomHeight - hint.Height) / 2));
        }

        // Sound: a waveform.
        if (Peaks is { Length: > 0 } peaks)
        {
            var pen = new Pen(ink3, 1);
            var mid = AudioTop + AudioHeight / 2;
            for (var x = X(0); x < X(Length); x += 2)
            {
                var i = (int)((x - Side) / Width0 * peaks.Length);
                if (i < 0 || i >= peaks.Length) continue;
                var h = Math.Max(0.5, peaks[i] * AudioHeight / 2);
                dc.DrawLine(pen, new Point(x, mid - h), new Point(x, mid + h));
            }
        }
        else
        {
            var none = new FormattedText("No sound", CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, Ui, 12, ink2, ppd);
            dc.DrawText(none, new Point(Side + 4, AudioTop + (AudioHeight - none.Height) / 2));
        }

        // Playhead.
        var px = Math.Round(X(Playhead)) + 0.5;
        dc.DrawLine(new Pen(ink, 1), new Point(px, Ruler - 4), new Point(px, ActualHeight));
        dc.DrawRectangle(ink, null, new Rect(px - 5, Ruler - 10, 10, 10));
    }

    private void Hatch(DrawingContext dc, Rect r, string? label)
    {
        if (r.Width <= 0) return;
        var surface = Palette.Brush("Surface");
        dc.DrawRectangle(new SolidColorBrush(Color.FromArgb(220, Palette.ColorOf("Surface").R, Palette.ColorOf("Surface").G, Palette.ColorOf("Surface").B)), null, r);
        dc.PushClip(new RectangleGeometry(r));
        var pen = new Pen(Palette.Brush("Line"), 1);
        for (var x = r.X - r.Height; x < r.Right; x += 7) dc.DrawLine(pen, new Point(x, r.Bottom), new Point(x + r.Height, r.Top));
        if (label is not null)
        {
            var ft = new FormattedText(label, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, Ui, 12, Palette.Brush("Ink2"), VisualTreeHelper.GetDpi(this).PixelsPerDip);
            if (ft.Width + 8 < r.Width) dc.DrawText(ft, new Point(r.X + (r.Width - ft.Width) / 2, r.Y + (r.Height - ft.Height) / 2));
        }
        dc.Pop();
        _ = surface;
    }

    // Mouse

    protected override void OnMouseDown(MouseButtonEventArgs e)
    {
        base.OnMouseDown(e);
        Focus();
        var p = e.GetPosition(this);
        var t = T(p.X);
        _edited = false;
        CaptureMouse();

        if (p.Y >= VideoTop && p.Y <= VideoTop + VideoHeight)
        {
            if (Math.Abs(p.X - X(Project.In)) <= 8) { _drag = Drag.In; return; }
            if (Math.Abs(p.X - X(OutPoint)) <= 8) { _drag = Drag.Out; return; }
            var segs = Segments();
            SelectedSegment = segs.FindIndex(s => t >= s.Start && t <= s.End);
            SelectedZoom = -1;
            SelectionChanged?.Invoke();
        }
        else if (p.Y >= ZoomTop && p.Y <= ZoomTop + ZoomHeight)
        {
            var i = Project.Zooms.FindIndex(z => p.X >= X(z.Start) - 6 && p.X <= ZoomRight(z) + 6);
            SelectedZoom = i;
            SelectedSegment = -1;
            SelectionChanged?.Invoke();
            if (i >= 0)
            {
                var z = Project.Zooms[i];
                _drag = Math.Abs(p.X - X(z.Start)) <= 6 ? Drag.ZoomStart : Math.Abs(p.X - ZoomRight(z)) <= 6 ? Drag.ZoomEnd : Drag.ZoomMove;
                _grab = t - z.Start;
                InvalidateVisual();
                return;
            }
        }
        _drag = Drag.Playhead;
        SetPlayhead(t);
        Seek?.Invoke(t);
        InvalidateVisual();
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        var p = e.GetPosition(this);
        Cursor = (p.Y >= VideoTop && p.Y <= VideoTop + VideoHeight && (Math.Abs(p.X - X(Project.In)) <= 8 || Math.Abs(p.X - X(OutPoint)) <= 8))
            ? Cursors.SizeWE : Cursors.Arrow;
        if (!IsMouseCaptured || _drag == Drag.None) return;
        var t = T(p.X);
        switch (_drag)
        {
            case Drag.Playhead: SetPlayhead(t); Seek?.Invoke(t); return;
            case Drag.In: Edit(); Project.In = Math.Min(t, OutPoint - 0.2); break;
            case Drag.Out: Edit(); Project.Out = Math.Max(t, Project.In + 0.2); break;
            case Drag.ZoomMove when SelectedZoom >= 0:
                Edit();
                var z = Project.Zooms[SelectedZoom];
                var len = Math.Min(z.End - z.Start, Length);
                z.Start = Math.Clamp(t - _grab, 0, Length - len);
                z.End = z.Start + len;
                break;
            case Drag.ZoomStart when SelectedZoom >= 0: Edit(); Project.Zooms[SelectedZoom].Start = Math.Min(t, Project.Zooms[SelectedZoom].End - 0.3); break;
            case Drag.ZoomEnd when SelectedZoom >= 0: Edit(); Project.Zooms[SelectedZoom].End = Math.Min(Length, Math.Max(t, Project.Zooms[SelectedZoom].Start + 0.3)); break;
        }
        InvalidateVisual();
    }

    private void Edit()
    {
        if (_edited) return;
        _edited = true;
        Editing?.Invoke();
    }

    protected override void OnMouseUp(MouseButtonEventArgs e)
    {
        base.OnMouseUp(e);
        ReleaseMouseCapture();
        if (_edited) Changed?.Invoke();
        _drag = Drag.None;
    }

    // Commands (also on keys in the Studio window)

    public void Split()
    {
        if (Playhead <= Project.In + 0.05 || Playhead >= OutPoint - 0.05) return;
        Editing?.Invoke();
        Project.Splits.Add(Math.Round(Playhead, 3));
        Changed?.Invoke();
        InvalidateVisual();
    }

    public void SetIn() { Editing?.Invoke(); Project.In = Math.Min(Playhead, OutPoint - 0.2); Changed?.Invoke(); InvalidateVisual(); }
    public void SetOut() { Editing?.Invoke(); Project.Out = Math.Max(Playhead, Project.In + 0.2); Changed?.Invoke(); InvalidateVisual(); }

    public void AddZoom()
    {
        Editing?.Invoke();
        var start = Math.Max(0, Math.Min(Playhead, Length - 0.3));
        var end = Math.Min(Length, start + 2.5);
        Project.Zooms.Add(new ZoomSpan { Start = start, End = end, Scale = Project.ZoomLevel });
        Project.Zooms.Sort((a, b) => a.Start.CompareTo(b.Start));
        SelectedZoom = Project.Zooms.FindIndex(z => z.Start == start);
        SelectedSegment = -1;
        Changed?.Invoke();
        SelectionChanged?.Invoke();
        InvalidateVisual();
    }

    /// <summary>Delete: cuts the selected segment (or puts it back), or removes the selected zoom.</summary>
    public void DeleteSelected()
    {
        if (SelectedZoom >= 0 && SelectedZoom < Project.Zooms.Count)
        {
            Editing?.Invoke();
            Project.Zooms.RemoveAt(SelectedZoom);
            SelectedZoom = -1;
        }
        else if (SelectedSegment >= 0 && Segments() is var segs && SelectedSegment < segs.Count)
        {
            Editing?.Invoke();
            var (s, e) = segs[SelectedSegment];
            if (IsCut(s, e)) Project.Cuts.RemoveAll(c => c.Start <= s + 0.001 && c.End >= e - 0.001);
            else Project.Cuts.Add(new Span2 { Start = s, End = e });
        }
        else return;
        Changed?.Invoke();
        SelectionChanged?.Invoke();
        InvalidateVisual();
    }

    public void ClearSelection()
    {
        SelectedSegment = SelectedZoom = -1;
        SelectionChanged?.Invoke();
        InvalidateVisual();
    }
}
