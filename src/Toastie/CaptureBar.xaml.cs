using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using Toastie.Recording;

namespace Toastie;

/// <summary>
/// One bar for every capture mode, at the top centre of the screen where Snipping Tool's bar appears.
/// The modes on top start a capture straight away. The options underneath are words, underlined when
/// they're on, so you can read how the next capture will be taken.
/// </summary>
public partial class CaptureBar : FloatingWindow
{
    private readonly App _app = App.Current;
    private static string _last = "Area";
    private bool _launching;
    private bool _menuOpen;

    private Settings S => _app.Settings;

    public CaptureBar()
    {
        InitializeComponent();
        ShowActivated = true;
        Refresh();
    }

    public void Open()
    {
        var m = Native.MonitorAtCursor();
        ShowAt(() => TopCentre(m, 24));
        Activate();
        var focus = _last switch
        {
            "Window" => WindowButton, "Screen" => ScreenButton, "Scrolling" => ScrollButton,
            "Record" => RecordButton, "GIF" => GifButton, "Text" => TextButton, _ => AreaButton,
        };
        focus.Focus();
        Keyboard.Focus(focus);
    }

    /// <summary>Shows each option's current state: underlined when on, its value in words, and a tooltip that says it.</summary>
    private void Refresh()
    {
        TimerOption.IsChecked = S.TimerSeconds > 0;
        TimerValue.Text = S.TimerSeconds > 0 ? $"{S.TimerSeconds} s timer" : "No timer";
        TimerOption.ToolTip = S.TimerSeconds > 0 ? $"Timer: {S.TimerSeconds} s" : "Timer: off";

        var aspect = AspectLabel(S.AspectRatio);
        AspectOption.IsChecked = S.AspectRatio != "Free";
        AspectValue.Text = S.AspectRatio == "Free" ? "Any shape" : aspect;
        AspectOption.ToolTip = $"Aspect ratio: {aspect.ToLowerInvariant()}";

        CursorOption.IsChecked = S.IncludeCursor;
        CursorOption.ToolTip = S.IncludeCursor ? "Include the cursor: on" : "Include the cursor: off";
        FreezeOption.IsChecked = S.FreezeScreen;
        FreezeOption.ToolTip = S.FreezeScreen
            ? "Freeze the screen while selecting: on. Menus and videos hold still while you pick."
            : "Freeze the screen while selecting: off";
        // What's inside More counts as on, so a hidden option never changes a capture unannounced.
        var more = new List<string>();
        if (S.HideDesktopIcons || S.HideWallpaper) more.Add("desktop icons and wallpaper hidden");
        if (S.WindowBackground != "Desktop")
            more.Add("window background: " + BackdropLabel(S.WindowBackground).ToLowerInvariant() + (S.WindowShadow ? ", with a shadow" : ""));
        MoreOption.IsChecked = more.Count > 0;
        MoreOption.ToolTip = more.Count > 0 ? "On: " + string.Join("; ", more) : "Desktop icons, window background and save folder";
        var mic = Devices.Microphones().FirstOrDefault(d => d.Id == S.Microphone);
        MicOption.IsChecked = mic is not null;
        MicOption.ToolTip = mic is not null ? $"Microphone: {mic.Name}" : "Microphone: off";
        SoundOption.IsChecked = S.SystemAudio;
        SoundOption.ToolTip = S.SystemAudio ? "Record system sound: on" : "Record system sound: off";
        var cam = Devices.Cameras().FirstOrDefault(d => d.Id == S.Camera);
        CameraOption.IsChecked = cam is not null;
        CameraOption.ToolTip = cam is not null ? $"Camera: {cam.Name}" : "Camera: off";

    }

    private static string AspectLabel(string v) => v switch
    {
        "Free" => "Free",
        _ when v.StartsWith("Fixed ") => v[6..].Replace("x", " × "),
        _ => v,
    };

    private static string BackdropLabel(string v) => v switch
    {
        "Transparent" => "Transparent",
        "Colour" => "Plain colour",
        "Wallpaper" => "Your wallpaper",
        _ => "As it is on screen",
    };

