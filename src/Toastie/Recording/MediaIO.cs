using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Threading;
using Vortice.MediaFoundation;

namespace Toastie.Recording;

/// <summary>Starts Media Foundation once for the whole app. Everything here uses Windows' own encoders and decoders.</summary>
public static class Media
{
    private static int _started;

    public static void Start()
    {
        if (Interlocked.Exchange(ref _started, 1) == 0) MediaFactory.MFStartup(true).CheckError();
    }

    /// <summary>Times in Media Foundation are in 100-nanosecond units.</summary>
    public const long Second = 10_000_000;
}

/// <summary>
/// Writes an MP4: one H.264 video track and any number of AAC audio tracks. Frames go in as top-down BGRA;
/// audio as 16-bit stereo at 48 kHz. Windows picks a hardware encoder when there is one.
/// </summary>
public sealed class VideoWriter : IDisposable
{
    public const int AudioRate = 48000;
    private readonly IMFSinkWriter _writer;
    private readonly int _video = -1;
    private readonly List<int> _audio = new();
    private readonly int _width, _height, _fps;
    private bool _finished;

    public int Width => _width;
    public int Height => _height;

    public VideoWriter(string path, int width, int height, int fps, int audioTracks, long bitrate = 0, bool crashProof = false)
    {
        Media.Start();
        _width = width;
        _height = height;
        _fps = fps;
        using var attrs = MediaFactory.MFCreateAttributes(3);
        // Fragmented MP4: written in pieces that each stand alone, so everything up to a crash can still be read.
        // An ordinary MP4 is unreadable until it has been finished.
        if (crashProof) attrs.Set(new Guid("150ff23f-4abc-478b-ac4f-e1916fba1cca"), new Guid("9ba876f1-419f-4b77-a1e0-35959d9d4004"));
        attrs.Set(SinkWriterAttributeKeys.ReadwriteEnableHardwareTransforms, 1u);
        attrs.Set(SinkWriterAttributeKeys.DisableThrottling, 1u);
        _writer = MediaFactory.MFCreateSinkWriterFromURL(path, null!, attrs);

        if (bitrate <= 0) bitrate = Math.Clamp((long)(width * (long)height * fps * 0.12), 2_000_000, 60_000_000);
        using (var output = MediaFactory.MFCreateMediaType())
        {
            output.Set(MediaTypeAttributeKeys.MajorType, MediaTypeGuids.Video);
            output.Set(MediaTypeAttributeKeys.Subtype, VideoFormatGuids.H264);
            output.Set(MediaTypeAttributeKeys.AvgBitrate, (uint)bitrate);
            output.Set(MediaTypeAttributeKeys.InterlaceMode, 2u); // progressive
            output.Set(MediaTypeAttributeKeys.FrameSize, MediaFactory.PackSize((uint)width, (uint)height));
            output.Set(MediaTypeAttributeKeys.FrameRate, MediaFactory.Pack2UInt32AsUInt64((uint)fps, 1));
            output.Set(MediaTypeAttributeKeys.PixelAspectRatio, MediaFactory.Pack2UInt32AsUInt64(1, 1));
            output.Set(MediaTypeAttributeKeys.Mpeg2Profile, 100u); // High
            _video = _writer.AddStream(output);
        }
        using (var input = MediaFactory.MFCreateMediaType())
        {
            input.Set(MediaTypeAttributeKeys.MajorType, MediaTypeGuids.Video);
            input.Set(MediaTypeAttributeKeys.Subtype, VideoFormatGuids.Rgb32);
            input.Set(MediaTypeAttributeKeys.InterlaceMode, 2u);
            input.Set(MediaTypeAttributeKeys.FrameSize, MediaFactory.PackSize((uint)width, (uint)height));
            input.Set(MediaTypeAttributeKeys.FrameRate, MediaFactory.Pack2UInt32AsUInt64((uint)fps, 1));
            input.Set(MediaTypeAttributeKeys.PixelAspectRatio, MediaFactory.Pack2UInt32AsUInt64(1, 1));
            input.Set(MediaTypeAttributeKeys.DefaultStride, (uint)(width * 4)); // positive: rows run top to bottom
            // Some encoders (Windows' own, used when there's no hardware one) reorder frames to save space. A fragmented MP4
            // written that way comes back with frames late, out of order or missing, so ask for none of it.
            using var options = MediaFactory.MFCreateAttributes(1);
            if (crashProof) options.Set(new Guid("8d390aac-dc5c-4200-b57f-814d04babab2"), 0u); // CODECAPI_AVEncMPVDefaultBPictureCount
            _writer.SetInputMediaType(_video, input, options);
        }

        for (var i = 0; i < audioTracks; i++)
        {
            using var output = MediaFactory.MFCreateMediaType();
            output.Set(MediaTypeAttributeKeys.MajorType, MediaTypeGuids.Audio);
            output.Set(MediaTypeAttributeKeys.Subtype, AudioFormatGuids.Aac);
            output.Set(MediaTypeAttributeKeys.AudioBitsPerSample, 16u);
            output.Set(MediaTypeAttributeKeys.AudioSamplesPerSecond, (uint)AudioRate);
            output.Set(MediaTypeAttributeKeys.AudioNumChannels, 2u);
            output.Set(MediaTypeAttributeKeys.AudioAvgBytesPerSecond, 24000u);
            var stream = _writer.AddStream(output);
            using var input = MediaFactory.MFCreateMediaType();
            input.Set(MediaTypeAttributeKeys.MajorType, MediaTypeGuids.Audio);
            input.Set(MediaTypeAttributeKeys.Subtype, AudioFormatGuids.Pcm);
            input.Set(MediaTypeAttributeKeys.AudioBitsPerSample, 16u);
            input.Set(MediaTypeAttributeKeys.AudioSamplesPerSecond, (uint)AudioRate);
            input.Set(MediaTypeAttributeKeys.AudioNumChannels, 2u);
            input.Set(MediaTypeAttributeKeys.AudioBlockAlignment, 4u);
            input.Set(MediaTypeAttributeKeys.AudioAvgBytesPerSecond, (uint)(AudioRate * 4));
            _writer.SetInputMediaType(stream, input, null!);
            _audio.Add(stream);
        }
        _writer.BeginWriting();
    }

