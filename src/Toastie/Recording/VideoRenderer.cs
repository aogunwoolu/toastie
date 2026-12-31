using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using D = System.Drawing;
using D2 = System.Drawing.Drawing2D;
using DI = System.Drawing.Imaging;

namespace Toastie.Recording;

/// <summary>
/// Turns a raw recording and its log into finished frames: background, padding, rounded corners, zoom, the
/// pointer (smoothed if asked), click rings, keystrokes and the camera. Studio's preview and the export use this
/// same code, so the preview is exactly what you get.
/// </summary>
public sealed class VideoRenderer : IDisposable
{
    private readonly RecordingInfo _info;
    private readonly StudioProject _p;
    private readonly VideoReader _video;
    private readonly VideoReader? _camera;
    private byte[] _cur, _peek;
    private double _curTime = -1, _peekTime = -1;
    private byte[]? _camCur, _camPeek;
    private double _camTime = -1, _camPeekTime = -1;
    private readonly double[] _ct, _cx, _cy, _sx, _sy, _fx, _fy;
    private readonly int[] _cid;
    private readonly Dictionary<int, D.Bitmap> _shapes = new();
    private readonly List<ZoomSpan> _zooms;
    private D.Image? _bgImage;
    private readonly double _scale;
    private readonly Private.Covers? _covers;

    public int SourceWidth => _video.Width;
    public int SourceHeight => _video.Height;
    public double SourceSeconds { get; }
    public int OutWidth { get; }
    public int OutHeight { get; }

    public VideoRenderer(string raw, RecordingInfo info, StudioProject project, int? previewWidth = null)
    {
        _info = info;
        _p = project;
        _video = new VideoReader(raw);
        SourceSeconds = info.Seconds > 0 ? info.Seconds : _video.Duration / (double)Media.Second;
        _cur = new byte[_video.Width * _video.Height * 4];
        _peek = new byte[_cur.Length];
        _covers = Private.Covers.For(raw, project);
        if (project.ShowCamera && info.CameraFile is { } cam && System.IO.File.Exists(cam))
        {
            try
            {
                _camera = new VideoReader(cam);
                _camCur = new byte[_camera.Width * _camera.Height * 4];
                _camPeek = new byte[_camCur.Length];
            }
            catch { _camera = null; }
        }

        // Output size: the recording plus padding, grown to the chosen shape, then scaled.
        var pad = project.Background == "None" ? 0 : project.Padding;
        double fw = _video.Width + pad * 2, fh = _video.Height + pad * 2;
        var ratio = project.Aspect switch { "16:9" => 16.0 / 9, "1:1" => 1.0, "9:16" => 9.0 / 16, "4:3" => 4.0 / 3, _ => 0 };
        if (ratio > 0)
        {
            if (fw / fh < ratio) fw = fh * ratio; else fh = fw / ratio;
        }
        double scale = 1;
        if (previewWidth is { } pw) scale = Math.Min(1, pw / fw);
        else if (project.Format == "GIF") scale = Math.Min(1, project.GifWidth / fw);
        else if (project.Height > 0) scale = Math.Min(1, project.Height / fh);
        _scale = scale;
        OutWidth = Math.Max(2, (int)Math.Round(fw * scale) & ~1);
        OutHeight = Math.Max(2, (int)Math.Round(fh * scale) & ~1);

        // Pointer track.
        var c = info.Cursor;
        _ct = c.Select(v => v[0]).ToArray();
        _cx = c.Select(v => v[1]).ToArray();
        _cy = c.Select(v => v[2]).ToArray();
        _cid = c.Select(v => (int)v[3]).ToArray();
        (_sx, _sy) = Smooth(0.12);
        (_fx, _fy) = Smooth(0.6);
        foreach (var (id, s) in info.Shapes) _shapes[id] = Shape(s);

        _zooms = project.Zooms.Count > 0 ? project.Zooms : project.ZoomOnClicks ? StudioProject.ZoomsFromClicks(info, project.ZoomLevel) : new();
        if (project.Background == "Gradient" && Gradients.Find(project.Gradient) is { } gradient)
        {
            // Drawn once at the output size and reused for every frame.
            var px = Gradients.Render(gradient, OutWidth, OutHeight, project.Grain);
            var bytes = new byte[OutWidth * OutHeight * 4];
            px.CopyPixels(bytes, OutWidth * 4, 0);
            var bmp = new D.Bitmap(OutWidth, OutHeight, DI.PixelFormat.Format32bppRgb);
            var data = bmp.LockBits(new D.Rectangle(0, 0, OutWidth, OutHeight), DI.ImageLockMode.WriteOnly, DI.PixelFormat.Format32bppRgb);
            for (var y = 0; y < OutHeight; y++) Marshal.Copy(bytes, y * OutWidth * 4, data.Scan0 + y * data.Stride, OutWidth * 4);
            bmp.UnlockBits(data);
            _bgImage = bmp;
        }
        else if (project.Background == "Image" && project.Image is { } img && System.IO.File.Exists(img))
        {
            try { _bgImage = D.Image.FromFile(img); } catch { }
        }
    }

