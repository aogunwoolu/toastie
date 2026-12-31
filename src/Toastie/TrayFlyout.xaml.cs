using System;
using System.Collections.Generic;
using System.Collections.Specialized;
using System.Diagnostics;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;

namespace Toastie;

/// <summary>The menu that opens from the tray icon. Created on demand, closed when it loses focus.</summary>
public partial class TrayFlyout : Window
{
    private readonly App _app = App.Current;
    private readonly System.Drawing.Point _anchor;

    public TrayFlyout(System.Drawing.Point anchor)
    {
        _anchor = anchor;
        InitializeComponent();
        WindowStartupLocation = WindowStartupLocation.Manual;
        Left = -10000; Top = -10000;
        Build();
    }

    private void Build()
    {
        Captures.Children.Clear();
        Other.Children.Clear();
        var s = _app.Settings;
        string Key(ShortcutAction a) => Shortcuts.Display(s.Shortcuts.GetValueOrDefault(a));

        if (_app.Recording is { } r)
        {
            Captures.Children.Add(Row("Stop recording", Format.Timer(r.Elapsed), () => _ = r.Stop()));
        }
        else
        {
            Captures.Children.Add(Row("Capture an area", Key(ShortcutAction.Area), () => _ = _app.Do(ShortcutAction.Area)));
            if (s.LastArea is not null) Captures.Children.Add(Row("Capture the last area again", Key(ShortcutAction.PreviousArea), () => _ = _app.Do(ShortcutAction.PreviousArea)));
            Captures.Children.Add(Row("Capture a window", Key(ShortcutAction.Window), () => _ = _app.Do(ShortcutAction.Window)));
            Captures.Children.Add(Row("Capture the whole screen", Key(ShortcutAction.Screen), () => _ = _app.Do(ShortcutAction.Screen)));
            Captures.Children.Add(Row("Capture a scrolling page", Key(ShortcutAction.Scrolling), () => _ = _app.Do(ShortcutAction.Scrolling)));
            Captures.Children.Add(Row("Record the screen", Key(ShortcutAction.Record), () => _ = _app.Do(ShortcutAction.Record)));
            Captures.Children.Add(Row("Copy text from the screen", Key(ShortcutAction.Text), () => _ = _app.Do(ShortcutAction.Text)));
            Captures.Children.Add(Row("Open the capture bar", Key(ShortcutAction.CaptureBar), _app.OpenCaptureBar));
        }

        Other.Children.Add(Row("Open the captures folder", "", _app.OpenFolder));
        Other.Children.Add(Row("Capture history", "", _app.OpenHistory));
        if (_app.Thumbnails.CanRestore)
            Other.Children.Add(Row("Bring back the last thumbnail", "", () => { Close(); _app.Thumbnails.Restore(); }));
        if (_app.AnyPinLocked)
            Other.Children.Add(Row("Unlock pinned captures", "", () => { Close(); _app.UnlockPins(); }));
        if (_app.Update is { } u)
            Other.Children.Add(Row($"Toastie {u.Version.ToString(3)} is available", "", () =>
            {
                Close();
                Process.Start(new ProcessStartInfo(u.Url) { UseShellExecute = true });
            }));
        Other.Children.Add(Row("Settings", "", _app.OpenSettings));
        Other.Children.Add(Row("Quit", "", () => { Close(); _app.Quit(); }));

        var recent = _app.History.Recent(4).ToList();
        Recent.Items.Clear();
        foreach (var item in recent) Recent.Items.Add(Thumb(item));
        RecentSection.Visibility = recent.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        EmptyRecent.Visibility = EmptyRule.Visibility = recent.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        EmptyRecent.Text = $"Nothing captured yet. Press {Key(ShortcutAction.Area)} to capture an area.";

        Summary.Text = _app.Recording is { } rec
            ? $"Recording, {Format.Timer(rec.Elapsed)}"
            : $"{_app.History.Today} capture{(_app.History.Today == 1 ? "" : "s")} today. Saved to {s.FolderLabel()}.";
    }

    /// <summary>Updates the timer while recording.</summary>
    public void Refresh()
    {
        if (_app.Recording is { } r && Captures.Children.Count > 0 && Captures.Children[0] is Button b && b.Content is Grid g && g.Children[1] is TextBlock note)
        {
            note.Text = Format.Timer(r.Elapsed);
            Summary.Text = $"Recording, {Format.Timer(r.Elapsed)}";
        }
    }

