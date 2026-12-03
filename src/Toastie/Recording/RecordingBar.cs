using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using static Toastie.Native;

namespace Toastie.Recording;

/// <summary>
/// The bar while recording: the record dot and time, pause, restart, delete, microphone, camera, and Stop.
/// Kept out of the recording, and never takes focus from the app you're recording.
/// </summary>
public sealed class RecordingBar : FloatingWindow
{
    private readonly Recorder _r;
    private readonly Ellipse _dot;
    private readonly TextBlock _time;
    private readonly Button _pause;
    private readonly ToggleButton _mic, _cam;
    private readonly StackPanel _controls;
    private readonly StackPanel _confirm;
    private readonly TextBlock _saving;

    public RecordingBar(Recorder r)
    {
        _r = r;
        ShowActivated = false;
        SizeToContent = SizeToContent.WidthAndHeight;
        Title = "Recording";

        var root = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(6) };
        KeyboardNavigation.SetTabNavigation(root, KeyboardNavigationMode.Once);
        KeyboardNavigation.SetDirectionalNavigation(root, KeyboardNavigationMode.Cycle);

        _dot = new Ellipse { Width = 8, Height = 8, Margin = new Thickness(10, 0, 8, 0), VerticalAlignment = VerticalAlignment.Center };
        _time = new TextBlock { FontSize = 13, VerticalAlignment = VerticalAlignment.Center, MinWidth = 44, Margin = new Thickness(0, 0, 6, 0) };
        System.Windows.Documents.Typography.SetNumeralAlignment(_time, FontNumeralAlignment.Tabular);
        root.Children.Add(_dot);
        root.Children.Add(_time);

        _controls = new StackPanel { Orientation = Orientation.Horizontal };
        _controls.Children.Add(Divider());
        _pause = IconFor("", "Pause", null, () => _r.TogglePause());
        _controls.Children.Add(_pause);
        _controls.Children.Add(IconFor("", "Restart", null, () => _ = _r.Restart()));
        _controls.Children.Add(IconFor("", "Delete", null, AskDelete));
        _mic = Toggle("", "Microphone", () => _r.ToggleMic());
        _cam = Toggle("", "Camera", () => _r.ToggleCamera());
        if (_r.HasMic || _r.HasCamera) _controls.Children.Add(Divider());
        if (_r.HasMic) _controls.Children.Add(_mic);
        if (_r.HasCamera) _controls.Children.Add(_cam);
        _controls.Children.Add(Divider());
        var stop = new Button { Content = "Stop", Style = (Style)Application.Current.FindResource("Solid"), Margin = new Thickness(0, 0, 0, 0) };
        var stopKey = Shortcuts.Display(App.Current.Settings.Shortcuts.GetValueOrDefault(ShortcutAction.Record));
        stop.ToolTip = stopKey.Length > 0 ? $"Stop ({stopKey})" : "Stop";
        System.Windows.Automation.AutomationProperties.SetAcceleratorKey(stop, stopKey);
        stop.Click += (_, _) => _ = _r.Stop();
        _controls.Children.Add(stop);
        root.Children.Add(_controls);

        // Asking before deleting, in the bar itself.
        _confirm = new StackPanel { Orientation = Orientation.Horizontal, Visibility = Visibility.Collapsed, Margin = new Thickness(6, 0, 0, 0) };
        var q = new TextBlock { VerticalAlignment = VerticalAlignment.Center, FontSize = 13, Margin = new Thickness(0, 0, 12, 0) };
        q.SetResourceReference(TextBlock.ForegroundProperty, "Ink");
        var keep = new Button { Content = "Keep it", Style = (Style)Application.Current.FindResource("Quiet") };
        keep.Click += (_, _) => { _confirm.Visibility = Visibility.Collapsed; _controls.Visibility = Visibility.Visible; };
        var del = new Button { Content = "Delete recording", Style = (Style)Application.Current.FindResource("Solid"), Margin = new Thickness(6, 0, 0, 0) };
        del.Click += (_, _) => _ = _r.Delete();
        _confirm.Children.Add(q);
        _confirm.Children.Add(keep);
        _confirm.Children.Add(del);
        root.Children.Add(_confirm);

        _saving = new TextBlock { FontSize = 13, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(6, 0, 10, 0), Visibility = Visibility.Collapsed };
        System.Windows.Documents.Typography.SetNumeralAlignment(_saving, FontNumeralAlignment.Tabular);
        _saving.SetResourceReference(TextBlock.ForegroundProperty, "Ink2");
        root.Children.Add(_saving);