    private (double[], double[]) Smooth(double window)
    {
        var n = _ct.Length;
        var x = new double[n];
        var y = new double[n];
        int lo = 0, hi = 0;
        double sx = 0, sy = 0;
        for (var i = 0; i < n; i++)
        {
            while (hi < n && _ct[hi] <= _ct[i] + window) { sx += _cx[hi]; sy += _cy[hi]; hi++; }
            while (_ct[lo] < _ct[i] - window) { sx -= _cx[lo]; sy -= _cy[lo]; lo++; }
            x[i] = sx / (hi - lo);
            y[i] = sy / (hi - lo);
        }
        return (x, y);
    }

    private static D.Bitmap Shape(CursorShape s)
    {
        var px = Convert.FromBase64String(s.Pixels);
        var bmp = new D.Bitmap(s.Width, s.Height, DI.PixelFormat.Format32bppPArgb);
        var data = bmp.LockBits(new D.Rectangle(0, 0, s.Width, s.Height), DI.ImageLockMode.WriteOnly, DI.PixelFormat.Format32bppPArgb);
        Marshal.Copy(px, 0, data.Scan0, Math.Min(px.Length, data.Stride * s.Height));
        bmp.UnlockBits(data);
        return bmp;
    }

    // Frames

    /// <summary>The next frame of the recording, with anything private already covered. Nothing else reads the picture.</summary>
    private double Next(byte[] into)
    {
        var time = _video.ReadFrame(into);
        _covers?.Apply(into, _video.Width, _video.Height, time);
        return Ticks(time);
    }

    private void Frame(double t)
    {
        if (_curTime < 0 || t < _curTime - 0.001 || t > _curTime + 1.5)
        {
            _video.Seek((long)(Math.Max(0, t - 0.05) * Media.Second));
            _curTime = Next(_cur);
            _peekTime = Next(_peek);
        }
        while (_peekTime >= 0 && _peekTime <= t + 0.0005)
        {
            (_cur, _peek) = (_peek, _cur);
            _curTime = _peekTime;
            _peekTime = Next(_peek);
        }
    }

    private bool CameraFrame(double t)
    {
        if (_camera is null) return false;
        if (_camTime < 0 || t < _camTime - 0.001 || t > _camTime + 1.5)
        {
            _camera.Seek((long)(Math.Max(0, t - 0.05) * Media.Second));
            _camTime = Ticks(_camera.ReadFrame(_camCur!));
            _camPeekTime = Ticks(_camera.ReadFrame(_camPeek!));
        }
        while (_camPeekTime >= 0 && _camPeekTime <= t)
        {
            (_camCur, _camPeek) = (_camPeek, _camCur);
            _camTime = _camPeekTime;
            _camPeekTime = Ticks(_camera.ReadFrame(_camPeek!));
        }
        return _camTime >= 0 && t - _camTime < 1;
    }