    private Button Row(string label, string note, Action action)
    {
        var grid = new Grid();
        grid.Children.Add(new TextBlock { Text = label });
        grid.Children.Add(new TextBlock { Text = note, Style = (Style)FindResource("MenuNote") });
        var b = new Button { Style = (Style)FindResource("MenuRow"), Content = grid };
        System.Windows.Automation.AutomationProperties.SetName(b, label);
        if (note.Length > 0 && note.Contains('+')) System.Windows.Automation.AutomationProperties.SetAcceleratorKey(b, note);
        b.Click += (_, _) => { if (IsVisible) Close(); action(); };
        return b;
    }

    private Button Thumb(CaptureItem item)
    {
        var img = new Image { Source = item.Thumbnail(120), Stretch = Stretch.UniformToFill };
        var border = new Border
        {
            Width = 60, Height = 40, CornerRadius = new CornerRadius(4), BorderThickness = new Thickness(1), ClipToBounds = true,
            Child = img,
        };
        border.SetResourceReference(Border.BorderBrushProperty, "Line");
        border.SetResourceReference(Border.BackgroundProperty, "Paper");
        var b = new Button
        {
            Content = border, Margin = new Thickness(0, 0, 8, 0), Cursor = Cursors.Hand,
            FocusVisualStyle = (Style)FindResource("FocusRingSmall"),
            Template = (ControlTemplate)System.Windows.Markup.XamlReader.Parse(
                "<ControlTemplate xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' TargetType='Button'><ContentPresenter /></ControlTemplate>"),
            ToolTip = item.Description + (item.IsVideo ? ". Click to open Studio." : ". Click to edit."),
        };
        System.Windows.Automation.AutomationProperties.SetName(b, item.Description);
        b.Click += (_, _) => { Close(); if (item.IsVideo) _app.OpenStudio(item); else _app.OpenEditor(item); };
        Point? down = null;
        b.PreviewMouseLeftButtonDown += (_, e) => down = e.GetPosition(b);
        b.PreviewMouseMove += (_, e) =>
        {
            if (down is not { } d || e.LeftButton != MouseButtonState.Pressed) return;
            var p = e.GetPosition(b);
            if (Math.Abs(p.X - d.X) + Math.Abs(p.Y - d.Y) < 6) return;
            down = null;
            var data = new DataObject();
            data.SetFileDropList(new StringCollection { item.SavedTo ?? item.File });
            DragDrop.DoDragDrop(b, data, DragDropEffects.Copy);
        };
        return b;
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        // Taller than a small screen: the menu scrolls instead of running off it.
        var room = Native.MonitorAt(_anchor.X, _anchor.Y);
        MaxHeight = room.Work.Height / room.Scale - 24;
        Native.Corners(this, 2);
        Native.ExcludeFromCapture(this);
    }

    protected override void OnContentRendered(EventArgs e)
    {
        base.OnContentRendered(e);
        // Place it centred on the click, 12px above it, kept 12px inside the work area, in physical pixels.
        var m = Native.MonitorAt(_anchor.X, _anchor.Y);
        Native.GetWindowRect(new WindowInteropHelper(this).Handle, out var r);
        var gap = (int)(12 * m.Scale);
        var x = Native.Within(_anchor.X - r.Width / 2, m.Work.Left + gap, m.Work.Right - r.Width - gap);
        var y = Native.Within(_anchor.Y - r.Height - gap, m.Work.Top + gap, m.Work.Bottom - r.Height - gap);
        Native.SetWindowPos(new WindowInteropHelper(this).Handle, Native.HWND_TOPMOST, x, y, 0, 0, Native.SWP_NOSIZE);
        Activate();
        if (Captures.Children.Count > 0) ((UIElement)Captures.Children[0]).Focus();
    }

    protected override void OnDeactivated(EventArgs e)
    {
        base.OnDeactivated(e);
        if (IsVisible) Close();
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        switch (e.Key)
        {
            case Key.Escape: Close(); break;
            case Key.Down: MoveFocus(new TraversalRequest(FocusNavigationDirection.Next)); break;
            case Key.Up: MoveFocus(new TraversalRequest(FocusNavigationDirection.Previous)); break;
            default: base.OnKeyDown(e); return;
        }
        e.Handled = true;
    }

    private new void MoveFocus(TraversalRequest req) => (Keyboard.FocusedElement as UIElement)?.MoveFocus(req);
}
