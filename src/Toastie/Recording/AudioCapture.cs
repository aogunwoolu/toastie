using System;
using NAudio.CoreAudioApi;
using NAudio.Wave;
using NAudio.Wave.SampleProviders;

namespace Toastie.Recording;

/// <summary>
/// One sound source (system sound or a microphone) turned into 48 kHz stereo, ready to be pulled in step with
/// the recording clock. Silence comes out when the source is quiet, so the track never drifts.
/// </summary>
public sealed class AudioSource : IDisposable
{
    private readonly WasapiCapture _capture;
    private readonly BufferedWaveProvider _buffer;
    private readonly ISampleProvider _output;
    private float[] _floats = new float[9600];

    public bool Paused { get; set; }

    private AudioSource(WasapiCapture capture)
    {
        _capture = capture;
        _buffer = new BufferedWaveProvider(capture.WaveFormat)
        {
            BufferDuration = TimeSpan.FromSeconds(3), DiscardOnBufferOverflow = true, ReadFully = true,
        };
        ISampleProvider s = _buffer.ToSampleProvider();
        if (s.WaveFormat.Channels == 1) s = new MonoToStereoSampleProvider(s);
        else if (s.WaveFormat.Channels > 2) s = new DownmixToStereo(s);
        if (s.WaveFormat.SampleRate != VideoWriter.AudioRate) s = new WdlResamplingSampleProvider(s, VideoWriter.AudioRate);
        _output = s;
        _capture.DataAvailable += (_, e) => { if (!Paused) _buffer.AddSamples(e.Buffer, 0, e.BytesRecorded); };
    }

    public static AudioSource? System()
    {
        try { return new AudioSource(new WasapiLoopbackCapture()); }
        catch { return null; }
    }

    public static AudioSource? Microphone(string id)
    {
        try { return Devices.Microphone(id) is { } d ? new AudioSource(new WasapiCapture(d) { ShareMode = AudioClientShareMode.Shared }) : null; }
        catch { return null; }
    }

    public void Start() => _capture.StartRecording();

    /// <summary>Drops whatever is buffered, so sound from a pause doesn't come out after it.</summary>
    public void Clear() => _buffer.ClearBuffer();

    /// <summary>Fills <paramref name="dest"/> with <paramref name="frames"/> stereo frames as 16-bit samples.</summary>
    public void Read(short[] dest, int frames)
    {
        var n = frames * 2;
        if (_floats.Length < n) _floats = new float[n];
        var got = _output.Read(_floats, 0, n);
        for (var i = 0; i < n; i++)
        {
            var v = i < got ? _floats[i] : 0f;
            dest[i] = (short)Math.Clamp(v * 32767f, -32768f, 32767f);
        }
    }

    public void Dispose()
    {
        try { _capture.StopRecording(); } catch { }
        _capture.Dispose();
    }

    /// <summary>Folds surround sound down to two channels.</summary>
    private sealed class DownmixToStereo : ISampleProvider
    {
        private readonly ISampleProvider _src;
        private float[] _buf = Array.Empty<float>();
        public WaveFormat WaveFormat { get; }
        public DownmixToStereo(ISampleProvider src)
        {
            _src = src;
            WaveFormat = WaveFormat.CreateIeeeFloatWaveFormat(src.WaveFormat.SampleRate, 2);
        }
        public int Read(float[] buffer, int offset, int count)
        {
            var ch = _src.WaveFormat.Channels;
            var frames = count / 2;
            if (_buf.Length < frames * ch) _buf = new float[frames * ch];
            var got = _src.Read(_buf, 0, frames * ch) / ch;
            for (var f = 0; f < got; f++)
            {
                float l = _buf[f * ch], r = _buf[f * ch + 1];
                if (ch > 2) { var c = _buf[f * ch + 2] * 0.7f; l += c; r += c; }
                if (ch > 5) { l += _buf[f * ch + 4] * 0.5f; r += _buf[f * ch + 5] * 0.5f; }
                buffer[offset + f * 2] = Math.Clamp(l, -1, 1);
                buffer[offset + f * 2 + 1] = Math.Clamp(r, -1, 1);
            }
            return got * 2;
        }
    }
}