    private static double Ticks(long t) => t < 0 ? -1 : t / (double)Media.Second;

    private int CursorIndex(double t)
    {
        var i = Array.BinarySearch(_ct, t);
        if (i < 0) i = ~i - 1;
        return Math.Clamp(i, 0, Math.Max(0, _ct.Length - 1));
    }

    private (double X, double Y, int Id) CursorAt(double t, bool smooth)
    {
        if (_ct.Length == 0) return (0, 0, -1);
        var i = CursorIndex(t);
        var xs = smooth ? _sx : _cx;
        var ys = smooth ? _sy : _cy;
        if (i + 1 < _ct.Length && _ct[i + 1] > _ct[i])
        {
            var k = Math.Clamp((t - _ct[i]) / (_ct[i + 1] - _ct[i]), 0, 1);
            return (xs[i] + (xs[i + 1] - xs[i]) * k, ys[i] + (ys[i + 1] - ys[i]) * k, _cid[i]);
        }
        return (xs[i], ys[i], _cid[i]);
    }

    /// <summary>The part of the recording on screen at time t, in source pixels.</summary>
    private D.RectangleF View(double t)
    {
        double z = 1, fx = SourceWidth / 2.0, fy = SourceHeight / 2.0;
        const double ramp = 0.5;
        foreach (var span in _zooms)
        {
            if (t < span.Start || t > span.End) continue;
            var w = Math.Min(Ease((t - span.Start) / ramp), Ease((span.End - t) / ramp));
            z = 1 + (span.Scale - 1) * w;
            if (span.X is { } x && span.Y is { } y) { fx = x * SourceWidth; fy = y * SourceHeight; }
            else if (_ct.Length > 0)
            {
                var i = CursorIndex(t);
                fx = _fx[i]; fy = _fy[i];
            }
            break;
        }
        var vw = SourceWidth / z;
        var vh = SourceHeight / z;
        var vx = Math.Clamp(fx - vw / 2, 0, SourceWidth - vw);
        var vy = Math.Clamp(fy - vh / 2, 0, SourceHeight - vh);
        return new D.RectangleF((float)vx, (float)vy, (float)vw, (float)vh);
    }

    /// <summary>Where the recording goes in the finished picture: fitted inside the padding.</summary>
    private D.RectangleF Content()
    {
        var pad = (_p.Background == "None" ? 0 : _p.Padding) * _scale;
        double aw = OutWidth - pad * 2, ah = OutHeight - pad * 2;
        var k = Math.Min(aw / SourceWidth, ah / SourceHeight);
        return new((float)((OutWidth - SourceWidth * k) / 2), (float)((OutHeight - SourceHeight * k) / 2), (float)(SourceWidth * k), (float)(SourceHeight * k));
    }

    /// <summary>Where an area of the recording is in the finished picture at a time, zoom and all.</summary>
    public System.Windows.Rect ToPicture(System.Windows.Rect r, double t)
    {
        var (c, v) = (Content(), View(t));
        double kx = c.Width / v.Width, ky = c.Height / v.Height;
        return new(c.X + (r.X - v.X) * kx, c.Y + (r.Y - v.Y) * ky, r.Width * kx, r.Height * ky);
    }

    /// <summary>The other way: where a point in the finished picture is in the recording.</summary>
    public System.Windows.Point FromPicture(System.Windows.Point p, double t)
    {
        var (c, v) = (Content(), View(t));
        return new(v.X + (p.X - c.X) * v.Width / c.Width, v.Y + (p.Y - c.Y) * v.Height / c.Height);
    }

    /// <summary>The time of the recording's frame shown at a moment, in 100 ns units.</summary>
    public long FrameTime(double t) { Frame(t); return (long)Math.Round(_curTime * Media.Second); }

