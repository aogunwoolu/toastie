using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Threading;
using Toastie.Capture;
using static Toastie.Native;

namespace Toastie.Recording;

/// <summary>
/// One screen recording, from the countdown to the thumbnail. The screen, each sound source and the camera are
/// written to separate tracks with a log of the pointer, clicks and shortcuts; the finished MP4 or GIF is then
/// made from those, so Studio can redo it any way you like.
/// </summary>
public sealed class Recorder
{
    private readonly App _app;
    private readonly RECT _area;
    private readonly bool _gif;
    private readonly Stopwatch _clock = new();
    private TimeSpan _pausedTotal;
    private DateTime? _pausedAt;
    private Thread? _thread;
    private volatile bool _stop;
    private volatile bool _discard;
    private RecordingBar? _bar;
    private AreaOutline? _outline;
    private CameraBubble? _bubble;
    private Camera? _camera;
    private AudioSource? _system, _mic;
    private InputLog? _log;
    private RecordingInfo _info = new();
    private string _id = "";
    private readonly DispatcherTimer _tick = new() { Interval = TimeSpan.FromMilliseconds(250) };
    private TaskCompletionSource? _finished;
    private int _droppedFrames;

    public event Action? Finished;
    public event Action? Tick;

    public bool Paused => _pausedAt is not null;
    public bool MicOn { get; private set; }
    public bool CameraOn { get; private set; }
    public bool HasMic => _mic is not null;
    public bool HasCamera => _camera is not null;

    /// <summary>Recording time so far, not counting pauses, in seconds.</summary>
    public double Elapsed => (_clock.Elapsed - _pausedTotal - (_pausedAt is { } p ? DateTime.UtcNow - p : TimeSpan.Zero)).TotalSeconds;

    public Recorder(App app, Selection sel, bool gif)
    {
        _app = app;
        _gif = gif;
        // H.264 needs even sizes.
        var r = sel.Rect;
        _area = new RECT(r.Left, r.Top, r.Left + (r.Width & ~1), r.Top + (r.Height & ~1));
        _tick.Tick += (_, _) => { _bar?.Update(); Tick?.Invoke(); };
    }

    public async Task Start()
    {
        try { await Begin(); }
        catch (Exception ex)
        {
            // A device that won't open used to leave Toastie believing it was still recording.
            App.Log(ex);
            _stop = true;
            Cleanup();
            DeleteFiles();
            Finished?.Invoke();
            Notice.Show("Couldn't start recording.", ex.Message);
        }
    }

    /// <summary>Room to finish the video as well as record it.</summary>
    private const long EnoughSpace = 1024L * 1024 * 1024, TooLittleSpace = 400L * 1024 * 1024;
    private static long FreeSpace() => new DriveInfo(Path.GetPathRoot(Path.GetFullPath(History.Folder))!).AvailableFreeSpace;

