using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;

namespace Toastie;

/// <summary>
/// Base for windows that float over other apps: no title bar, Surface background, a 1px Ink3 border,
/// Windows 11 rounded corners, kept out of screenshots and recordings.
/// </summary>
public class FloatingWindow : Window
{
    protected bool ExcludeFromCaptures { get; set; } = true;
    protected int CornerPreference { get; set; } = 2;

    public FloatingWindow()
    {
        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false;
        Topmost = true;
        SetResourceReference(BackgroundProperty, "Surface");
        SetResourceReference(BorderBrushProperty, "Ink3");
        BorderThickness = new Thickness(1);
        WindowStartupLocation = WindowStartupLocation.Manual;
        Left = -10000;
        Top = -10000;
        UseLayoutRounding = true;
    }

    public IntPtr Handle => new WindowInteropHelper(this).Handle;

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        Native.Corners(this, CornerPreference);
        if (ExcludeFromCaptures) Native.ExcludeFromCapture(this);
        if (!ShowActivated) Native.AddExStyle(Handle, Native.WS_EX_NOACTIVATE);
    }

    /// <summary>Moves the window in physical pixels, so it lands exactly where it should on any monitor.</summary>
    public void PlacePhysical(int x, int y)
    {
        Native.SetWindowPos(Handle, Native.HWND_TOPMOST, x, y, 0, 0, Native.SWP_NOSIZE | Native.SWP_NOACTIVATE);
    }

    /// <summary>Size in physical pixels for the monitor it's on.</summary>
    public (int W, int H) PhysicalSize()
    {
        Native.GetWindowRect(Handle, out var r);
        return (r.Width, r.Height);
    }

    /// <summary>Places the window at the bottom centre of a monitor's work area, <paramref name="up"/> DIPs above the bottom.</summary>
    public void BottomCentre(Native.Monitor m, double up = 20)
    {
        var (w, h) = PhysicalSize();
        PlacePhysical(m.Work.Left + (m.Work.Width - w) / 2, m.Work.Bottom - h - (int)(up * m.Scale));
    }

    public void TopCentre(Native.Monitor m, double down = 24)
    {
        var (w, _) = PhysicalSize();
        PlacePhysical(m.Work.Left + (m.Work.Width - w) / 2, m.Work.Top + (int)(down * m.Scale));
    }

    public void Centre(Native.RECT area)
    {
        var (w, h) = PhysicalSize();
        PlacePhysical(area.Left + (area.Width - w) / 2, area.Top + (area.Height - h) / 2);
    }

    /// <summary>Shows the window off screen first so it can be measured, then places it.</summary>
    public void ShowAt(Action place)
    {
        Show();
        UpdateLayout();
        place();
    }
}

/// <summary>A one-line message at the bottom of the screen, like Brisket's paste-stack pill. Closes itself.</summary>
public sealed class Notice : FloatingWindow
{
    private static Notice? _current;

    private Notice(string heading, string? detail)
    {
        ShowActivated = false;
        SizeToContent = SizeToContent.WidthAndHeight;
        var panel = new StackPanel { Margin = new Thickness(14, 9, 14, 9) };
        var h = new TextBlock { Text = heading, FontSize = 13, FontWeight = FontWeights.SemiBold, MaxWidth = 420, TextWrapping = TextWrapping.Wrap };
        h.SetResourceReference(TextBlock.ForegroundProperty, "Ink");
        panel.Children.Add(h);
        if (!string.IsNullOrEmpty(detail))
        {
            var d = new TextBlock { Text = detail, FontSize = 12, Margin = new Thickness(0, 1, 0, 0), MaxWidth = 420, TextWrapping = TextWrapping.Wrap };
            d.SetResourceReference(TextBlock.ForegroundProperty, "Ink2");
            panel.Children.Add(d);
        }
        Content = panel;
        MouseLeftButtonUp += (_, _) => Close();
    }

    public static void Show(string heading, string? detail = null, double seconds = 3)
    {
        _current?.Close();
        var n = new Notice(heading, detail);
        _current = n;
        n.Closed += (_, _) => { if (_current == n) _current = null; };
        var m = Native.MonitorAtCursor();
        n.ShowAt(() => n.BottomCentre(m, 20));
        var t = new DispatcherTimer { Interval = TimeSpan.FromSeconds(seconds) };
        t.Tick += (_, _) => { t.Stop(); n.Close(); };
        t.Start();
        Announcer.Say(string.IsNullOrEmpty(detail) ? heading : heading + " " + detail);
    }
}

/// <summary>The countdown tile before a timed capture or a recording. The number changes once a second; nothing else moves.</summary>
public sealed class Countdown : FloatingWindow
{
    private readonly TextBlock _number;
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromSeconds(1) };
    private int _left;
    private System.Threading.Tasks.TaskCompletionSource<bool>? _done;

    private Countdown(int seconds, string caption, bool takeKeyboard)
    {
        _left = seconds;
        ShowActivated = takeKeyboard;
        Cursor = Cursors.Hand;
        Width = 120;
        SizeToContent = SizeToContent.Height;
        var panel = new StackPanel { Margin = new Thickness(12, 14, 12, 14) };
        _number = new TextBlock
        {
            Text = seconds.ToString(), FontSize = 48, FontWeight = FontWeights.SemiBold, HorizontalAlignment = HorizontalAlignment.Center,
        };
        System.Windows.Documents.Typography.SetNumeralAlignment(_number, FontNumeralAlignment.Tabular);
        _number.SetResourceReference(TextBlock.ForegroundProperty, "Ink");
        var c = new TextBlock { Text = caption, FontSize = 12, HorizontalAlignment = HorizontalAlignment.Center, TextAlignment = TextAlignment.Center, TextWrapping = TextWrapping.Wrap };
        c.SetResourceReference(TextBlock.ForegroundProperty, "Ink2");
        panel.Children.Add(_number);
        panel.Children.Add(c);
        Content = panel;
        _timer.Tick += (_, _) =>
        {
            _left--;
            if (_left <= 0) { Finish(true); return; }
            _number.Text = _left.ToString();
            System.Windows.Automation.AutomationProperties.SetName(_number, _left.ToString());
        };
    }

    /// <summary>
    /// Counts down in the middle of <paramref name="area"/>. Returns false if it was cancelled with Esc or a click.
    /// A self-timer doesn't take the keyboard, so you can open the menu you want to capture while it counts.
    /// </summary>
    public static System.Threading.Tasks.Task<bool> Run(int seconds, Native.RECT area, string caption, bool takeKeyboard)
    {
        if (seconds <= 0) return System.Threading.Tasks.Task.FromResult(true);
        var w = new Countdown(seconds, caption, takeKeyboard);
        w._done = new();
        w.ShowAt(() => w.Centre(area));
        if (takeKeyboard) w.Activate();
        w._timer.Start();
        Announcer.Say(caption.Replace("Esc cancels.", "") + seconds);
        return w._done.Task;
    }

    private void Finish(bool go)
    {
        _timer.Stop();
        Close();
        _done?.TrySetResult(go);
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        if (e.Key == Key.Escape) Finish(false);
        base.OnKeyDown(e);
    }

    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonUp(e);
        Finish(false);
    }
}