        Content = root;
        Update();
    }

    private Rectangle Divider() => new() { Style = (Style)Application.Current.FindResource("BarDivider") };

    private Button IconFor(string glyph, string name, string? key, Action action)
    {
        var b = new Button { Content = glyph, Style = (Style)Application.Current.FindResource("IconButton"), ToolTip = key is null ? name : $"{name} ({key})" };
        System.Windows.Automation.AutomationProperties.SetName(b, name);
        b.Click += (_, _) => action();
        return b;
    }

    private ToggleButton Toggle(string glyph, string name, Action action)
    {
        var b = new ToggleButton { Content = glyph, Style = (Style)Application.Current.FindResource("IconToggle") };
        System.Windows.Automation.AutomationProperties.SetName(b, name);
        b.Click += (_, _) => action();
        return b;
    }

    private void AskDelete()
    {
        ((TextBlock)_confirm.Children[0]).Text = $"Delete this recording? It's {Format.Long(_r.Elapsed)} long.";
        _controls.Visibility = Visibility.Collapsed;
        _confirm.Visibility = Visibility.Visible;
        ((Button)_confirm.Children[1]).Focus();
    }

    public void Update()
    {
        var t = Format.Timer(_r.Elapsed);
        if (_r.Paused)
        {
            _dot.Fill = Brushes.Transparent;
            _dot.SetResourceReference(Shape.StrokeProperty, "Ink3");
            _dot.StrokeThickness = 1.5;
            _time.Text = $"Paused {t}";
            _time.SetResourceReference(TextBlock.ForegroundProperty, "Ink2");
            _pause.Content = "";
            _pause.ToolTip = "Resume";
            System.Windows.Automation.AutomationProperties.SetName(_pause, "Resume");
        }
        else
        {
            _dot.SetResourceReference(Shape.FillProperty, "Record");
            _dot.Stroke = null;
            _time.Text = t;
            _time.SetResourceReference(TextBlock.ForegroundProperty, "Ink");
            _pause.Content = "";
            _pause.ToolTip = "Pause";
            System.Windows.Automation.AutomationProperties.SetName(_pause, "Pause");
        }
        _mic.IsChecked = _r.MicOn;
        _mic.ToolTip = _r.MicOn ? "Microphone: on" : "Microphone: off";
        _cam.IsChecked = _r.CameraOn;
        _cam.ToolTip = _r.CameraOn ? "Camera: on" : "Camera: off";
    }

    /// <summary>After Stop: the bar turns into a progress line while the video is made.</summary>
    public void Saving(double progress = 0)
    {
        _controls.Visibility = Visibility.Collapsed;
        _confirm.Visibility = Visibility.Collapsed;
        _dot.Visibility = Visibility.Collapsed;
        _time.Visibility = Visibility.Collapsed;
        _saving.Visibility = Visibility.Visible;
        _saving.Text = $"Saving the recording, {Math.Round(progress * 100)}%";
    }

    /// <summary>Centred under the recorded area, 12px below it, or at the bottom of the screen if there's no room.</summary>
    public void PlaceNear(RECT area)
    {
        var m = MonitorAt((area.Left + area.Right) / 2, (area.Top + area.Bottom) / 2);
        var (w, h) = PhysicalSize();
        var gap = (int)(12 * m.Scale);
        var y = area.Bottom + gap;
        if (y + h > m.Work.Bottom - gap) { BottomCentre(m); return; }
        PlacePhysical(Math.Clamp((area.Left + area.Right - w) / 2, m.Work.Left, m.Work.Right - w), y);
    }

    protected override void OnPreviewMouseDown(MouseButtonEventArgs e)
    {
        // Clicking the bar lets the keyboard reach it (Tab and arrows); otherwise it never takes focus.
        if (!IsActive) { RemoveExStyle(Handle, WS_EX_NOACTIVATE); Activate(); }
        base.OnPreviewMouseDown(e);
    }
}

/// <summary>
/// The round camera preview while recording. It's only a preview: the camera is recorded separately and added
/// to the video afterwards, so the bubble itself is kept out of the recording. Drag it anywhere.
/// </summary>
public sealed class CameraBubble : FloatingWindow
{
    private readonly Camera _camera;
    private readonly Image _image = new() { Stretch = Stretch.UniformToFill };
    private WriteableBitmap? _bmp;
    private readonly RECT _area;
    private const int Size = 180;

    public CameraBubble(Camera camera, RECT area)
    {
        _camera = camera;
        _area = area;
        ShowActivated = false;
        BorderThickness = new Thickness(0);
        Width = Size;
        Height = Size;
        Title = "Camera";
        _image.RenderTransformOrigin = new Point(0.5, 0.5);
        _image.RenderTransform = new ScaleTransform(-1, 1); // mirrored, like a mirror
        Content = new Grid { Children = { _image } };
        Background = Brushes.Black;
        camera.Frame += OnFrame;
        Cursor = Cursors.SizeAll;
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        var m = MonitorAt(_area.Right, _area.Bottom);
        var px = (int)(Size * m.Scale);
        var margin = (int)(24 * m.Scale);
        SetWindowPos(Handle, HWND_TOPMOST, _area.Right - px - margin, _area.Bottom - px - margin, px, px, SWP_NOACTIVATE);
        // A round window without per-pixel transparency: Windows clips it to a circle.
        SetWindowRgn(Handle, CreateEllipticRgn(0, 0, px + 1, px + 1), true);
    }

    private void OnFrame(byte[] data, int w, int h)
    {
        var copy = (byte[])data.Clone();
        Dispatcher.BeginInvoke(() =>
        {
            if (_bmp is null || _bmp.PixelWidth != w || _bmp.PixelHeight != h)
            {
                _bmp = new WriteableBitmap(w, h, 96, 96, PixelFormats.Bgr32, null);
                _image.Source = _bmp;
            }
            _bmp.WritePixels(new Int32Rect(0, 0, w, h), copy, w * 4, 0);
        }, System.Windows.Threading.DispatcherPriority.Render);
    }

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonDown(e);
        try { DragMove(); } catch { }
    }

    protected override void OnClosed(EventArgs e)
    {
        _camera.Frame -= OnFrame;
        base.OnClosed(e);
    }

    [DllImport("gdi32.dll")] private static extern IntPtr CreateEllipticRgn(int l, int t, int r, int b);
    [DllImport("user32.dll")] private static extern int SetWindowRgn(IntPtr hwnd, IntPtr rgn, bool redraw);
}
