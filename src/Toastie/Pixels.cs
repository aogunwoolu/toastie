using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Toastie;

/// <summary>
/// A plain BGRA image in memory, top row first. Everything Toastie captures starts as one of these,
/// so cropping, stitching and blurring are simple loops rather than round trips through WPF.
/// </summary>
public sealed class Pixels
{
    public int Width { get; }
    public int Height { get; }
    public byte[] Data { get; }
    public int Stride => Width * 4;

    public Pixels(int width, int height, byte[]? data = null)
    {
        Width = Math.Max(1, width);
        Height = Math.Max(1, height);
        Data = data ?? new byte[Width * Height * 4];
    }

    public static Pixels From(BitmapSource source)
    {
        var src = source.Format == PixelFormats.Bgra32 ? source : new FormatConvertedBitmap(source, PixelFormats.Bgra32, null, 0);
        var p = new Pixels(src.PixelWidth, src.PixelHeight);
        src.CopyPixels(p.Data, p.Stride, 0);
        return p;
    }

    public static Pixels Load(string path)
    {
        using var fs = File.OpenRead(path);
        var decoder = BitmapDecoder.Create(fs, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad);
        return From(decoder.Frames[0]);
    }

    public BitmapSource ToBitmap()
    {
        var bmp = BitmapSource.Create(Width, Height, 96, 96, PixelFormats.Bgra32, null, Data, Stride);
        bmp.Freeze();
        return bmp;
    }

    public uint At(int x, int y)
    {
        if (x < 0 || y < 0 || x >= Width || y >= Height) return 0;
        return BitConverter.ToUInt32(Data, (y * Width + x) * 4);
    }

    public Color ColorAt(int x, int y)
    {
        var i = (Math.Clamp(y, 0, Height - 1) * Width + Math.Clamp(x, 0, Width - 1)) * 4;
        return Color.FromArgb(Data[i + 3], Data[i + 2], Data[i + 1], Data[i]);
    }

    public Pixels Crop(Int32Rect r)
    {
        r = Clip(r);
        var p = new Pixels(r.Width, r.Height);
        for (var y = 0; y < r.Height; y++)
            Buffer.BlockCopy(Data, ((r.Y + y) * Width + r.X) * 4, p.Data, y * p.Stride, r.Width * 4);
        return p;
    }

    public Int32Rect Clip(Int32Rect r)
    {
        var x = Math.Clamp(r.X, 0, Width - 1);
        var y = Math.Clamp(r.Y, 0, Height - 1);
        var w = Math.Clamp(r.X + r.Width, x + 1, Width) - x;
        var h = Math.Clamp(r.Y + r.Height, y + 1, Height) - y;
        return new Int32Rect(x, y, w, h);
    }

    /// <summary>Copies another image in at (x, y), clipped to this one. Alpha replaces rather than blends.</summary>
    public void Paste(Pixels src, int x, int y)
    {
        for (var row = 0; row < src.Height; row++)
        {
            var ty = y + row;
            if (ty < 0 || ty >= Height) continue;
            var sx = Math.Max(0, -x);
            var tx = Math.Max(0, x);
            var w = Math.Min(src.Width - sx, Width - tx);
            if (w <= 0) continue;
            Buffer.BlockCopy(src.Data, (row * src.Width + sx) * 4, Data, (ty * Width + tx) * 4, w * 4);
        }
    }

    public void MakeOpaque()
    {
        for (var i = 3; i < Data.Length; i += 4) Data[i] = 255;
    }

    /// <summary>Cuts the corners round, as Windows 11 draws its windows, so a window capture has transparent corners.</summary>
    public void RoundCorners(double radius)
    {
        var r = (int)Math.Ceiling(radius);
        for (var y = 0; y < r; y++)
        for (var x = 0; x < r; x++)
        {
            var dx = r - x - 0.5;
            var dy = r - y - 0.5;
            var d = Math.Sqrt(dx * dx + dy * dy) - (r - 1);
            if (d <= 0) continue;
            var keep = Math.Clamp(1 - d, 0, 1);
            Fade(x, y, keep); Fade(Width - 1 - x, y, keep); Fade(x, Height - 1 - y, keep); Fade(Width - 1 - x, Height - 1 - y, keep);
        }
    }