    private static double Ease(double x)
    {
        x = Math.Clamp(x, 0, 1);
        return x * x * (3 - 2 * x);
    }

    /// <summary>Draws the finished frame for source time t into <paramref name="dest"/> (OutWidth x OutHeight BGRA).</summary>
    public void Compose(double t, byte[] dest)
    {
        Frame(t);
        var dh = GCHandle.Alloc(dest, GCHandleType.Pinned);
        var sh = GCHandle.Alloc(_cur, GCHandleType.Pinned);
        try
        {
            using var outBmp = new D.Bitmap(OutWidth, OutHeight, OutWidth * 4, DI.PixelFormat.Format32bppArgb, dh.AddrOfPinnedObject());
            using var src = new D.Bitmap(SourceWidth, SourceHeight, SourceWidth * 4, DI.PixelFormat.Format32bppRgb, sh.AddrOfPinnedObject());
            using var g = D.Graphics.FromImage(outBmp);
            g.InterpolationMode = D2.InterpolationMode.HighQualityBilinear;
            g.SmoothingMode = D2.SmoothingMode.AntiAlias;
            g.PixelOffsetMode = D2.PixelOffsetMode.Half;
            g.CompositingQuality = D2.CompositingQuality.HighSpeed;

            // Background
            var full = new D.Rectangle(0, 0, OutWidth, OutHeight);
            switch (_p.Background)
            {
                case "Colour": using (var b = new D.SolidBrush(D.ColorTranslator.FromHtml(_p.Colour))) g.FillRectangle(b, full); break;
                case "Image" or "Gradient" when _bgImage is not null: DrawCover(g, _bgImage, full); break;
                default: g.Clear(D.Color.Black); break;
            }

            var content = Content();
            var view = View(t);
            var radius = (float)(_p.Radius * _scale);

            if (_p.Shadow && _p.Background != "None")
            {
                for (var i = 8; i >= 1; i--)
                {
                    var r = content;
                    r.Inflate(i * 3 * (float)_scale, i * 3 * (float)_scale);
                    r.Offset(0, 6 * (float)_scale);
                    using var path = Rounded(r, radius + i * 3);
                    using var b = new D.SolidBrush(D.Color.FromArgb(9, 0, 0, 0));
                    g.FillPath(b, path);
                }
            }
            using (var clip = Rounded(content, radius))
            {
                if (radius > 0.5) g.SetClip(clip);
                g.DrawImage(src, content, view, D.GraphicsUnit.Pixel);

                // Pointer and clicks live inside the recording's frame.
                float MapX(double x) => (float)(content.X + (x - view.X) * content.Width / view.Width);
                float MapY(double y) => (float)(content.Y + (y - view.Y) * content.Height / view.Height);
                var zoomK = content.Width / view.Width;

                if (_p.ShowClicks)
                {
                    foreach (var c in _info.Clicks)
                    {
                        var age = t - c[0];
                        if (age < 0 || age > 0.45) continue;
                        var prog = age / 0.45;
                        var r = (float)((10 + 26 * prog) * zoomK * _info.Scale);
                        var a = (int)(230 * (1 - prog));
                        float cx = MapX(c[1]), cy = MapY(c[2]);
                        using var dark = new D.Pen(D.Color.FromArgb(a / 2, 0, 0, 0), 4 * (float)_scale);
                        using var light = new D.Pen(D.Color.FromArgb(a, 255, 255, 255), 2.5f * (float)_scale);
                        g.DrawEllipse(dark, cx - r, cy - r, r * 2, r * 2);
                        g.DrawEllipse(light, cx - r, cy - r, r * 2, r * 2);
                    }
                }

                if (_p.ShowCursor && _ct.Length > 0)
                {
                    if (_p.MotionBlur)
                    {
                        for (var i = 3; i >= 1; i--)
                        {
                            var ghost = CursorAt(t - i / 90.0, _p.SmoothCursor);
                            var now = CursorAt(t, _p.SmoothCursor);
                            if (Math.Abs(ghost.X - now.X) + Math.Abs(ghost.Y - now.Y) < 6) continue;
                            DrawCursor(g, ghost, MapX, MapY, zoomK, 0.25f / i);
                        }
                    }
                    DrawCursor(g, CursorAt(t, _p.SmoothCursor), MapX, MapY, zoomK, 1);
                }
                g.ResetClip();
            }

            if (_p.ShowCamera && CameraFrame(t)) DrawCamera(g);
            if (_p.ShowKeys) DrawKeys(g, t);
        }
        finally
        {
            dh.Free();
            sh.Free();
        }
    }