    private void Changed()
    {
        _app.SaveSettings();
        Refresh();
    }

    // Modes

    private void Launch(string mode, ShortcutAction action, Func<System.Threading.Tasks.Task>? custom = null)
    {
        _last = mode;
        _launching = true;
        Close();
        // Let the bar disappear from the screen before the capture starts.
        Dispatcher.BeginInvoke(async () =>
        {
            await System.Threading.Tasks.Task.Delay(80);
            if (custom is not null) await custom(); else await _app.Do(action);
        }, System.Windows.Threading.DispatcherPriority.Background);
    }

    private void Area_Click(object sender, RoutedEventArgs e) => Launch("Area", ShortcutAction.Area);
    private void Window_Click(object sender, RoutedEventArgs e) => Launch("Window", ShortcutAction.Window);
    private void Screen_Click(object sender, RoutedEventArgs e) => Launch("Screen", ShortcutAction.Screen);
    private void Scroll_Click(object sender, RoutedEventArgs e) => Launch("Scrolling", ShortcutAction.Scrolling);
    private void Record_Click(object sender, RoutedEventArgs e) => Launch("Record", ShortcutAction.Record, () => _app.Captures.Record(gif: false));
    private void Gif_Click(object sender, RoutedEventArgs e) => Launch("GIF", ShortcutAction.Record, () => _app.Captures.Record(gif: true));
    private void Text_Click(object sender, RoutedEventArgs e) => Launch("Text", ShortcutAction.Text);
    private void Close_Click(object sender, RoutedEventArgs e) => Close();

    // On/off options

    private void Cursor_Click(object sender, RoutedEventArgs e) { S.IncludeCursor = !S.IncludeCursor; Changed(); }
    private void Freeze_Click(object sender, RoutedEventArgs e) { S.FreezeScreen = !S.FreezeScreen; Changed(); }
    private void Sound_Click(object sender, RoutedEventArgs e) { S.SystemAudio = !S.SystemAudio; Changed(); }

    // Options with a choice: a small menu under the word.

    private void Timer_Click(object sender, RoutedEventArgs e) =>
        Choose(TimerOption, new[] { 0, 3, 5, 10 }.Select(v => (v == 0 ? "Off" : $"{v} s", S.TimerSeconds == v, (Action)(() => S.TimerSeconds = v))));

    private void Aspect_Click(object sender, RoutedEventArgs e) =>
        Choose(AspectOption, new[] { "Free", "16:9", "4:3", "1:1", "Fixed 1280x720", "Fixed 1920x1080", "Fixed 800x600" }
            .Select(v => (v.StartsWith("Fixed") ? "Fixed size, " + AspectLabel(v) : v, S.AspectRatio == v, (Action)(() => S.AspectRatio = v))));

    /// <summary>The options most people set once: what's hidden, what's behind a window, and where files go.</summary>
    private void More_Click(object sender, RoutedEventArgs e)
    {
        Refresh();
        var menu = NewMenu(MoreOption);
        var hide = new MenuItem { Header = "Hide desktop icons and wallpaper", IsCheckable = true, IsChecked = S.HideDesktopIcons || S.HideWallpaper };
        hide.Click += (_, _) => { S.HideDesktopIcons = S.HideWallpaper = hide.IsChecked; Changed(); };
        menu.Items.Add(hide);

        var backdrop = new MenuItem { Header = "Window background" };
        foreach (var v in new[] { "Desktop", "Transparent", "Colour", "Wallpaper" })
        {
            var i = new MenuItem { Header = BackdropLabel(v), IsCheckable = true, IsChecked = S.WindowBackground == v };
            i.Click += (_, _) => { S.WindowBackground = v; Changed(); };
            backdrop.Items.Add(i);
        }
        backdrop.Items.Add(new Separator());
        var shadow = new MenuItem { Header = "Add a shadow", IsCheckable = true, IsChecked = S.WindowShadow };
        shadow.Click += (_, _) => { S.WindowShadow = shadow.IsChecked; Changed(); };
        backdrop.Items.Add(shadow);
        menu.Items.Add(backdrop);

        menu.Items.Add(new Separator());
        var folder = new MenuItem { Header = "Save captures to…", ToolTip = S.SaveFolder };
        folder.Click += (_, _) => Dispatcher.BeginInvoke(ChooseFolder);
        menu.Items.Add(folder);
        Show(menu, MoreOption);
    }
    private void Mic_Click(object sender, RoutedEventArgs e)
    {
        var items = new List<(string, bool, Action)> { ("Off", S.Microphone == "", () => S.Microphone = "") };
        items.AddRange(Devices.Microphones().Select(d => (d.Name, S.Microphone == d.Id, (Action)(() => S.Microphone = d.Id))));
        Choose(MicOption, items, items.Count == 1 ? "No microphone found" : null);
    }