    /// <summary>Writes one frame of top-down BGRA pixels. Time and duration are in 100 ns units.</summary>
    public void WriteVideo(IntPtr pixels, int stride, long time, long duration = 0)
    {
        var size = _width * 4 * _height;
        using var buffer = MediaFactory.MFCreateMemoryBuffer(size);
        buffer.Lock(out var dest, out _, out _);
        try
        {
            if (stride == _width * 4) CopyMemory(dest, pixels, (uint)size);
            else for (var y = 0; y < _height; y++) CopyMemory(dest + y * _width * 4, pixels + y * stride, (uint)(_width * 4));
        }
        finally { buffer.Unlock(); }
        buffer.CurrentLength = size;
        using var sample = MediaFactory.MFCreateSample();
        sample.AddBuffer(buffer);
        sample.SampleTime = time;
        sample.SampleDuration = duration > 0 ? duration : Media.Second / _fps;
        _writer.WriteSample(_video, sample);
    }

    public void WriteVideo(byte[] pixels, long time, long duration = 0)
    {
        var h = GCHandle.Alloc(pixels, GCHandleType.Pinned);
        try { WriteVideo(h.AddrOfPinnedObject(), _width * 4, time, duration); }
        finally { h.Free(); }
    }

    /// <summary>Writes interleaved 16-bit stereo samples to an audio track.</summary>
    public void WriteAudio(int track, short[] samples, int count, long time)
    {
        if (track < 0 || track >= _audio.Count || count <= 0) return;
        var bytes = count * 2;
        using var buffer = MediaFactory.MFCreateMemoryBuffer(bytes);
        buffer.Lock(out var dest, out _, out _);
        try { Marshal.Copy(samples, 0, dest, count); }
        finally { buffer.Unlock(); }
        buffer.CurrentLength = bytes;
        using var sample = MediaFactory.MFCreateSample();
        sample.AddBuffer(buffer);
        sample.SampleTime = time;
        sample.SampleDuration = (long)(count / 2) * Media.Second / AudioRate;
        _writer.WriteSample(_audio[track], sample);
    }