    private async Task Begin()
    {
        if (FreeSpace() < EnoughSpace) throw new IOException("There's less than 1 GB free on this drive. Free some space and try again.");
        var s = _app.Settings;
        var mon = MonitorAt((_area.Left + _area.Right) / 2, (_area.Top + _area.Bottom) / 2);

        _outline = new AreaOutline(_area);
        _outline.Show();

        if (!string.IsNullOrEmpty(s.Camera))
        {
            _camera = new Camera(s.Camera);
            _bubble = new CameraBubble(_camera, _area);
            _camera.Start();
            _bubble.Show();
            CameraOn = true;
        }

        if (s.RecordCountdown > 0 && !await Countdown.Run(s.RecordCountdown, _area, "Recording starts soon. Esc cancels.", takeKeyboard: true))
        {
            Cleanup();
            Finished?.Invoke();
            return;
        }

        if (s.SystemAudio) _system = AudioSource.System();
        if (!string.IsNullOrEmpty(s.Microphone))
        {
            _mic = AudioSource.Microphone(s.Microphone);
            if (_mic is null) Notice.Show("No microphone found.", "Recording without it.");
        }
        MicOn = _mic is not null;

        _id = History.NewId();
        var raw = History.PathFor(_id, ".raw.mp4");
        _info = new RecordingInfo
        {
            Width = _area.Width, Height = _area.Height, Fps = s.FrameRate, Scale = mon.Scale,
            HasSystemAudio = _system is not null, HasMicrophone = _mic is not null,
        };

        KeepAwake(true);
        _clock.Start();
        _log = new InputLog(_info, _area, () => Elapsed);
        _log.Start();
        if (_camera is not null)
        {
            _camera.Clock = () => Elapsed;
            var camFile = History.PathFor(_id, ".camera.mp4");
            await Task.Run(() => _camera.RecordTo(camFile));
            _info.CameraFile = camFile;
            if (_camera.Error is { } err) Notice.Show("Couldn't start the camera.", err);
        }
        _system?.Start();
        _mic?.Start();

        _finished = new TaskCompletionSource();
        _thread = new Thread(() => Run(raw)) { IsBackground = true, Name = "Toastie recorder", Priority = ThreadPriority.AboveNormal };
        _thread.SetApartmentState(ApartmentState.MTA);
        _thread.Start();

        _bar = new RecordingBar(this);
        _bar.ShowAt(() => _bar.PlaceNear(_area));
        _tick.Start();
        Announcer.Say("Recording.");
    }

    private void Run(string raw)
    {
        try
        {
            var fps = _info.Fps;
            var tracks = (_system is not null ? 1 : 0) + (_mic is not null ? 1 : 0);
            using var writer = new VideoWriter(raw, _area.Width, _area.Height, fps, tracks, Math.Clamp((long)(_area.Width * (long)_area.Height * fps * 0.35), 8_000_000, 80_000_000), crashProof: true);
            using var grab = new FrameGrabber(_area);
            var audioWritten = 0L; // stereo frames
            var buffer = new short[VideoWriter.AudioRate * 2];
            var frameLength = 1.0 / fps;
            var next = 0.0;
            var noted = 0.0;
            var notes = Path.ChangeExtension(raw, ".json");
            _log!.SaveSoFar(notes, 0);

            while (!_stop)
            {
                var t = Elapsed;
                if (t - noted > 5)
                {
                    noted = t;
                    _log!.SaveSoFar(notes, t);
                    if (FreeSpace() < TooLittleSpace) throw new IOException("The drive is nearly full.");
                }
                if (Paused) { Thread.Sleep(15); continue; }
                if (t < next) { Thread.Sleep(Math.Max(1, (int)((next - t) * 1000) - 1)); continue; }
                if (t - next > frameLength * 2) { _droppedFrames++; next = t; }

                grab.Grab(cursor: false);
                writer.WriteVideo(grab.Bits, grab.Stride, (long)(t * Media.Second), (long)(frameLength * Media.Second));
                _log!.FrameWritten(t);
                _log!.SampleCursor(t);
                next += frameLength;

                // Sound, pulled in step with the clock so it never drifts from the picture.
                var target = (long)(Elapsed * VideoWriter.AudioRate);
                var frames = (int)Math.Min(target - audioWritten, VideoWriter.AudioRate / 2);
                if (frames > 0)
                {
                    var when = (long)(audioWritten * Media.Second / VideoWriter.AudioRate);
                    var track = 0;
                    if (_system is not null) { _system.Read(buffer, frames); writer.WriteAudio(track++, buffer, frames * 2, when); }
                    if (_mic is not null)
                    {
                        _mic.Read(buffer, frames);
                        if (!MicOn) Array.Clear(buffer, 0, frames * 2);
                        writer.WriteAudio(track, buffer, frames * 2, when);
                    }
                    audioWritten += frames;
                }
            }
            _info.Seconds = Elapsed;
            writer.Finish();
        }
        catch (Exception ex)
        {
            // Keep what there is: the file can be read up to here.
            App.Log(ex);
            if (_info.Seconds <= 0) _info.Seconds = Elapsed;
            _app.Dispatcher.BeginInvoke(() =>
            {
                if (_discard) return;
                Notice.Show("Recording stopped early.", ex.Message + " Saving what was recorded.", 6);
                _ = End(keep: true);
            });
        }
        finally { _finished?.TrySetResult(); }
    }