    private void Camera_Click(object sender, RoutedEventArgs e)
    {
        var items = new List<(string, bool, Action)> { ("Off", S.Camera == "", () => S.Camera = "") };
        items.AddRange(Devices.Cameras().Select(d => (d.Name, S.Camera == d.Id, (Action)(() => S.Camera = d.Id))));
        Choose(CameraOption, items, items.Count == 1 ? "No camera found" : null);
    }

    private void ChooseFolder()
    {
        _menuOpen = true;
        var d = new Microsoft.Win32.OpenFolderDialog { InitialDirectory = S.SaveFolder, Title = "Save captures to" };
        if (d.ShowDialog(this) == true) { S.SaveFolder = d.FolderName; Changed(); }
        _menuOpen = false;
        Activate();
    }

    private void Choose(ToggleButton under, IEnumerable<(string Label, bool On, Action Pick)> items, string? heading = null)
    {
        Refresh(); // undo the toggle the click just made; the menu decides
        var menu = NewMenu(under);
        if (heading is not null) menu.Items.Add(new MenuItem { Header = heading, IsEnabled = false });
        foreach (var (label, on, pick) in items)
        {
            if (label == "-") { menu.Items.Add(new Separator()); continue; }
            var i = new MenuItem { Header = label, IsCheckable = true, IsChecked = on };
            i.Click += (_, _) => { pick(); Changed(); };
            menu.Items.Add(i);
        }
        Show(menu, under);
    }

    private static ContextMenu NewMenu(ToggleButton under) => new()
    {
        PlacementTarget = under, Placement = PlacementMode.Bottom, VerticalOffset = 4,
        FontFamily = SystemFonts.MessageFontFamily, FontSize = SystemFonts.MessageFontSize,
    };

    private void Show(ContextMenu menu, ToggleButton under)
    {
        _menuOpen = true;
        menu.Closed += (_, _) => { _menuOpen = false; Activate(); under.Focus(); };
        menu.IsOpen = true;
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        switch (e.Key)
        {
            case Key.Escape: Close(); break;
            case Key.D1 or Key.NumPad1: Area_Click(this, e); break;
            case Key.D2 or Key.NumPad2: Window_Click(this, e); break;
            case Key.D3 or Key.NumPad3: Screen_Click(this, e); break;
            case Key.D4 or Key.NumPad4: Scroll_Click(this, e); break;
            case Key.D5 or Key.NumPad5: Record_Click(this, e); break;
            case Key.D6 or Key.NumPad6: Gif_Click(this, e); break;
            case Key.D7 or Key.NumPad7: Text_Click(this, e); break;
            default: base.OnKeyDown(e); return;
        }
        e.Handled = true;
    }

    protected override void OnDeactivated(EventArgs e)
    {
        base.OnDeactivated(e);
        // Stay open while one of its menus or the folder picker is showing; close when you click elsewhere.
        Dispatcher.BeginInvoke(() =>
        {
            if (!_launching && !_menuOpen && IsVisible && !IsActive) Close();
        }, System.Windows.Threading.DispatcherPriority.Background);
    }
}