    public void Finish()
    {
        if (_finished) return;
        _finished = true;
        _writer.Finalize();
    }

    public void Dispose()
    {
        try { Finish(); } catch { }
        _writer.Dispose();
    }

    [DllImport("kernel32.dll", EntryPoint = "RtlMoveMemory")]
    private static extern void CopyMemory(IntPtr dest, IntPtr src, uint count);
}

/// <summary>Turns a crash-proof recording into an ordinary MP4, which players and Studio can move around in.</summary>
public static class Mp4
{
    /// <summary>
    /// True if the frames are stored in the order they're shown. An encoder that ignored the request not to reorder them steps
    /// back every few frames; one that didn't steps back at the start of a piece at most.
    /// </summary>
    private static bool InOrder(string path)
    {
        using var reader = MediaFactory.MFCreateSourceReaderFromURL(path, null!);
        reader.SetStreamSelection(SourceReaderIndex.AllStreams, false);
        reader.SetStreamSelection(SourceReaderIndex.FirstVideoStream, true);
        int count = 0, back = 0;
        for (var before = long.MinValue;;)
        {
            using var sample = reader.ReadSample(SourceReaderIndex.FirstVideoStream, SourceReaderControlFlag.None, out _, out var flags, out var time);
            if (sample is not null) { count++; if (time < before) back++; before = time; }
            if ((flags & (SourceReaderFlag.EndOfStream | SourceReaderFlag.Error)) != 0) break;
        }
        return back <= 1 + count / 20;
    }

    private static readonly Guid KeyFrame = new("9cdf01d8-a0f0-43ba-b077-eaa06cbd728a"); // MFSampleExtension_CleanPoint

    /// <summary>True if an H.264 frame can be drawn without any before it: its first slice is of type 5 (IDR).</summary>
    private static bool StandsAlone(IMFSample sample)
    {
        using var buffer = sample.ConvertToContiguousBuffer();
        buffer.Lock(out var start, out _, out var length);
        try
        {
            unsafe
            {
                var b = new ReadOnlySpan<byte>((void*)start, length);
                var marked = b.Length > 4 && b[0] == 0 && b[1] == 0 && (b[2] == 1 || (b[2] == 0 && b[3] == 1));
                for (var i = 0; i + 4 < b.Length;)
                {
                    int at; // the unit's first byte, whose low five bits are its type
                    if (marked)
                    {
                        var next = b[i..].IndexOf("\0\0\u0001"u8);
                        if (next < 0) return false;
                        at = i + next + 3;
                        i = at;
                    }
                    else
                    {
                        at = i + 4;
                        i = at + System.Buffers.Binary.BinaryPrimitives.ReadInt32BigEndian(b[i..]);
                        if (i <= at) return false;
                    }
                    if (at >= b.Length) return false;
                    if ((b[at] & 31) is var kind && kind is 1 or 5) return kind == 5;
                }
                return false;
            }
        }
        finally { buffer.Unlock(); }
    }

    /// <summary>True for a fragmented MP4: one with "moof" boxes at its top level.</summary>
    public static bool IsInPieces(string path)
    {
        try
        {
            using var f = new System.IO.FileStream(path, System.IO.FileMode.Open, System.IO.FileAccess.Read, System.IO.FileShare.ReadWrite | System.IO.FileShare.Delete);
            var head = new byte[16];
            while (f.Read(head, 0, 16) >= 8)
            {
                long size = System.Buffers.Binary.BinaryPrimitives.ReadUInt32BigEndian(head);
                var type = System.Text.Encoding.ASCII.GetString(head, 4, 4);
                if (type == "moof") return true;
                if (size == 1) size = System.Buffers.Binary.BinaryPrimitives.ReadInt64BigEndian(head.AsSpan(8));
                if (size < 8) return false; // runs to the end of the file
                f.Position += size - 16;
                if (f.Position >= f.Length) return false;
            }
        }
        catch { }
        return false;
    }

