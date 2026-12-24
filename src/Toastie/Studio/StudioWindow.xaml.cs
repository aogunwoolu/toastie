using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using System.Windows.Threading;
using NAudio.Wave;
using Toastie.Recording;

namespace Toastie.Studio;

/// <summary>
/// Studio: trims, cuts and zooms a recording, and changes its frame, pointer, camera, keystrokes and sound,
/// all after the fact. The preview is drawn by the same renderer as the export.
/// </summary>
public partial class StudioWindow : Window
{
    private readonly App _app = App.Current;
    private readonly string _raw;
    private readonly string _projectPath;
    private readonly RecordingInfo _info;
    private StudioProject _p;
    private readonly List<string> _undo = new(), _redo = new();

    private VideoRenderer? _renderer;
    private readonly object _renderLock = new();
    private double? _pending;
    private bool _rendering;
    private WriteableBitmap? _bitmap;
    private byte[] _frame = Array.Empty<byte>();
    private bool _rebuild = true;

    private readonly DispatcherTimer _playTimer = new(DispatcherPriority.Render) { Interval = TimeSpan.FromMilliseconds(33) };
    private readonly Stopwatch _playClock = new();
    private double _playFrom;
    private short[] _mix = Array.Empty<short>();
    private NAudio.Wave.WasapiOut? _out;
    private CancellationTokenSource? _export;
    private double _length;

    public CaptureItem Item { get; }
    private bool Playing => _playTimer.IsEnabled;

    public StudioWindow(CaptureItem item)
    {
        Item = item;
        _raw = item.Raw!;
        _projectPath = System.IO.Path.ChangeExtension(_raw, ".studio.json");
        _info = RecordingInfo.Load(System.IO.Path.ChangeExtension(_raw, ".json"));
        _p = StudioProject.Load(_projectPath, _app.Settings, item.Kind == CaptureKind.Gif);
        InitializeComponent();
        Title = $"Studio: Recording {item.Created:yyyy-MM-dd HH.mm}";
        _length = _info.Seconds;

        TimelineView.Project = _p;
        TimelineView.Length = _length;
        TimelineView.Seek += t => { Pause(); ShowAt(t); };
        TimelineView.Editing += Checkpoint;
        TimelineView.Changed += Changed;
        TimelineView.SelectionChanged += BuildInspector;
        _playTimer.Tick += (_, _) => PlayTick();

        FormatBox.SelectedItem = FormatBox.Items.Cast<ComboBoxItem>().FirstOrDefault(i => (string)i.Tag == $"{_p.Format}:{(_p.Format == "GIF" ? 0 : _p.Height)}") ?? FormatBox.Items[0];
        BuildInspector();
        Refresh();
        Loaded += async (_, _) => await Open();
    }

    private async Task Open()
    {
        try
        {
            await Task.Run(() =>
            {
                var mix = VideoRenderer.MixAudio(_raw, _info, _p);
                _mix = mix;
            });
            TimelineView.Peaks = Peaks(_mix, 800);
            Loading.Visibility = Visibility.Collapsed;
            ShowAt(_p.In);
            _ = Task.Run(MakeThumbs);
        }
        catch (Exception ex)
        {
            Loading.Text = "Couldn't open this recording. " + ex.Message;
            App.Log(ex);
        }
    }

    private void MakeThumbs()
    {
        try
        {
            using var reader = new VideoReader(_raw);
            var frame = new byte[reader.Width * reader.Height * 4];
            var count = Math.Clamp((int)(_length / 2), 4, 40);
            var list = new List<(double, BitmapSource)>();
            for (var i = 0; i < count; i++)
            {
                var t = _length * (i + 0.5) / count;
                reader.Seek((long)(t * Media.Second));
                if (reader.ReadFrame(frame) < 0) break;
                var px = new Pixels(reader.Width, reader.Height, (byte[])frame.Clone());
                px.MakeOpaque();
                var scale = 80.0 / reader.Height;
                var small = new TransformedBitmap(px.ToBitmap(), new ScaleTransform(scale, scale));
                var frozen = new WriteableBitmap(small);
                frozen.Freeze();
                list.Add((t, frozen));
            }
            Dispatcher.BeginInvoke(() =>
            {
                TimelineView.Thumbs.Clear();
                TimelineView.Thumbs.AddRange(list);
                TimelineView.InvalidateVisual();
            });
        }
        catch (Exception ex) { App.Log(ex); }
    }