    private void DrawCursor(D.Graphics g, (double X, double Y, int Id) c, Func<double, float> mx, Func<double, float> my, double zoomK, float alpha)
    {
        if (c.Id < 0 || !_shapes.TryGetValue(c.Id, out var bmp) || !_info.Shapes.TryGetValue(c.Id, out var shape)) return;
        var s = (float)(_p.CursorSize * zoomK);
        var x = mx(c.X) - shape.HotX * s;
        var y = my(c.Y) - shape.HotY * s;
        var dest = new D.RectangleF(x, y, bmp.Width * s, bmp.Height * s);
        if (alpha >= 0.999) { g.DrawImage(bmp, dest); return; }
        using var attrs = new DI.ImageAttributes();
        attrs.SetColorMatrix(new DI.ColorMatrix { Matrix33 = alpha });
        g.DrawImage(bmp, D.Rectangle.Round(dest), 0, 0, bmp.Width, bmp.Height, D.GraphicsUnit.Pixel, attrs);
    }

    private void DrawCamera(D.Graphics g)
    {
        var cam = _camera!;
        var size = (float)(OutHeight * _p.CameraSize);
        var margin = OutHeight * 0.035f;
        var x = _p.CameraCorner.EndsWith("Left") ? margin : OutWidth - margin - size;
        var y = _p.CameraCorner.StartsWith("Top") ? margin : OutHeight - margin - size;
        var dest = new D.RectangleF(x, y, size, size);
        var h = GCHandle.Alloc(_camCur!, GCHandleType.Pinned);
        try
        {
            using var bmp = new D.Bitmap(cam.Width, cam.Height, cam.Width * 4, DI.PixelFormat.Format32bppRgb, h.AddrOfPinnedObject());
            var side = Math.Min(cam.Width, cam.Height);
            // Mirror it, as people expect to see themselves.
            var srcRect = new D.RectangleF((cam.Width - side) / 2f, (cam.Height - side) / 2f, side, side);
            using var path = _p.CameraShape == "Circle" ? Ellipse(dest) : Rounded(dest, size * 0.12f);
            var state = g.Save();
            g.SetClip(path);
            g.TranslateTransform(dest.X * 2 + size, 0);
            g.ScaleTransform(-1, 1);
            g.DrawImage(bmp, dest, srcRect, D.GraphicsUnit.Pixel);
            g.Restore(state);
            using var pen = new D.Pen(D.Color.FromArgb(220, 255, 255, 255), Math.Max(2, size * 0.015f));
            g.DrawPath(pen, path);
        }
        finally { h.Free(); }
    }