    /// <summary>Copies the compressed picture and sound as they are, so it's quick and loses nothing. Leaves the file alone if it can't.</summary>
    /// <param name="times">When each frame was recorded, in seconds. Windows gets the start of each piece of a crash-proof file
    /// wrong by up to a quarter of a second, which would put the picture out of step with the sound.</param>
    public static bool MakeOrdinary(string path, IReadOnlyList<double>? times = null)
    {
        var tmp = path + ".ordinary.mp4";
        try
        {
            Media.Start();
            var retime = times is { Count: > 1 } && InOrder(path);
            var frame = 0;
            var step = retime ? (times![^1] - times[0]) / (times.Count - 1) : 0;
            // Frames recorded after the last note was saved carry on at the usual pace.
            double At(int i) => i < times!.Count ? times[i] : times[^1] + (i - times.Count + 1) * step;
            using (var attrs = MediaFactory.MFCreateAttributes(1))
            using (var reader = MediaFactory.MFCreateSourceReaderFromURL(path, null!))
            {
                attrs.Set(SinkWriterAttributeKeys.DisableThrottling, 1u);
                using var writer = MediaFactory.MFCreateSinkWriterFromURL(tmp, null!, attrs);
                var streams = new List<int>();
                var video = -1;
                for (var i = 0; i < 16; i++)
                {
                    IMFMediaType type;
                    try { type = reader.GetNativeMediaType(i, 0); } catch { break; }
                    using (type)
                    {
                        reader.SetStreamSelection(i, true);
                        if (type.GetGUID(MediaTypeAttributeKeys.MajorType) == MediaTypeGuids.Video) video = i;
                        var to = writer.AddStream(type);
                        writer.SetInputMediaType(to, type, null!);
                        streams.Add(to);
                    }
                }
                if (streams.Count == 0) return false;
                writer.BeginWriting();
                // One stream at a time would hold the whole file in memory; reading whichever is next keeps them level.
                for (var open = streams.Count; open > 0;)
                {
                    using var sample = reader.ReadSample(SourceReaderIndex.AnyStream, SourceReaderControlFlag.None, out var from, out var flags, out _);
                    if (sample is not null)
                    {
                        // Reading a file in pieces, Windows marks the first frame of a piece as a key frame when it isn't one.
                        // Copied across, that would send players to a frame they can't draw, so look at the picture itself.
                        if (from == video) sample.Set(KeyFrame, StandsAlone(sample) ? 1u : 0u);
                        if (from == video && retime)
                        {
                            var at = (long)(At(frame) * Media.Second);
                            sample.SampleTime = at;
                            sample.SampleDuration = Math.Max(1, (long)(At(frame + 1) * Media.Second) - at);
                            frame++;
                        }
                        writer.WriteSample(streams[from], sample);
                    }
                    if ((flags & SourceReaderFlag.EndOfStream) != 0) open--;
                    else if ((flags & SourceReaderFlag.Error) != 0) return false;
                }
                writer.Finalize();
            }
            System.IO.File.Move(tmp, path, overwrite: true);
            return true;
        }
        catch (Exception ex) { App.Log(ex); return false; }
        finally { try { System.IO.File.Delete(tmp); } catch { } }
    }
}

/// <summary>Reads an MP4 back as top-down BGRA frames, or as 16-bit stereo 48 kHz audio from one of its tracks.</summary>
public sealed class VideoReader : IDisposable
{
    private IMFSourceReader _reader;
    private readonly bool _audio;
    private readonly string _path;
    private bool _touched; // anything read or moved since opening
    private readonly bool _pieces; // a crash-proof recording that hasn't been made ordinary
    private long _at;
    public int Width { get; }
    public int Height { get; }
    public int Stride { get; private set; }
    public long Duration { get; }
    public bool Ended { get; private set; }