    public void TogglePause()
    {
        if (_pausedAt is { } p)
        {
            _pausedTotal += DateTime.UtcNow - p;
            _pausedAt = null;
            _system?.Clear(); _mic?.Clear();
            if (_system is not null) _system.Paused = false;
            if (_mic is not null) _mic.Paused = false;
            if (_log is not null) _log.Paused = false;
            if (_camera is not null) _camera.Paused = !CameraOn;
            Announcer.Say("Recording.");
        }
        else
        {
            _pausedAt = DateTime.UtcNow;
            if (_system is not null) _system.Paused = true;
            if (_mic is not null) _mic.Paused = true;
            if (_log is not null) _log.Paused = true;
            if (_camera is not null) _camera.Paused = true;
            Announcer.Say("Paused.");
        }
        _bar?.Update();
        Tick?.Invoke();
    }

    public void ToggleMic()
    {
        if (_mic is null) return;
        MicOn = !MicOn;
        _bar?.Update();
    }

    public void ToggleCamera()
    {
        if (_camera is null) return;
        CameraOn = !CameraOn;
        _camera.Paused = !CameraOn || Paused;
        if (CameraOn) _bubble?.Show(); else _bubble?.Hide();
        _bar?.Update();
    }

    /// <summary>Throws away what's been recorded and starts again on the same area.</summary>
    public async Task Restart()
    {
        await End(keep: false);
        await _app.StartRecording(new Selection(_area, IntPtr.Zero, "", null, false), _gif);
    }

    public async Task Delete() => await End(keep: false);

    public async Task Stop() => await End(keep: true);

    public void Discard()
    {
        _discard = true;
        _stop = true;
        _thread?.Join(2000);
        Cleanup();
        DeleteFiles();
    }

    private bool _ending;

    private async Task End(bool keep)
    {
        if (_ending) return;
        _ending = true;
        _tick.Stop();
        if (_pausedAt is not null) TogglePause();
        _stop = true;
        if (_finished is not null) await _finished.Task;
        _camera?.StopRecording();
        _log?.Dispose();
        _bar?.Saving();

        var raw = History.PathFor(_id, ".raw.mp4");
        if (!keep || _discard || _id.Length == 0 || !File.Exists(raw))
        {
            Cleanup();
            DeleteFiles();
            Finished?.Invoke();
            if (!keep) Announcer.Say("Recording deleted.");
            return;
        }

        _info.Save(Path.ChangeExtension(raw, ".json"));
        await Task.Run(() => Mp4.MakeOrdinary(raw, _info.Frames));
        var project = StudioProject.FromSettings(_app.Settings, _gif);
        var output = History.PathFor(_id, _gif ? ".gif" : ".mp4");
        try
        {
            var progress = new Progress<double>(v => _bar?.Saving(v));
            await VideoRenderer.Export(raw, _info, project, output, progress, CancellationToken.None);
            await Task.Run(() => VideoRenderer.Poster(raw, _info, project, Path.ChangeExtension(raw, ".poster.png")));
        }
        catch (Exception ex)
        {
            App.Log(ex);
            Notice.Show("Couldn't finish the recording.", "The original is kept, and Toastie tries again next time it starts. " + ex.Message, 6);
            try { File.Delete(output); } catch { } // half a video
        }

        var item = new CaptureItem
        {
            Id = _id, Kind = _gif ? CaptureKind.Gif : CaptureKind.Recording, Created = DateTime.Now,
            File = output, Raw = raw, Width = _area.Width, Height = _area.Height, Seconds = _info.Seconds, Source = "Recording",
        };
        Cleanup();
        Finished?.Invoke();
        if (!File.Exists(output)) return;
        _app.History.Add(item);
        _app.Captures.Finish(item, null);
        if (_app.Settings.OpenStudioAfterRecording) _app.OpenStudio(item);
    }