    private void DrawKeys(D.Graphics g, double t)
    {
        var press = _info.Keys.LastOrDefault(k => k.T <= t && t - k.T < 1.2);
        if (press is null) return;
        var size = OutHeight * 0.032f;
        using var font = new D.Font("Segoe UI Semibold", size, D.GraphicsUnit.Pixel);
        var text = press.Keys;
        var measured = g.MeasureString(text, font);
        var w = measured.Width + size * 1.4f;
        var h = measured.Height + size * 0.5f;
        var x = (OutWidth - w) / 2;
        var y = _p.KeysPosition == "Top" ? OutHeight * 0.06f : OutHeight - h - OutHeight * 0.06f;
        var age = t - press.T;
        var a = age > 0.9 ? (int)(255 * (1.2 - age) / 0.3) : 255;
        using var path = Rounded(new D.RectangleF(x, y, w, h), h / 2);
        using var bg = new D.SolidBrush(D.Color.FromArgb(Math.Clamp(a * 200 / 255, 0, 255), 17, 17, 17));
        using var fg = new D.SolidBrush(D.Color.FromArgb(Math.Clamp(a, 0, 255), 242, 242, 242));
        g.FillPath(bg, path);
        g.TextRenderingHint = D.Text.TextRenderingHint.AntiAliasGridFit;
        g.DrawString(text, font, fg, x + size * 0.7f, y + size * 0.25f);
    }

    private static void DrawCover(D.Graphics g, D.Image img, D.Rectangle area)
    {
        var k = Math.Max(area.Width / (double)img.Width, area.Height / (double)img.Height);
        var w = img.Width * k;
        var h = img.Height * k;
        g.DrawImage(img, (float)((area.Width - w) / 2), (float)((area.Height - h) / 2), (float)w, (float)h);
    }

    private static D2.GraphicsPath Rounded(D.RectangleF r, float radius)
    {
        var p = new D2.GraphicsPath();
        if (radius < 0.5f) { p.AddRectangle(r); return p; }
        var d = Math.Min(radius * 2, Math.Min(r.Width, r.Height));
        p.AddArc(r.X, r.Y, d, d, 180, 90);
        p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
        p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
        p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
        p.CloseFigure();
        return p;
    }

    private static D2.GraphicsPath Ellipse(D.RectangleF r)
    {
        var p = new D2.GraphicsPath();
        p.AddEllipse(r);
        return p;
    }

    public void Dispose()
    {
        _video.Dispose();
        _camera?.Dispose();
        foreach (var b in _shapes.Values) b.Dispose();
        _bgImage?.Dispose();
    }

    // Audio

    /// <summary>The recording's sound tracks mixed at the project's volumes, as 16-bit stereo for the whole recording.</summary>
    public static short[] MixAudio(string raw, RecordingInfo info, StudioProject p)
    {
        var tracks = new List<(short[] Data, double Volume)>();
        var index = 0;
        if (info.HasSystemAudio) { try { using var r = new VideoReader(raw, index); tracks.Add((r.ReadAllAudio(), p.SystemVolume)); } catch { } index++; }
        if (info.HasMicrophone) { try { using var r = new VideoReader(raw, index); tracks.Add((r.ReadAllAudio(), p.MicVolume)); } catch { } }
        if (tracks.Count == 0) return Array.Empty<short>();
        var len = tracks.Max(t => t.Data.Length);
        var mix = new short[len];
        for (var i = 0; i < len; i++)
        {
            double v = 0;
            foreach (var (data, vol) in tracks) if (i < data.Length) v += data[i] * vol;
            mix[i] = (short)Math.Clamp(v, short.MinValue, short.MaxValue);
        }
        return mix;
    }

    /// <summary>The mixed sound for just the kept parts, joined up, as it plays in the finished video.</summary>
    public static short[] KeptAudio(short[] mix, StudioProject p, double sourceSeconds)
    {
        var parts = p.Kept(sourceSeconds);
        var list = new List<short>();
        foreach (var (s, e) in parts)
        {
            var a = Math.Min(mix.Length, (int)(s * VideoWriter.AudioRate) * 2);
            var b = Math.Min(mix.Length, (int)(e * VideoWriter.AudioRate) * 2);
            for (var i = a; i < b; i++) list.Add(mix[i]);
            var expected = (int)((e - s) * VideoWriter.AudioRate) * 2;
            for (var i = b - a; i < expected; i++) list.Add(0);
        }
        return list.ToArray();
    }

    // Export