    private static float[] Peaks(short[] mix, int buckets)
    {
        if (mix.Length == 0) return Array.Empty<float>();
        var peaks = new float[buckets];
        var per = Math.Max(1, mix.Length / buckets);
        float max = 1;
        for (var b = 0; b < buckets; b++)
        {
            var m = 0;
            for (var i = b * per; i < Math.Min(mix.Length, (b + 1) * per); i += 8) m = Math.Max(m, Math.Abs((int)mix[i]));
            peaks[b] = m;
            max = Math.Max(max, m);
        }
        for (var b = 0; b < buckets; b++) peaks[b] /= max;
        return peaks.Any(p => p > 0.02) ? peaks : Array.Empty<float>();
    }

    // Preview

    private void ShowAt(double sourceTime)
    {
        TimelineView.SetPlayhead(sourceTime);
        UpdateTimecode();
        RequestFrame(sourceTime);
    }

    private void RequestFrame(double t)
    {
        lock (_renderLock)
        {
            _pending = t;
            if (_rendering) return;
            _rendering = true;
        }
        Task.Run(RenderLoop);
    }

    private void RenderLoop()
    {
        while (true)
        {
            double t;
            StudioProject project;
            lock (_renderLock)
            {
                if (_pending is null) { _rendering = false; return; }
                t = _pending.Value;
                _pending = null;
            }
            try
            {
                project = Dispatcher.Invoke(() => _p.Copy());
                if (_rebuild || _renderer is null)
                {
                    _renderer?.Dispose();
                    _renderer = new VideoRenderer(_raw, _info, project, previewWidth: 1280);
                    _rebuild = false;
                }
                var r = _renderer;
                if (_frame.Length != r.OutWidth * r.OutHeight * 4) _frame = new byte[r.OutWidth * r.OutHeight * 4];
                r.Compose(t, _frame);
                var copy = (byte[])_frame.Clone();
                int w = r.OutWidth, h = r.OutHeight;
                Dispatcher.BeginInvoke(() =>
                {
                    if (_bitmap is null || _bitmap.PixelWidth != w || _bitmap.PixelHeight != h)
                    {
                        _bitmap = new WriteableBitmap(w, h, 96, 96, PixelFormats.Bgr32, null);
                        Preview.Source = _bitmap;
                    }
                    _bitmap.WritePixels(new Int32Rect(0, 0, w, h), copy, w * 4, 0);
                }, DispatcherPriority.Render);
            }
            catch (Exception ex)
            {
                App.Log(ex);
                lock (_renderLock) { _rendering = false; }
                return;
            }
        }
    }

    // Playback

    private void Play()
    {
        if (Playing) return;
        var outLength = _p.Length(_length);
        var from = _p.ToOutput(TimelineView.Playhead, _length);
        if (from >= outLength - 0.05) from = 0;
        _playFrom = from;
        _playClock.Restart();
        _playTimer.Start();
        PlayButton.Content = "";
        PlayButton.ToolTip = "Pause (Space)";
        System.Windows.Automation.AutomationProperties.SetName(PlayButton, "Pause");

        try
        {
            var kept = VideoRenderer.KeptAudio(_mix, _p, _length);
            if (kept.Length > 0)
            {
                var bytes = new byte[kept.Length * 2];
                Buffer.BlockCopy(kept, 0, bytes, 0, bytes.Length);
                var stream = new RawSourceWaveStream(new MemoryStream(bytes), new WaveFormat(VideoWriter.AudioRate, 16, 2));
                stream.Position = Math.Min(stream.Length, (long)(from * VideoWriter.AudioRate) * 4);
                _out = new NAudio.Wave.WasapiOut(NAudio.CoreAudioApi.AudioClientShareMode.Shared, 120);
                _out.Init(stream);
                _out.Play();
            }
        }
        catch (Exception ex) { App.Log(ex); }
    }