    /// <summary>
    /// Finishes recordings that were cut off by a crash, a power cut or a full disk, and adds them to the history.
    /// One that can't be read is renamed so it isn't tried again.
    /// </summary>
    public static async Task RecoverUnfinished(App app)
    {
        await Task.Delay(TimeSpan.FromSeconds(5));
        foreach (var raw in app.History.UnfinishedRecordings())
        {
            if (app.Recording is not null) return; // next time; and it might be this one
            var id = Path.GetFileName(raw)[..^".raw.mp4".Length];
            var notes = Path.ChangeExtension(raw, ".json");
            var output = History.PathFor(id, ".mp4");
            try
            {
                await Task.Run(() =>
                {
                    List<double>? times = null;
                    try { times = RecordingInfo.Load(notes).Frames; } catch { } // the notes can be cut off too
                    Mp4.MakeOrdinary(raw, times);
                });
                var info = await Task.Run(() => Examine(raw, notes));
                info.Save(notes);
                var project = StudioProject.FromSettings(app.Settings, gif: false);
                await VideoRenderer.Export(raw, info, project, output, null, CancellationToken.None);
                await Task.Run(() => VideoRenderer.Poster(raw, info, project, Path.ChangeExtension(raw, ".poster.png")));
                var item = new CaptureItem
                {
                    Id = id, Kind = CaptureKind.Recording, Created = File.GetCreationTime(raw), File = output, Raw = raw,
                    Width = info.Width, Height = info.Height, Seconds = info.Seconds, Source = "Recording",
                };
                app.History.Add(item);
                if (app.Settings.SaveToFolder) app.Captures.SaveToFolder(item);
                app.Thumbnails.Add(item, quiet: true);
                Notice.Show("Recovered a recording.", $"It was cut off before it was saved. {Format.Long(info.Seconds)} were kept.", 6);
            }
            catch (Exception ex)
            {
                App.Log(ex);
                try { File.Delete(output); } catch { }
                try { File.Move(raw, raw[..^4] + ".unreadable.mp4", overwrite: true); } catch { }
            }
        }
    }

    /// <summary>The recording's notes, with its true length and size read from the video itself.</summary>
    private static RecordingInfo Examine(string raw, string notes)
    {
        RecordingInfo info;
        try { info = File.Exists(notes) ? RecordingInfo.Load(notes) : new(); } catch { info = new(); }
        using var video = new VideoReader(raw);
        info.Width = video.Width;
        info.Height = video.Height;
        if (info.Fps <= 0) info.Fps = 30;
        var frame = new byte[video.Width * video.Height * 4];
        var last = 0L;
        for (long t; (t = video.ReadFrame(frame)) >= 0;) last = t;
        info.Seconds = last / (double)Media.Second + 1.0 / info.Fps;
        if (info.Seconds < 0.5) throw new InvalidDataException("There's nothing in this recording.");
        // The camera's file isn't crash-proof. Without it the screen recording is still worth having.
        if (info.CameraFile is { } cam) try { using var _ = new VideoReader(cam); } catch { info.CameraFile = null; }
        return info;
    }

    private void Cleanup()
    {
        KeepAwake(false);
        _tick.Stop();
        _bar?.Close();
        _bar = null;
        _outline?.Close();
        _outline = null;
        _bubble?.Close();
        _bubble = null;
        _camera?.Dispose();
        _camera = null;
        _system?.Dispose();
        _mic?.Dispose();
        _system = _mic = null;
        _log?.Dispose();
    }

    private void DeleteFiles()
    {
        if (_id.Length == 0) return;
        foreach (var ext in new[] { ".raw.mp4", ".raw.json", ".raw.json.tmp", ".raw.poster.png", ".camera.mp4", ".mp4", ".gif" })
        {
            try { File.Delete(History.PathFor(_id, ext)); } catch { }
        }
    }
}