    /// <summary>Writes the finished MP4 or GIF. Reports progress from 0 to 1.</summary>
    public static async Task Export(string raw, RecordingInfo info, StudioProject p, string path, IProgress<double>? progress, CancellationToken cancel)
    {
        await Task.Run(() =>
        {
            if (p.HidePrivate && !Private.Covers.IsReady(raw, p))
            {
                var all = progress;
                Private.Covers.Prepare(raw, p, all is null ? null : new Share(all, 0, 0.6), cancel);
                if (all is not null) progress = new Share(all, 0.6, 0.4);
            }
            using var r = new VideoRenderer(raw, info, p);
            var length = p.Length(r.SourceSeconds);
            var frame = new byte[r.OutWidth * r.OutHeight * 4];
            if (p.Format == "GIF")
            {
                var fps = Math.Clamp(p.GifFps, 5, 30);
                var frames = Math.Max(1, (int)Math.Ceiling(length * fps));
                using var gif = new GifEncoder(path, r.OutWidth, r.OutHeight);
                for (var i = 0; i < frames; i++)
                {
                    cancel.ThrowIfCancellationRequested();
                    r.Compose(p.ToSource(i / (double)fps, r.SourceSeconds), frame);
                    gif.Add(frame, 1000 / fps);
                    progress?.Report((i + 1.0) / frames);
                }
                return;
            }

            var mix = KeptAudio(MixAudio(raw, info, p), p, r.SourceSeconds);
            var hasAudio = mix.Length > 0;
            var rate = Math.Max(10, info.Fps);
            var count = Math.Max(1, (int)Math.Ceiling(length * rate));
            using var writer = new VideoWriter(path, r.OutWidth, r.OutHeight, rate, hasAudio ? 1 : 0);
            var audioPos = 0;
            var chunk = new short[VideoWriter.AudioRate / 5 * 2];
            for (var i = 0; i < count; i++)
            {
                cancel.ThrowIfCancellationRequested();
                var tOut = i / (double)rate;
                // Keep the sound about half a second ahead of the picture, so the two stay interleaved in the file.
                while (hasAudio && audioPos < mix.Length && audioPos / 2.0 / VideoWriter.AudioRate < tOut + 0.5)
                {
                    var n = Math.Min(chunk.Length, mix.Length - audioPos);
                    Array.Copy(mix, audioPos, chunk, 0, n);
                    writer.WriteAudio(0, chunk, n, (long)(audioPos / 2.0 / VideoWriter.AudioRate * Media.Second));
                    audioPos += n;
                }
                r.Compose(p.ToSource(tOut, r.SourceSeconds), frame);
                writer.WriteVideo(frame, (long)(tOut * Media.Second), Media.Second / rate);
                progress?.Report((i + 1.0) / count);
            }
            while (hasAudio && audioPos < mix.Length)
            {
                var n = Math.Min(chunk.Length, mix.Length - audioPos);
                Array.Copy(mix, audioPos, chunk, 0, n);
                writer.WriteAudio(0, chunk, n, (long)(audioPos / 2.0 / VideoWriter.AudioRate * Media.Second));
                audioPos += n;
            }
            writer.Finish();
        }, cancel);
    }

    /// <summary>Part of a longer job's progress.</summary>
    private sealed class Share(IProgress<double> whole, double from, double size) : IProgress<double>
    {
        public void Report(double value) => whole.Report(from + value * size);
    }

    /// <summary>A still of the first frame, for thumbnails.</summary>
    public static void Poster(string raw, RecordingInfo info, StudioProject p, string path)
    {
        Private.Covers.Prepare(raw, p, null, default);
        using var r = new VideoRenderer(raw, info, p, previewWidth: 640);
        var frame = new byte[r.OutWidth * r.OutHeight * 4];
        r.Compose(p.ToSource(0, r.SourceSeconds), frame);
        var px = new Pixels(r.OutWidth, r.OutHeight, frame);
        px.MakeOpaque();
        Pixels.Save(px.ToBitmap(), path, "PNG");
    }
}