    /// <summary>Opens the video track, or audio track number <paramref name="audioTrack"/> (0 is the first).</summary>
    public VideoReader(string path, int audioTrack = -1)
    {
        _path = path;
        _pieces = Mp4.IsInPieces(path);
        Media.Start();
        using var attrs = MediaFactory.MFCreateAttributes(2);
        attrs.Set(SourceReaderAttributeKeys.EnableVideoProcessing, 1u);
        _reader = MediaFactory.MFCreateSourceReaderFromURL(path, attrs);
        _audio = audioTrack >= 0;
        _track = audioTrack;
        _reader.SetStreamSelection(SourceReaderIndex.AllStreams, false);

        try
        {
            var v = _reader.GetPresentationAttribute(SourceReaderIndex.MediaSource, PresentationDescriptionAttributeKeys.Duration);
            Duration = v.Value is ulong u ? (long)u : v.Value is long l ? l : 0;
        }
        catch { }

        if (!_audio)
        {
            _reader.SetStreamSelection(SourceReaderIndex.FirstVideoStream, true);
            using var type = MediaFactory.MFCreateMediaType();
            type.Set(MediaTypeAttributeKeys.MajorType, MediaTypeGuids.Video);
            type.Set(MediaTypeAttributeKeys.Subtype, VideoFormatGuids.Rgb32);
            _reader.SetCurrentMediaType(SourceReaderIndex.FirstVideoStream, type);
            using var current = _reader.GetCurrentMediaType(SourceReaderIndex.FirstVideoStream);
            MediaFactory.UnpackSize(current.GetUInt64(MediaTypeAttributeKeys.FrameSize), out var w, out var h);
            Width = (int)w;
            Height = (int)h;
            Stride = StrideOf(current);
        }
        else
        {
            var index = AudioStreamIndex(audioTrack);
            if (index < 0) throw new InvalidOperationException("No such audio track.");
            _stream = index;
            _reader.SetStreamSelection(index, true);
            using var type = MediaFactory.MFCreateMediaType();
            type.Set(MediaTypeAttributeKeys.MajorType, MediaTypeGuids.Audio);
            type.Set(MediaTypeAttributeKeys.Subtype, AudioFormatGuids.Pcm);
            type.Set(MediaTypeAttributeKeys.AudioBitsPerSample, 16u);
            type.Set(MediaTypeAttributeKeys.AudioSamplesPerSecond, (uint)VideoWriter.AudioRate);
            type.Set(MediaTypeAttributeKeys.AudioNumChannels, 2u);
            type.Set(MediaTypeAttributeKeys.AudioBlockAlignment, 4u);
            type.Set(MediaTypeAttributeKeys.AudioAvgBytesPerSecond, (uint)(VideoWriter.AudioRate * 4));
            _reader.SetCurrentMediaType(index, type);
        }
    }

    private readonly int _stream = (int)SourceReaderIndex.FirstVideoStream;
    private readonly int _track;

    private int AudioStreamIndex(int n)
    {
        var found = 0;
        for (var i = 0; i < 16; i++)
        {
            try
            {
                using var t = _reader.GetNativeMediaType(i, 0);
                if (t.GetGUID(MediaTypeAttributeKeys.MajorType) != MediaTypeGuids.Audio) continue;
                if (found++ == n) return i;
            }
            catch { break; }
        }
        return -1;
    }

    public static int AudioTracks(string path)
    {
        try
        {
            Media.Start();
            using var r = MediaFactory.MFCreateSourceReaderFromURL(path, null!);
            var count = 0;
            for (var i = 0; i < 16; i++)
            {
                try
                {
                    using var t = r.GetNativeMediaType(i, 0);
                    if (t.GetGUID(MediaTypeAttributeKeys.MajorType) == MediaTypeGuids.Audio) count++;
                }
                catch { break; }
            }
            return count;
        }
        catch { return 0; }
    }

    /// <summary>
    /// Moves to the last key frame at or before a time. In a crash-proof recording Windows either refuses or lands in the
    /// wrong place, so that is only ever read forwards: to go back, it's opened again from the start.
    /// </summary>
    public void Seek(long time)
    {
        if (time <= 0 && !_touched) return;
        var moved = false;
        if (!_pieces) try { _reader.SetCurrentPosition(Math.Max(0, time)); moved = true; } catch (SharpGen.Runtime.SharpGenException) { }
        if (!moved)
        {
            if (time >= _at && !Ended) return; // it's ahead: just keep reading
            using var again = new VideoReader(_path, _audio ? Math.Max(0, _track) : -1);
            (_reader, again._reader) = (again._reader, _reader);
            Stride = again.Stride;
            _touched = false;
            _at = 0;
        }
        Ended = false;
    }