    private void Pause()
    {
        if (!Playing) return;
        _playTimer.Stop();
        _playClock.Stop();
        _out?.Stop();
        _out?.Dispose();
        _out = null;
        PlayButton.Content = "";
        PlayButton.ToolTip = "Play (Space)";
        System.Windows.Automation.AutomationProperties.SetName(PlayButton, "Play");
    }

    private void PlayTick()
    {
        var tOut = _playFrom + _playClock.Elapsed.TotalSeconds;
        if (tOut >= _p.Length(_length)) { Pause(); ShowAt(_p.ToSource(_p.Length(_length), _length)); return; }
        ShowAt(_p.ToSource(tOut, _length));
    }

    private void UpdateTimecode()
    {
        var now = _p.ToOutput(TimelineView.Playhead, _length);
        Timecode.Text = Code(now);
        Total.Text = " / " + Code(_p.Length(_length));
    }

    private static string Code(double s) => TimeSpan.FromSeconds(Math.Max(0, s)).ToString(@"mm\:ss\.f");

    private void Play_Click(object sender, RoutedEventArgs e) { if (Playing) Pause(); else Play(); }
    private void Back_Click(object sender, RoutedEventArgs e) => Step(-1.0 / Math.Max(1, _info.Fps));
    private void Forward_Click(object sender, RoutedEventArgs e) => Step(1.0 / Math.Max(1, _info.Fps));

    private void Step(double seconds)
    {
        Pause();
        ShowAt(Math.Clamp(TimelineView.Playhead + seconds, 0, _length));
    }

    // Editing

    private void Checkpoint()
    {
        _undo.Add(System.Text.Json.JsonSerializer.Serialize(_p));
        if (_undo.Count > 200) _undo.RemoveAt(0);
        _redo.Clear();
    }

    private void Changed()
    {
        _rebuild = true;
        Refresh();
        TimelineView.InvalidateVisual();
        RequestFrame(TimelineView.Playhead);
        UpdateTimecode();
    }

    private void Edit(Action change)
    {
        Checkpoint();
        change();
        Changed();
    }

    private void Restore(string json)
    {
        _p = System.Text.Json.JsonSerializer.Deserialize<StudioProject>(json)!;
        TimelineView.Project = _p;
        TimelineView.ClearSelection();
        BuildInspector();
        Changed();
    }

    private void Undo_Click(object sender, RoutedEventArgs e)
    {
        if (_undo.Count == 0) return;
        _redo.Add(System.Text.Json.JsonSerializer.Serialize(_p));
        var json = _undo[^1];
        _undo.RemoveAt(_undo.Count - 1);
        Restore(json);
    }

    private void Redo_Click(object sender, RoutedEventArgs e)
    {
        if (_redo.Count == 0) return;
        _undo.Add(System.Text.Json.JsonSerializer.Serialize(_p));
        var json = _redo[^1];
        _redo.RemoveAt(_redo.Count - 1);
        Restore(json);
    }

    private void Refresh()
    {
        UndoButton.IsEnabled = _undo.Count > 0;
        RedoButton.IsEnabled = _redo.Count > 0;
    }

    private void Split_Click(object sender, RoutedEventArgs e) => TimelineView.Split();
    private void Cut_Click(object sender, RoutedEventArgs e) => TimelineView.DeleteSelected();
    private void Zoom_Click(object sender, RoutedEventArgs e) => TimelineView.AddZoom();

