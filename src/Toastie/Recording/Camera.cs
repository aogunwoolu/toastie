using System;
using System.Threading;
using Vortice.MediaFoundation;

namespace Toastie.Recording;

/// <summary>
/// Reads a webcam on its own thread. Frames go to the on-screen bubble and, while recording, to a separate file,
/// so Studio can still change the camera's shape, size and corner afterwards.
/// </summary>
public sealed class Camera : IDisposable
{
    private readonly string _link;
    private Thread? _thread;
    private volatile bool _stop;
    private VideoWriter? _writer;
    private readonly object _lock = new();

    public int Width { get; private set; }
    public int Height { get; private set; }
    public string? Error { get; private set; }
    public Func<double>? Clock { get; set; }
    public bool Paused { get; set; }

    /// <summary>Raised on the camera thread with each frame (top-down BGRA).</summary>
    public event Action<byte[], int, int>? Frame;

    public Camera(string symbolicLink) => _link = symbolicLink;

    public void Start()
    {
        _thread = new Thread(Run) { IsBackground = true, Name = "Toastie camera" };
        _thread.SetApartmentState(ApartmentState.MTA);
        _thread.Start();
    }

    public void RecordTo(string path)
    {
        // Waits briefly for the camera to report its size.
        for (var i = 0; i < 40 && Width == 0 && Error is null; i++) Thread.Sleep(50);
        if (Width == 0) return;
        lock (_lock) _writer = new VideoWriter(path, Width & ~1, Height & ~1, 30, 0, 6_000_000);
    }

    public void StopRecording()
    {
        lock (_lock)
        {
            try { _writer?.Finish(); } catch { }
            _writer?.Dispose();
            _writer = null;
        }
    }

    private void Run()
    {
        try
        {
            Media.Start();
            using var attrs = MediaFactory.MFCreateAttributes(2);
            attrs.Set(CaptureDeviceAttributeKeys.SourceType, CaptureDeviceAttributeKeys.SourceTypeVidcap);
            attrs.Set(CaptureDeviceAttributeKeys.SourceTypeVidcapSymbolicLink, _link);
            using var source = MediaFactory.MFCreateDeviceSource(attrs);
            using var ra = MediaFactory.MFCreateAttributes(1);
            ra.Set(SourceReaderAttributeKeys.EnableVideoProcessing, 1u);
            using var reader = MediaFactory.MFCreateSourceReaderFromMediaSource(source, ra);

            // Prefer the native mode closest to 1280x720, then ask for RGB32.
            IMFMediaType? best = null;
            long bestScore = long.MaxValue;
            for (var i = 0; i < 200; i++)
            {
                IMFMediaType t;
                try { t = reader.GetNativeMediaType(SourceReaderIndex.FirstVideoStream, i); } catch { break; }
                MediaFactory.UnpackSize(t.GetUInt64(MediaTypeAttributeKeys.FrameSize), out var w, out var h);
                var score = Math.Abs((long)w * h - 1280L * 720);
                if (score < bestScore) { best?.Dispose(); best = t; bestScore = score; } else t.Dispose();
            }
            if (best is not null)
            {
                try { reader.SetCurrentMediaType(SourceReaderIndex.FirstVideoStream, best); } catch { }
                best.Dispose();
            }
            using (var rgb = MediaFactory.MFCreateMediaType())
            {
                rgb.Set(MediaTypeAttributeKeys.MajorType, MediaTypeGuids.Video);
                rgb.Set(MediaTypeAttributeKeys.Subtype, VideoFormatGuids.Rgb32);
                reader.SetCurrentMediaType(SourceReaderIndex.FirstVideoStream, rgb);
            }
            int stride;
            using (var current = reader.GetCurrentMediaType(SourceReaderIndex.FirstVideoStream))
            {
                MediaFactory.UnpackSize(current.GetUInt64(MediaTypeAttributeKeys.FrameSize), out var w, out var h);
                Width = (int)w;
                Height = (int)h;
                stride = (int)MediaFactory.MFGetAttributeUInt32(current, MediaTypeAttributeKeys.DefaultStride, (uint)(w * 4));
            }

            var frame = new byte[Width * Height * 4];
            var even = new byte[(Width & ~1) * (Height & ~1) * 4];
            while (!_stop)
            {
                using var sample = reader.ReadSample(SourceReaderIndex.FirstVideoStream, SourceReaderControlFlag.None, out _, out var flags, out _);
                if ((flags & SourceReaderFlag.EndOfStream) != 0) break;
                if (sample is null) continue;
                using (var buffer = sample.ConvertToContiguousBuffer())
                {
                    buffer.Lock(out var src, out _, out _);
                    try
                    {
                        var row = Width * 4;
                        for (var y = 0; y < Height; y++)
                        {
                            var srcRow = stride < 0 ? src + (Height - 1 - y) * row : src + y * Math.Abs(stride);
                            System.Runtime.InteropServices.Marshal.Copy(srcRow, frame, y * row, row);
                        }
                    }
                    finally { buffer.Unlock(); }
                }
                Frame?.Invoke(frame, Width, Height);

                lock (_lock)
                {
                    if (_writer is null || Paused || Clock is null) continue;
                    var ew = Width & ~1;
                    var eh = Height & ~1;
                    for (var y = 0; y < eh; y++) Buffer.BlockCopy(frame, y * Width * 4, even, y * ew * 4, ew * 4);
                    try { _writer.WriteVideo(even, (long)(Clock() * Media.Second), Media.Second / 30); } catch { }
                }
            }
        }
        catch (Exception ex)
        {
            Error = "Couldn't start the camera. Check that it isn't in use, and that Windows lets desktop apps use it.";
            App.Log(ex);
        }
    }

    public void Dispose()
    {
        _stop = true;
        _thread?.Join(1500);
        StopRecording();
    }
}
