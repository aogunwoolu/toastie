using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using System.Windows.Threading;
using Toastie.Capture;

namespace Toastie;

/// <summary>
/// A capture floated above every window. Scroll to zoom, Ctrl+scroll for opacity, L to let clicks through.
/// Pins aren't hidden from captures: they're content you put on screen and may want in a recording.
/// </summary>
public sealed class PinWindow : FloatingWindow
{
    private readonly App _app = App.Current;
    private readonly BitmapSource _image;
    private readonly Rectangle _edge;
    private readonly Border _bar;
    private readonly Border _label;
    private readonly TextBlock _labelText;
    private readonly DispatcherTimer _labelTimer = new() { Interval = TimeSpan.FromSeconds(1) };
    private double _zoom = 1;
    private int _opacity = 100;
    private int _x, _y;

    public CaptureItem Item { get; }
    public bool Locked { get; private set; }

    public PinWindow(CaptureItem item)
    {
        Item = item;
        _image = Pixels.Load(item.File).ToBitmap();
        ExcludeFromCaptures = false;
        CornerPreference = 1;
        ShowActivated = false;
        BorderThickness = new Thickness(0);
        Title = "Pinned capture";
        ToolTip = "Scroll to zoom. Ctrl+scroll changes opacity. L lets clicks through.";
        ToolTipService.SetInitialShowDelay(this, 1200);

        var root = new Grid();
        var img = new Image { Source = _image, Stretch = Stretch.Fill };
        RenderOptions.SetBitmapScalingMode(img, BitmapScalingMode.HighQuality);
        root.Children.Add(img);
        _edge = new Rectangle { StrokeThickness = 1, SnapsToDevicePixels = true };
        _edge.SetResourceReference(Shape.StrokeProperty, "Ink3");
        root.Children.Add(_edge);

        // Hover bar, top right. Its actions are also on keys and the right-click menu.
        var bar = new StackPanel { Orientation = Orientation.Horizontal };
        bar.Children.Add(IconFor("", "Copy", "Ctrl+C", Copy));
        bar.Children.Add(IconFor("", "Edit", "E", Edit));
        bar.Children.Add(IconFor("", "Lock so clicks pass through", "L", Lock));
        bar.Children.Add(IconFor("", "Close", "Esc", Close));
        _bar = new Border
        {
            Child = bar, Padding = new Thickness(4), HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top,
            Margin = new Thickness(6), CornerRadius = new CornerRadius(6), BorderThickness = new Thickness(1), Visibility = Visibility.Collapsed,
        };
        _bar.SetResourceReference(Border.BackgroundProperty, "Surface");
        _bar.SetResourceReference(Border.BorderBrushProperty, "Ink3");
        root.Children.Add(_bar);

        _labelText = new TextBlock { Style = (Style)Application.Current.FindResource("SizeText") };
        _label = new Border
        {
            Style = (Style)Application.Current.FindResource("SizeLabel"), Child = _labelText, Margin = new Thickness(6),
            HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Bottom, Visibility = Visibility.Collapsed,
        };
        root.Children.Add(_label);
        Content = root;
        _labelTimer.Tick += (_, _) => { _labelTimer.Stop(); _label.Visibility = Visibility.Collapsed; };

        MouseEnter += (_, _) => { if (!Locked) _bar.Visibility = Visibility.Visible; };
        MouseLeave += (_, _) => { if (!IsKeyboardFocusWithin) _bar.Visibility = Visibility.Collapsed; };
        ContextMenu = Menu();
    }

    private Button IconFor(string glyph, string name, string key, Action action)
    {
        var b = new Button { Content = glyph, Style = (Style)Application.Current.FindResource("IconButton"), ToolTip = $"{name} ({key})" };
        System.Windows.Automation.AutomationProperties.SetName(b, name);
        System.Windows.Automation.AutomationProperties.SetAcceleratorKey(b, key);
        b.Click += (_, _) => action();
        return b;
    }

    private ContextMenu Menu()
    {
        var m = new ContextMenu();
        void Add(string header, string key, Action a)
        {
            var i = new MenuItem { Header = header, InputGestureText = key };
            i.Click += (_, _) => a();
            m.Items.Add(i);
        }
        Add("Copy", "Ctrl+C", Copy);
        Add("Save as", "Ctrl+S", Save);
        Add("Edit", "E", Edit);
        Add("Lock so clicks pass through", "L", Lock);
        var opacity = new MenuItem { Header = "Opacity" };
        foreach (var v in new[] { 100, 80, 60, 40, 20 })
        {
            var i = new MenuItem { Header = $"{v}%" };
            i.Click += (_, _) => SetOpacity(v);
            opacity.Items.Add(i);
        }
        m.Items.Add(opacity);
        m.Items.Add(new Separator());
        Add("Close", "Esc", Close);
        return m;
    }

