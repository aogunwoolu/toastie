using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace Toastie.Recording;

/// <summary>
/// Writes an animated GIF frame by frame. Each frame gets its own 255-colour palette (screen recordings use few
/// colours, so the most common ones cover them well), and pixels that didn't change are left transparent so the
/// file stays small.
/// </summary>
public sealed class GifEncoder : IDisposable
{
    private readonly BinaryWriter _w;
    private readonly int _width, _height;
    private ushort[]? _last; // the previous frame's colours (15-bit), to find what changed

    private static readonly int[] Bayer = { 0, 8, 2, 10, 12, 4, 14, 6, 3, 11, 1, 9, 15, 7, 13, 5 };

    public GifEncoder(string path, int width, int height)
    {
        _width = width;
        _height = height;
        _w = new BinaryWriter(File.Create(path));
        _w.Write("GIF89a"u8.ToArray());
        _w.Write((ushort)width);
        _w.Write((ushort)height);
        _w.Write((byte)0x70); // no global palette, 8-bit colour resolution
        _w.Write((byte)0);
        _w.Write((byte)0);
        // Loop forever.
        _w.Write(new byte[] { 0x21, 0xFF, 0x0B });
        _w.Write("NETSCAPE2.0"u8.ToArray());
        _w.Write(new byte[] { 0x03, 0x01, 0x00, 0x00, 0x00 });
    }

    /// <summary>Adds a frame of top-down BGRA pixels shown for <paramref name="delayMs"/> milliseconds.</summary>
    public void Add(byte[] bgra, int delayMs)
    {
        var n = _width * _height;
        var key = new ushort[n];
        // 15-bit colours with a fixed 4x4 ordered dither, so gradients don't band. The pattern is tied to the
        // pixel's position, so still areas stay identical from frame to frame.
        for (var y = 0; y < _height; y++)
        for (var x = 0; x < _width; x++)
        {
            var i = y * _width + x;
            var o = i * 4;
            var d = Bayer[(y & 3) * 4 + (x & 3)] / 2;
            int r = Math.Min(255, bgra[o + 2] + d), g = Math.Min(255, bgra[o + 1] + d), b = Math.Min(255, bgra[o] + d);
            key[i] = (ushort)(((r >> 3) << 10) | ((g >> 3) << 5) | (b >> 3));
        }

        // Which pixels changed since the last frame, and the box around them.
        int minX = _width, minY = _height, maxX = -1, maxY = -1;
        var changed = new bool[n];
        for (var y = 0; y < _height; y++)
        for (var x = 0; x < _width; x++)
        {
            var i = y * _width + x;
            if (_last is not null && _last[i] == key[i]) continue;
            changed[i] = true;
            if (x < minX) minX = x; if (x > maxX) maxX = x;
            if (y < minY) minY = y; if (y > maxY) maxY = y;
        }
        if (maxX < 0) { minX = minY = 0; maxX = maxY = 0; } // nothing changed: a 1-pixel transparent frame keeps the timing

        // Palette: the 255 most common colours among the changed pixels; index 255 is transparent.
        var counts = new Dictionary<ushort, int>();
        for (var y = minY; y <= maxY; y++)
        for (var x = minX; x <= maxX; x++)
        {
            var i = y * _width + x;
            if (!changed[i]) continue;
            counts[key[i]] = counts.TryGetValue(key[i], out var c) ? c + 1 : 1;
        }
        var palette = counts.OrderByDescending(kv => kv.Value).Take(255).Select(kv => kv.Key).ToArray();
        var lookup = new Dictionary<ushort, byte>();
        for (var p = 0; p < palette.Length; p++) lookup[palette[p]] = (byte)p;

        byte Nearest(ushort k)
        {
            if (lookup.TryGetValue(k, out var idx)) return idx;
            int r = k >> 10, g = (k >> 5) & 31, b = k & 31;
            var best = 0; var bestD = int.MaxValue;
            for (var p = 0; p < palette.Length; p++)
            {
                int pr = palette[p] >> 10, pg = (palette[p] >> 5) & 31, pb = palette[p] & 31;
                var d = (pr - r) * (pr - r) * 3 + (pg - g) * (pg - g) * 4 + (pb - b) * (pb - b) * 2;
                if (d < bestD) { bestD = d; best = p; }
            }
            lookup[k] = (byte)best;
            return (byte)best;
        }

        var w = maxX - minX + 1;
        var h = maxY - minY + 1;
        var indices = new byte[w * h];
        for (var y = 0; y < h; y++)
        for (var x = 0; x < w; x++)
        {
            var i = (minY + y) * _width + minX + x;
            if (!changed[i] || palette.Length == 0) { indices[y * w + x] = 255; continue; }
            indices[y * w + x] = Nearest(key[i]);
        }

        // Graphic control: delay, keep the previous frame underneath, transparent index 255.
        _w.Write(new byte[] { 0x21, 0xF9, 0x04, 0x05 });
        _w.Write((ushort)Math.Max(2, delayMs / 10));
        _w.Write((byte)255);
        _w.Write((byte)0);

        // Image descriptor with a local 256-entry palette.
        _w.Write((byte)0x2C);
        _w.Write((ushort)minX); _w.Write((ushort)minY); _w.Write((ushort)w); _w.Write((ushort)h);
        _w.Write((byte)0x87);
        for (var p = 0; p < 256; p++)
        {
            if (p < palette.Length)
            {
                var k = palette[p];
                _w.Write((byte)((k >> 10) * 255 / 31)); _w.Write((byte)(((k >> 5) & 31) * 255 / 31)); _w.Write((byte)((k & 31) * 255 / 31));
            }
            else { _w.Write((byte)0); _w.Write((byte)0); _w.Write((byte)0); }
        }
        Lzw(indices);
        _last = key;
    }

    /// <summary>GIF's variable-width LZW compression, with 8-bit pixels.</summary>
    private void Lzw(byte[] pixels)
    {
        const int minCode = 8;
        _w.Write((byte)minCode);
        var clear = 1 << minCode;
        var end = clear + 1;
        var output = new List<byte>();
        int bitBuffer = 0, bitCount = 0, codeSize = minCode + 1, next = end + 1;
        var dict = new Dictionary<int, int>();

        void Emit(int code)
        {
            bitBuffer |= code << bitCount;
            bitCount += codeSize;
            while (bitCount >= 8) { output.Add((byte)bitBuffer); bitBuffer >>= 8; bitCount -= 8; }
        }

        Emit(clear);
        var prefix = pixels.Length > 0 ? pixels[0] : 0;
        for (var i = 1; i < pixels.Length; i++)
        {
            var c = pixels[i];
            var keyv = (prefix << 8) | c;
            if (dict.TryGetValue(keyv, out var code)) { prefix = code; continue; }
            Emit(prefix);
            if (next < 4096)
            {
                dict[keyv] = next++;
                if (next > (1 << codeSize) && codeSize < 12) codeSize++;
            }
            else
            {
                Emit(clear);
                dict.Clear();
                codeSize = minCode + 1;
                next = end + 1;
            }
            prefix = c;
        }
        Emit(prefix);
        Emit(end);
        if (bitCount > 0) output.Add((byte)bitBuffer);

        for (var i = 0; i < output.Count; i += 255)
        {
            var len = Math.Min(255, output.Count - i);
            _w.Write((byte)len);
            for (var k = 0; k < len; k++) _w.Write(output[i + k]);
        }
        _w.Write((byte)0);
    }

    public void Dispose()
    {
        _w.Write((byte)0x3B);
        _w.Dispose();
    }
}