    /// <summary>Reads the next video frame into <paramref name="dest"/> (top-down BGRA, Width*4 stride). Returns its time, or -1 at the end.</summary>
    public long ReadFrame(byte[] dest)
    {
        _touched = true;
        while (true)
        {
            using var sample = _reader.ReadSample(SourceReaderIndex.FirstVideoStream, SourceReaderControlFlag.None, out _, out var flags, out var time);
            // The decoder often settles its real output format (rows padded to a multiple of 16) only once the
            // first frame comes out, so look again whenever it says the type changed.
            if ((flags & SourceReaderFlag.CurrentMediaTypeChanged) != 0)
            {
                using var current = _reader.GetCurrentMediaType(SourceReaderIndex.FirstVideoStream);
                Stride = StrideOf(current);
            }
            if ((flags & SourceReaderFlag.EndOfStream) != 0 || sample is null)
            {
                if ((flags & SourceReaderFlag.EndOfStream) != 0) { Ended = true; return -1; }
                continue;
            }
            using var buffer = sample.ConvertToContiguousBuffer();
            var row = Width * 4;

            // A 2D buffer knows its own pitch, which is the only stride that's always right.
            using var buffer2D = buffer.QueryInterfaceOrNull<IMF2DBuffer>();
            if (buffer2D is not null)
            {
                buffer2D.Lock2D(out var scan0, out var pitch);
                try { CopyRows(scan0, pitch, dest, row); }
                finally { buffer2D.Unlock2D(); }
                return _at = time;
            }

            buffer.Lock(out var src, out _, out var length);
            try
            {
                var stride = Stride;
                if (stride == row) Marshal.Copy(src, dest, 0, Math.Min(length, dest.Length));
                else if (stride < 0) CopyRows(src + (Height - 1) * -stride, stride, dest, row); // bottom-up
                else CopyRows(src, stride, dest, row);
            }
            finally { buffer.Unlock(); }
            return _at = time;
        }
    }

    /// <summary>Copies Height rows of <paramref name="row"/> bytes, starting at the top row and stepping by pitch (negative for bottom-up).</summary>
    private void CopyRows(IntPtr top, int pitch, byte[] dest, int row)
    {
        var n = Math.Min(row, Math.Abs(pitch));
        for (var y = 0; y < Height; y++) Marshal.Copy(top + y * pitch, dest, y * row, n);
    }

    /// <summary>The row stride of a video type: its stated stride, else its frame width (which may be padded) times four.</summary>
    private int StrideOf(IMFMediaType type)
    {
        var fallback = (uint)(Width * 4);
        try
        {
            MediaFactory.UnpackSize(type.GetUInt64(MediaTypeAttributeKeys.FrameSize), out var w, out _);
            if (w >= Width) fallback = w * 4;
        }
        catch { }
        return (int)MediaFactory.MFGetAttributeUInt32(type, MediaTypeAttributeKeys.DefaultStride, fallback);
    }

    /// <summary>Reads all of an audio track as interleaved 16-bit stereo samples.</summary>
    public short[] ReadAllAudio()
    {
        _touched = true;
        var chunks = new List<short[]>();
        var total = 0;
        while (true)
        {
            using var sample = _reader.ReadSample(_stream, SourceReaderControlFlag.None, out _, out var flags, out var time);
            if ((flags & SourceReaderFlag.EndOfStream) != 0) break;
            if (sample is null) continue;
            using var buffer = sample.ConvertToContiguousBuffer();
            buffer.Lock(out var src, out _, out var length);
            try
            {
                // Place each chunk at its timestamp so gaps (pauses, dropped buffers) stay in sync.
                var at = (int)(time * VideoWriter.AudioRate / Media.Second) * 2;
                if (at > total) { chunks.Add(new short[at - total]); total = at; }
                var s = new short[length / 2];
                Marshal.Copy(src, s, 0, s.Length);
                chunks.Add(s);
                total += s.Length;
            }
            finally { buffer.Unlock(); }
        }
        var all = new short[total];
        var pos = 0;
        foreach (var c in chunks) { Array.Copy(c, 0, all, pos, c.Length); pos += c.Length; }
        return all;
    }

    public void Dispose() => _reader.Dispose();
}