    public void ShowAtCursor()
    {
        Show();
        Native.GetCursorPos(out var pt);
        var mon = Native.MonitorAt(pt.X, pt.Y);
        _x = Math.Clamp(pt.X - _image.PixelWidth / 2, mon.Work.Left, Math.Max(mon.Work.Left, mon.Work.Right - _image.PixelWidth));
        _y = Math.Clamp(pt.Y - _image.PixelHeight / 2, mon.Work.Top, Math.Max(mon.Work.Top, mon.Work.Bottom - _image.PixelHeight));
        Apply();
        Native.AddExStyle(Handle, Native.WS_EX_LAYERED);
        SetOpacity(100, show: false);
    }

    private void Apply()
    {
        var w = Math.Max(16, (int)Math.Round(_image.PixelWidth * _zoom));
        var h = Math.Max(16, (int)Math.Round(_image.PixelHeight * _zoom));
        Native.SetWindowPos(Handle, Native.HWND_TOPMOST, _x, _y, w, h, Native.SWP_NOACTIVATE);
    }

    private void Zoom(double factor, bool reset = false)
    {
        Native.GetWindowRect(Handle, out var r);
        var cx = (r.Left + r.Right) / 2.0;
        var cy = (r.Top + r.Bottom) / 2.0;
        _zoom = reset ? 1 : Math.Clamp(_zoom * factor, 0.25, 4);
        _x = (int)Math.Round(cx - _image.PixelWidth * _zoom / 2);
        _y = (int)Math.Round(cy - _image.PixelHeight * _zoom / 2);
        Apply();
        ShowLabel($"{Math.Round(_zoom * 100)}%");
    }

    private void SetOpacity(int value, bool show = true)
    {
        _opacity = Math.Clamp(value, 20, 100);
        Native.SetLayeredWindowAttributes(Handle, 0, (byte)Math.Round(_opacity * 2.55), 2 /* LWA_ALPHA */);
        if (show) ShowLabel($"Opacity {_opacity}%");
    }

    private void ShowLabel(string text)
    {
        _labelText.Text = text;
        _label.Visibility = Visibility.Visible;
        _labelTimer.Stop();
        _labelTimer.Start();
    }

    public void Lock()
    {
        Locked = true;
        _bar.Visibility = Visibility.Collapsed;
        _edge.StrokeDashArray = new DoubleCollection { 4, 3 };
        Native.AddExStyle(Handle, Native.WS_EX_TRANSPARENT);
        _app.PinsChanged();
        Notice.Show("Pin locked. Clicks go through to the app underneath.", "Unlock it from the Toastie menu in the tray.");
    }

    public void Unlock()
    {
        Locked = false;
        _edge.StrokeDashArray = null;
        Native.RemoveExStyle(Handle, Native.WS_EX_TRANSPARENT);
        _app.PinsChanged();
    }

    private void Copy() => Captures.CopyImage(Item, _image);
    private void Edit() { _app.OpenEditor(Item); }
    private void Save()
    {
        var d = new Microsoft.Win32.SaveFileDialog { FileName = $"Screenshot {Item.Created:yyyy-MM-dd HH.mm.ss}.png", Filter = "PNG image|*.png|JPEG image|*.jpg" };
        if (d.ShowDialog() == true) Pixels.Save(_image, d.FileName, d.FileName.EndsWith(".jpg", StringComparison.OrdinalIgnoreCase) ? "JPEG" : "PNG");
    }

    protected override void OnClosed(EventArgs e)
    {
        base.OnClosed(e);
        _app.PinsChanged();
    }

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonDown(e);
        if (e.ClickCount == 2) { Close(); return; }
        Native.RemoveExStyle(Handle, Native.WS_EX_NOACTIVATE);
        Activate();
        try { DragMove(); } catch { }
        Native.GetWindowRect(Handle, out var r);
        _x = r.Left; _y = r.Top;
    }

    protected override void OnMouseWheel(MouseWheelEventArgs e)
    {
        if (Keyboard.Modifiers.HasFlag(ModifierKeys.Control)) SetOpacity(_opacity + (e.Delta > 0 ? 10 : -10));
        else Zoom(e.Delta > 0 ? 1.1 : 1 / 1.1);
        e.Handled = true;
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        var step = Keyboard.Modifiers.HasFlag(ModifierKeys.Shift) ? 10 : 1;
        var ctrl = Keyboard.Modifiers.HasFlag(ModifierKeys.Control);
        switch (e.Key)
        {
            case Key.Escape: Close(); break;
            case Key.Left: _x -= step; Apply(); break;
            case Key.Right: _x += step; Apply(); break;
            case Key.Up: _y -= step; Apply(); break;
            case Key.Down: _y += step; Apply(); break;
            case Key.OemPlus or Key.Add: Zoom(1.1); break;
            case Key.OemMinus or Key.Subtract: Zoom(1 / 1.1); break;
            case Key.D0 or Key.NumPad0: Zoom(1, reset: true); break;
            case Key.C when ctrl: Copy(); break;
            case Key.S when ctrl: Save(); break;
            case Key.E: Edit(); break;
            case Key.L: Lock(); break;
            default: base.OnKeyDown(e); return;
        }
        e.Handled = true;
    }
}