    private void Fade(int x, int y, double keep)
    {
        if (x < 0 || y < 0 || x >= Width || y >= Height) return;
        var i = (y * Width + x) * 4 + 3;
        Data[i] = (byte)(Data[i] * keep);
    }

    public bool LooksBlank()
    {
        // PrintWindow returns black for some GPU-drawn windows. Sample a grid and see if anything isn't black.
        for (var y = 0; y < Height; y += Math.Max(1, Height / 16))
        for (var x = 0; x < Width; x += Math.Max(1, Width / 16))
        {
            var i = (y * Width + x) * 4;
            if (Data[i] > 8 || Data[i + 1] > 8 || Data[i + 2] > 8) return false;
        }
        return true;
    }

    public byte[] EncodePng()
    {
        var enc = new PngBitmapEncoder();
        enc.Frames.Add(BitmapFrame.Create(ToBitmap()));
        using var ms = new MemoryStream();
        enc.Save(ms);
        return ms.ToArray();
    }

    public static void Save(BitmapSource bmp, string path, string format, int jpegQuality = 92)
    {
        BitmapEncoder enc = format.Equals("JPEG", StringComparison.OrdinalIgnoreCase)
            ? new JpegBitmapEncoder { QualityLevel = jpegQuality }
            : new PngBitmapEncoder();
        // JPEG has no transparency: flatten onto white first.
        var frame = enc is JpegBitmapEncoder ? Flatten(bmp, Colors.White) : bmp;
        enc.Frames.Add(BitmapFrame.Create(frame));
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        // Written whole, then swapped in: a full disk or a crash can't leave half a picture where a good one was.
        var tmp = path + ".tmp";
        try
        {
            using (var fs = File.Create(tmp)) enc.Save(fs);
            File.Move(tmp, path, overwrite: true);
        }
        catch { try { File.Delete(tmp); } catch { } throw; }
    }

    public static BitmapSource Flatten(BitmapSource bmp, Color background)
    {
        var dv = new DrawingVisual();
        using (var dc = dv.RenderOpen())
        {
            dc.DrawRectangle(new SolidColorBrush(background), null, new Rect(0, 0, bmp.PixelWidth, bmp.PixelHeight));
            dc.DrawImage(bmp, new Rect(0, 0, bmp.PixelWidth, bmp.PixelHeight));
        }
        var rtb = new RenderTargetBitmap(bmp.PixelWidth, bmp.PixelHeight, 96, 96, PixelFormats.Pbgra32);
        rtb.Render(dv);
        rtb.Freeze();
        return rtb;
    }

    /// <summary>Renders any visual at 1 pixel per unit into a frozen bitmap.</summary>
    public static BitmapSource Render(Visual visual, int width, int height)
    {
        var rtb = new RenderTargetBitmap(Math.Max(1, width), Math.Max(1, height), 96, 96, PixelFormats.Pbgra32);
        rtb.Render(visual);
        rtb.Freeze();
        return rtb;
    }

    /// <summary>A copy at 96 DPI, so one pixel is one WPF unit wherever it's drawn.</summary>
    public static BitmapSource At96(BitmapSource bmp)
    {
        if (Math.Abs(bmp.DpiX - 96) < 0.01 && Math.Abs(bmp.DpiY - 96) < 0.01) return bmp;
        return From(bmp).ToBitmap();
    }

    public void CopyTo(IntPtr dest, int destStride)
    {
        for (var y = 0; y < Height; y++)
            Marshal.Copy(Data, y * Stride, dest + y * destStride, Stride);
    }
}