    private void Format_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (!IsLoaded || FormatBox.SelectedItem is not ComboBoxItem i) return;
        var parts = ((string)i.Tag).Split(':');
        Edit(() => { _p.Format = parts[0]; _p.Height = int.Parse(parts[1]); });
    }

    // Inspector

    private void BuildInspector()
    {
        Inspector.Children.Clear();

        Section("Background");
        var bg = Group();
        var swatches = new WrapPanel { Margin = new Thickness(10, 8, 10, 4) };
        void Swatch(string name, string? hex)
        {
            var r = new RadioButton
            {
                Style = (Style)FindResource("Swatch"), GroupName = "StudioBg", ToolTip = name,
                Background = hex is null ? (Brush)FindResource("DotCanvas") : new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex)),
                IsChecked = hex is null ? _p.Background == "None" : _p.Background == "Colour" && string.Equals(_p.Colour, hex, StringComparison.OrdinalIgnoreCase),
            };
            System.Windows.Automation.AutomationProperties.SetName(r, name);
            r.Click += (_, _) => Edit(() =>
            {
                if (hex is null) _p.Background = "None";
                else { _p.Background = "Colour"; _p.Colour = hex; if (_p.Padding == 0) _p.Padding = 64; if (_p.Radius == 0) _p.Radius = 12; }
                BuildInspector();
            });
            swatches.Children.Add(r);
        }
        Swatch("None", null);
        foreach (var (name, c) in Palette.Backgrounds) Swatch(name, Format.Hex(c));
        foreach (var gr in Gradients.Everything)
        {
            var r = new RadioButton
            {
                Style = (Style)FindResource("Swatch"), GroupName = "StudioBg", ToolTip = gr.Name, Background = Gradients.Swatch(gr),
                IsChecked = _p.Background == "Gradient" && _p.Gradient == gr.Id,
            };
            var custom = Gradients.Custom.Contains(gr);
            System.Windows.Automation.AutomationProperties.SetName(r, custom ? "Your gradient" : gr.Name + " gradient");
            if (custom)
            {
                r.ToolTip = "Your gradient. Right-click to edit or delete it.";
                r.ContextMenu = GradientEditor.Menu(this, gr, () => { _rebuild = true; BuildInspector(); RequestFrame(TimelineView.Playhead); });
            }
            r.Click += (_, _) => Edit(() =>
            {
                _p.Background = "Gradient";
                _p.Gradient = gr.Id;
                if (_p.Padding == 0) _p.Padding = 64;
                if (_p.Radius == 0) _p.Radius = 12;
                BuildInspector();
            });
            swatches.Children.Add(r);
        }
        bg.Children.Add(swatches);
        var bgButtons = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(12, 0, 12, 12) };
        var colour = new Button { Style = (Style)FindResource("Quiet"), Content = "Colour" };
        colour.Click += (_, _) =>
        {
            if (ColourPicker.Pick(this, _p.Colour, "Background colour") is not { } hex) return;
            Edit(() => { _p.Background = "Colour"; _p.Colour = hex; if (_p.Padding == 0) _p.Padding = 64; BuildInspector(); });
        };
        var gradient = new Button { Style = (Style)FindResource("Quiet"), Content = "Gradient", Margin = new Thickness(8, 0, 0, 0), ToolTip = "Make your own gradient" };
        gradient.Click += (_, _) =>
        {
            if (GradientEditor.Edit(this) is not { } made) return;
            Edit(() => { _p.Background = "Gradient"; _p.Gradient = made.Id; if (_p.Padding == 0) _p.Padding = 64; if (_p.Radius == 0) _p.Radius = 12; BuildInspector(); });
        };
        var image = new Button { Style = (Style)FindResource("Quiet"), Content = "Image", Margin = new Thickness(8, 0, 0, 0) };
        image.Click += (_, _) =>
        {
            var d = new Microsoft.Win32.OpenFileDialog { Filter = "Images|*.png;*.jpg;*.jpeg;*.bmp" };
            if (d.ShowDialog(this) == true) Edit(() => { _p.Background = "Image"; _p.Image = d.FileName; if (_p.Padding == 0) _p.Padding = 64; BuildInspector(); });
        };
        bgButtons.Children.Add(colour);
        bgButtons.Children.Add(gradient);
        bgButtons.Children.Add(image);
        bg.Children.Add(bgButtons);

        Section("Frame");
        var frame = Group();
        Combo(frame, "Padding", new[] { 0, 32, 48, 64, 96, 128 }.Select(v => ($"{v} px", (object)(double)v)), _p.Padding, v => _p.Padding = (double)v, first: true);
        Combo(frame, "Corners", new[] { 0, 8, 12, 16, 24 }.Select(v => ($"{v} px", (object)(double)v)), _p.Radius, v => _p.Radius = (double)v);
        Combo(frame, "Shape", new[] { ("Original", "Source"), ("Wide, 16:9", "16:9"), ("Square, 1:1", "1:1"), ("Tall, 9:16", "9:16") }.Select(x => (x.Item1, (object)x.Item2)), _p.Aspect, v => _p.Aspect = (string)v);
        Switch(frame, "Shadow", null, _p.Shadow, v => _p.Shadow = v);
        Switch(frame, "Grain on gradients", "A fine texture. Turn it off for a perfectly smooth gradient.", _p.Grain, v => _p.Grain = v);

        Section("Cursor");
        var cursor = Group();
        Switch(cursor, "Show the cursor", null, _p.ShowCursor, v => _p.ShowCursor = v, first: true);
        Combo(cursor, "Size", new[] { 0.75, 1, 1.5, 2, 3 }.Select(v => ($"{v * 100:0}%", (object)v)), _p.CursorSize, v => _p.CursorSize = (double)v);
        Switch(cursor, "Smooth movement", "Evens out shaky pointer movement.", _p.SmoothCursor, v => _p.SmoothCursor = v);
        Switch(cursor, "Show clicks", "A ring where you click.", _p.ShowClicks, v => _p.ShowClicks = v);
        Switch(cursor, "Motion blur", "A short trail when the pointer moves fast.", _p.MotionBlur, v => _p.MotionBlur = v);

        Section("Zoom");
        var zoom = Group();
        Switch(zoom, "Zoom on clicks", "Zooms in around clusters of clicks and follows the pointer. Zooms you add yourself replace these.", _p.ZoomOnClicks, v => _p.ZoomOnClicks = v, first: true);
        var selected = TimelineView.SelectedZoom >= 0 && TimelineView.SelectedZoom < _p.Zooms.Count ? _p.Zooms[TimelineView.SelectedZoom] : null;
        Combo(zoom, selected is null ? "Zoom level" : "Selected zoom", new[] { 1.25, 1.5, 1.8, 2, 2.5, 3 }.Select(v => ($"{v:0.##}×", (object)v)),
            selected?.Scale ?? _p.ZoomLevel, v => { if (selected is not null) selected.Scale = (double)v; else _p.ZoomLevel = (double)v; });

        if (_info.CameraFile is { } cam && File.Exists(cam))
        {
            Section("Camera");
            var camera = Group();
            Switch(camera, "Show the camera", null, _p.ShowCamera, v => _p.ShowCamera = v, first: true);
            Combo(camera, "Shape", new[] { ("Circle", "Circle"), ("Rounded square", "Rounded") }.Select(x => (x.Item1, (object)x.Item2)), _p.CameraShape, v => _p.CameraShape = (string)v);
            Combo(camera, "Size", new[] { ("Small", 0.18), ("Medium", 0.24), ("Large", 0.32) }.Select(x => (x.Item1, (object)x.Item2)), _p.CameraSize, v => _p.CameraSize = (double)v);
            Combo(camera, "Corner", new[] { ("Bottom right", "BottomRight"), ("Bottom left", "BottomLeft"), ("Top right", "TopRight"), ("Top left", "TopLeft") }.Select(x => (x.Item1, (object)x.Item2)), _p.CameraCorner, v => _p.CameraCorner = (string)v);
        }

        Section("Keystrokes");
        var keys = Group();
        Switch(keys, "Show keystrokes", "Shortcuts and special keys you pressed. Typing isn't recorded.", _p.ShowKeys, v => _p.ShowKeys = v, first: true);
        Combo(keys, "Position", new[] { ("Bottom", "Bottom"), ("Top", "Top") }.Select(x => (x.Item1, (object)x.Item2)), _p.KeysPosition, v => _p.KeysPosition = (string)v);

        Section("Sound");
        var sound = Group();
        var volumes = new[] { 0, 0.5, 1, 1.5, 2 }.Select(v => (v == 0 ? "Off" : $"{v * 100:0}%", (object)v)).ToList();
        var first = true;
        if (_info.HasSystemAudio) { Combo(sound, "System sound", volumes, _p.SystemVolume, v => { _p.SystemVolume = (double)v; RemixLater(); }, first: true); first = false; }
        if (_info.HasMicrophone) { Combo(sound, "Microphone", volumes, _p.MicVolume, v => { _p.MicVolume = (double)v; RemixLater(); }, first: first); first = false; }
        if (first)
        {
            var none = new TextBlock { Style = (Style)FindResource("RowHint"), Text = "This recording has no sound.", Margin = new Thickness(16, 12, 16, 12) };
            sound.Children.Add(none);
        }
    }

    private void RemixLater()
    {
        _ = Task.Run(() =>
        {
            var mix = VideoRenderer.MixAudio(_raw, _info, Dispatcher.Invoke(() => _p.Copy()));
            Dispatcher.BeginInvoke(() => { _mix = mix; TimelineView.Peaks = Peaks(mix, 800); TimelineView.InvalidateVisual(); });
        });
    }

    private void Section(string title) =>
        Inspector.Children.Add(new TextBlock { Style = (Style)FindResource("SectionLabel"), Text = title, Margin = new Thickness(2, Inspector.Children.Count == 0 ? 18 : 22, 0, 8) });

    private StackPanel Group()
    {
        var panel = new StackPanel();
        Inspector.Children.Add(new Border { Style = (Style)FindResource("Group"), Child = panel });
        return panel;
    }

    private void Switch(StackPanel group, string title, string? hint, bool value, Action<bool> set, bool first = false)
    {
        if (!first) group.Children.Add(new Rectangle { Style = (Style)FindResource("Divider") });
        var grid = new Grid { Style = (Style)FindResource("Row") };
        grid.ColumnDefinitions.Add(new ColumnDefinition());
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var text = new StackPanel { Margin = new Thickness(0, 0, 16, 0) };
        text.Children.Add(new TextBlock { Style = (Style)FindResource("RowTitle"), Text = title });
        if (hint is not null) text.Children.Add(new TextBlock { Style = (Style)FindResource("RowHint"), Text = hint });
        var sw = new SwitchBox { Style = (Style)FindResource("Switch"), IsChecked = value, VerticalAlignment = VerticalAlignment.Center };
        System.Windows.Automation.AutomationProperties.SetName(sw, title);
        sw.Click += (_, _) => Edit(() => set(sw.IsChecked == true));
        Grid.SetColumn(sw, 1);
        grid.Children.Add(text);
        grid.Children.Add(sw);
        // The whole row is clickable.
        grid.Background = Brushes.Transparent;
        grid.MouseLeftButtonUp += (_, e) => { if (e.OriginalSource is not CheckBox && !sw.IsMouseOver) { sw.IsChecked = !sw.IsChecked; Edit(() => set(sw.IsChecked == true)); } };
        group.Children.Add(grid);
    }

    private void Combo(StackPanel group, string title, IEnumerable<(string Label, object Value)> options, object current, Action<object> set, bool first = false)
    {
        if (!first) group.Children.Add(new Rectangle { Style = (Style)FindResource("Divider") });
        var grid = new Grid { Style = (Style)FindResource("Row") };
        grid.ColumnDefinitions.Add(new ColumnDefinition());
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.Children.Add(new TextBlock { Style = (Style)FindResource("RowTitle"), Text = title, Margin = new Thickness(0, 0, 16, 0) });
        var box = new ComboBox { Width = 150, VerticalAlignment = VerticalAlignment.Center };
        System.Windows.Automation.AutomationProperties.SetName(box, title);
        ComboBoxItem? match = null;
        foreach (var (label, value) in options)
        {
            var item = new ComboBoxItem { Content = label, Tag = value };
            box.Items.Add(item);
            if (Equals(value, current) || value is double d && current is double c && Math.Abs(d - c) < 0.001) match = item;
        }
        box.SelectedItem = match ?? (box.Items.Count > 0 ? box.Items[0] : null);
        box.SelectionChanged += (_, _) => { if (box.SelectedItem is ComboBoxItem i) Edit(() => set(i.Tag)); };
        Grid.SetColumn(box, 1);
        grid.Children.Add(box);
        group.Children.Add(grid);
    }

    // Export

    private async void Export_Click(object sender, RoutedEventArgs e)
    {
        if (_export is not null) return;
        Pause();
        _p.Save(_projectPath);
        var gif = _p.Format == "GIF";
        var output = History.PathFor(Item.Id, gif ? ".gif" : ".mp4");
        var temp = output + ".exporting" + (gif ? ".gif" : ".mp4");
        var label = FormatBox.SelectedItem is ComboBoxItem fi ? (string)fi.Content : _p.Format;
        _export = new CancellationTokenSource();
        ExportButton.IsEnabled = false;
        CancelExport.Visibility = Visibility.Visible;
        var started = DateTime.UtcNow;
        var progress = new Progress<double>(v =>
        {
            ProgressBar.Width = ((FrameworkElement)ProgressBar.Parent).ActualWidth * v;
            var elapsed = (DateTime.UtcNow - started).TotalSeconds;
            var left = v > 0.03 ? elapsed / v - elapsed : double.NaN;
            ExportStatus.Text = double.IsNaN(left) ? $"Exporting {label}." : $"Exporting {label}. About {Format.Long(Math.Max(1, left))} left.";
        });
        try
        {
            await VideoRenderer.Export(_raw, _info, _p, temp, progress, _export.Token);
            File.Move(temp, output, overwrite: true);
            if (Item.File != output && Item.File.StartsWith(History.Folder, StringComparison.OrdinalIgnoreCase)) { try { File.Delete(Item.File); } catch { } }
            Item.File = output;
            Item.Kind = gif ? CaptureKind.Gif : CaptureKind.Recording;
            Item.Seconds = _p.Length(_length);
            await Task.Run(() => VideoRenderer.Poster(_raw, _info, _p, System.IO.Path.ChangeExtension(_raw, ".poster.png")));
            if (_app.Settings.SaveToFolder || Item.SavedTo is not null) _app.Captures.SaveToFolder(Item);
            _app.History.Update(Item);
            ExportStatus.Text = Item.SavedTo is { } s ? $"Exported. Saved to {Capture.Captures.Shorten(s)}." : "Exported.";
            Announcer.Say(ExportStatus.Text);
            _app.Thumbnails.Add(Item);
        }
        catch (OperationCanceledException)
        {
            ExportStatus.Text = "Export cancelled.";
            try { File.Delete(temp); } catch { }
        }
        catch (Exception ex)
        {
            ExportStatus.Text = "Couldn't export. " + ex.Message;
            App.Log(ex);
            try { File.Delete(temp); } catch { }
        }
        finally
        {
            _export = null;
            ExportButton.IsEnabled = true;
            CancelExport.Visibility = Visibility.Collapsed;
            ProgressBar.Width = 0;
        }
    }

    private void CancelExport_Click(object sender, RoutedEventArgs e) => _export?.Cancel();

    // Keys

    protected override void OnPreviewKeyDown(KeyEventArgs e)
    {
        if (Keyboard.FocusedElement is ComboBox or TextBox) { base.OnPreviewKeyDown(e); return; }
        var ctrl = Keyboard.Modifiers.HasFlag(ModifierKeys.Control);
        var shift = Keyboard.Modifiers.HasFlag(ModifierKeys.Shift);
        switch (e.Key)
        {
            case Key.Space or Key.K when !ctrl: if (Playing) Pause(); else Play(); break;
            case Key.J: Step(-5); break;
            case Key.L: Pause(); Play(); break;
            case Key.Left: Step(shift ? -1 : -1.0 / Math.Max(1, _info.Fps)); break;
            case Key.Right: Step(shift ? 1 : 1.0 / Math.Max(1, _info.Fps)); break;
            case Key.I: TimelineView.SetIn(); break;
            case Key.O: TimelineView.SetOut(); break;
            case Key.S when !ctrl: TimelineView.Split(); break;
            case Key.Z when ctrl && shift: Redo_Click(this, e); break;
            case Key.Z when ctrl: Undo_Click(this, e); break;
            case Key.Y when ctrl: Redo_Click(this, e); break;
            case Key.Z: TimelineView.AddZoom(); break;
            case Key.Delete or Key.Back: TimelineView.DeleteSelected(); break;
            case Key.E when ctrl: Export_Click(this, e); break;
            case Key.Home: Step(-_length); break;
            case Key.End: Step(_length); break;
            case Key.Escape: TimelineView.ClearSelection(); break;
            default: base.OnPreviewKeyDown(e); return;
        }
        e.Handled = true;
    }

    protected override void OnClosed(EventArgs e)
    {
        Pause();
        _export?.Cancel();
        try { _p.Save(_projectPath); } catch { }
        lock (_renderLock) { _pending = null; }
        Task.Run(() => { Thread.Sleep(300); _renderer?.Dispose(); });
        base.OnClosed(e);
    }
}
