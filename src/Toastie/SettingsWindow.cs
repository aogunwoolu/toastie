using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using Toastie.Recording;

namespace Toastie;

/// <summary>"Toastie settings": one scrolling column of groups, laid out like Brisket's Settings.</summary>
public sealed class SettingsWindow : Window
{
    private readonly App _app = App.Current;
    private readonly StackPanel _root = new() { Margin = new Thickness(24, 14, 24, 28) };
    private readonly TextBlock _summary;
    private readonly Dictionary<ShortcutAction, (Button Button, TextBlock Hint, string DefaultHint)> _shortcuts = new();
    private ShortcutAction? _recording;
    private StackPanel? _uploadGroup;

    private Settings S => _app.Settings;

    public SettingsWindow()
    {
        Title = "Toastie settings";
        Width = 520; Height = 760; MinWidth = 440; MinHeight = 420;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        SetResourceReference(BackgroundProperty, "Paper");
        UseLayoutRounding = true;
        Content = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = _root };

        _root.Children.Add(Text("Settings", 24, "Ink", FontWeights.SemiBold));
        _summary = Text("", 14, "Ink2");
        _summary.Margin = new Thickness(0, 6, 0, 0);
        _summary.TextWrapping = TextWrapping.Wrap;
        _root.Children.Add(_summary);
        Summary();

        // Shortcuts
        var g = Section("Shortcuts");
        Shortcut(g, ShortcutAction.Area, "Capture an area", true);
        Shortcut(g, ShortcutAction.PreviousArea, "Capture the last area again");
        Shortcut(g, ShortcutAction.Window, "Capture a window");
        Shortcut(g, ShortcutAction.Screen, "Capture the whole screen");
        Shortcut(g, ShortcutAction.Scrolling, "Capture a scrolling page");
        Shortcut(g, ShortcutAction.Record, "Record the screen, and stop");
        Shortcut(g, ShortcutAction.Text, "Copy text from the screen");
        Shortcut(g, ShortcutAction.CaptureBar, "Open the capture bar");

        // After a capture
        g = Section("After a capture");
        Switch(g, "Copy to the clipboard", null, S.CopyToClipboard, v => S.CopyToClipboard = v, first: true);
        Switch(g, "Save to the captures folder", "Keeps a copy in the folder below. Everything is also kept in the history for a while.", S.SaveToFolder, v => S.SaveToFolder = v);
        Switch(g, "Show a thumbnail", "A small preview in the corner. Drag it into another app, or click it to edit.", S.ShowThumbnail, v => S.ShowThumbnail = v);
        Switch(g, "Close the thumbnail after dragging it out", "Turn off to keep it in the corner after you drop it into another app.", S.CloseThumbnailAfterDrag, v => S.CloseThumbnailAfterDrag = v);
        Combo(g, "Thumbnail corner", new[] { ("Bottom left", (object)false), ("Bottom right", true) }, S.ThumbnailOnRight, v => S.ThumbnailOnRight = (bool)v);
        Combo(g, "Close the thumbnail after", new[] { ("Never", (object)0), ("10 s", 10), ("30 s", 30), ("1 min", 60) }, S.ThumbnailSeconds, v => S.ThumbnailSeconds = (int)v);
        Switch(g, "Point out private details", "Looks for email addresses, card numbers and keys in each screenshot, and offers to hide them. Checked on this PC.", S.WarnPrivate, v => S.WarnPrivate = v);
        Switch(g, "Open the editor straight away", null, S.OpenEditorStraightAway, v => S.OpenEditorStraightAway = v);

        // Files
        g = Section("Files");
        var folderHint = Text(S.SaveFolder, 12, "Ink2");
        Row(g, "Save captures to", folderHint, Quiet("Change", () =>
        {
            var d = new Microsoft.Win32.OpenFolderDialog { InitialDirectory = S.SaveFolder, Title = "Save captures to" };
            if (d.ShowDialog(this) != true) return;
            S.SaveFolder = d.FolderName;
            folderHint.Text = d.FolderName;
            Save();
        }), first: true);
        Combo(g, "Image format", new[] { ("PNG", (object)"PNG"), ("JPEG", "JPEG") }, S.ImageFormat, v => S.ImageFormat = (string)v);
        Combo(g, "Keep history for", new[] { ("1 week", (object)7), ("1 month", 30), ("3 months", 90), ("Forever", 0) }, S.HistoryDays, v => S.HistoryDays = (int)v,
            hint: "Older captures are deleted from the history. Files saved to your folder are kept.");
        Switch(g, "Search the words in captures", "Reads the text in each screenshot on this PC, so the history can find it.", S.SearchableText, v => { S.SearchableText = v; if (v) _ = _app.Index.Backfill(); else foreach (var i in _app.History.Items) i.Text = null; _app.History.SaveText(); });
        Row(g, "Open the captures folder", null, Quiet("Open folder", _app.OpenFolder));

        // Selecting
        g = Section("Selecting");
        Switch(g, "Freeze the screen while selecting", "Keeps menus and hover effects still while you pick an area.", S.FreezeScreen, v => S.FreezeScreen = v, first: true);
        Switch(g, "Show the magnifier", "Pixels, coordinates and the colour under the pointer. C copies the colour.", S.ShowMagnifier, v => S.ShowMagnifier = v);
        Switch(g, "Show measurements", "Puts the width and height along the edges of the selection.", S.ShowMeasurements, v => S.ShowMeasurements = v);
        Switch(g, "Include the cursor", null, S.IncludeCursor, v => S.IncludeCursor = v);
        Switch(g, "Hide desktop icons and wallpaper", "Only while capturing. Nothing in Windows is changed.", S.HideDesktopIcons, v => { S.HideDesktopIcons = v; S.HideWallpaper = v; });
        Combo(g, "Timer", new[] { ("Off", (object)0), ("3 s", 3), ("5 s", 5), ("10 s", 10) }, S.TimerSeconds, v => S.TimerSeconds = (int)v);
        Switch(g, "Play a sound", null, S.PlaySound, v => S.PlaySound = v);

        // Window captures
        g = Section("Window captures");
        Combo(g, "Background", new[] { ("As it is on screen", (object)"Desktop"), ("Transparent", "Transparent"), ("Plain colour", "Colour"), ("Your wallpaper", "Wallpaper") },
            S.WindowBackground, v => S.WindowBackground = (string)v, first: true, wide: true, hint: "Transparent and plain backgrounds hide whatever is behind the window.");
        Switch(g, "Add a shadow", null, S.WindowShadow, v => S.WindowShadow = v);

        // Recording
        g = Section("Recording");
        Combo(g, "Format", new[] { ("MP4", (object)"MP4"), ("GIF", "GIF") }, S.RecordFormat, v => S.RecordFormat = (string)v, first: true);
        Combo(g, "Frame rate", new[] { ("30 fps", (object)30), ("60 fps", 60) }, S.FrameRate, v => S.FrameRate = (int)v);
        var mics = new List<(string, object)> { ("None", "") };
        mics.AddRange(Devices.Microphones().Select(d => (d.Name, (object)d.Id)));
        Combo(g, "Microphone", mics, S.Microphone, v => S.Microphone = (string)v, wide: true);
        Switch(g, "Record system sound", null, S.SystemAudio, v => S.SystemAudio = v);
        var cams = new List<(string, object)> { ("None", "") };
        cams.AddRange(Devices.Cameras().Select(d => (d.Name, (object)d.Id)));
        Combo(g, "Camera", cams, S.Camera, v => S.Camera = (string)v, wide: true);
        Switch(g, "Show the cursor", null, S.RecordCursor, v => S.RecordCursor = v);
        Switch(g, "Show clicks", null, S.ShowClicks, v => S.ShowClicks = v);
        Switch(g, "Show keystrokes", "Shows the keys you press in a corner of the recording. Only shortcuts and special keys, never typing. They're noted with every recording, so you can also turn this on later in Studio.", S.ShowKeystrokes, v => S.ShowKeystrokes = v);
        Combo(g, "Countdown", new[] { ("Off", (object)0), ("3 s", 3), ("5 s", 5) }, S.RecordCountdown, v => S.RecordCountdown = (int)v);
        Combo(g, "GIF width", new[] { ("640 px", (object)640), ("960 px", 960), ("1280 px", 1280) }, S.GifMaxWidth, v => S.GifMaxWidth = (int)v);
        Switch(g, "Open in Studio after recording", null, S.OpenStudioAfterRecording, v => S.OpenStudioAfterRecording = v);

        // Uploads
        _uploadGroup = Section("Uploads");
        BuildUploads();

        // General
        g = Section("General");
        Switch(g, "Start with Windows", null, S.StartWithWindows, v => S.StartWithWindows = v, first: true);
        if (!StorePackage.IsStoreBuild)
            Switch(g, "Check for updates", "Once a day, ask GitHub if there's a newer version. Nothing else is sent.", S.CheckForUpdates, v => S.CheckForUpdates = v);
        var ocr = TextReader.Languages().ToList();
        Row(g, "Text recognition", Text(ocr.Count > 0
            ? $"Reads {string.Join(", ", ocr)}. Add languages in Windows Settings, Time and language, Language."
            : "No languages installed. Add one in Windows Settings, Time and language, Language.", 12, "Ink2"), null);

        var version = Text($"Toastie {typeof(App).Assembly.GetName().Version?.ToString(3)}", 12, "Ink2");
        version.Margin = new Thickness(2, 18, 0, 0);
        _root.Children.Add(version);
    }

    private void Summary()
    {
        long bytes = 0;
        try { bytes = _app.History.Bytes(); } catch { }
        _summary.Text = $"{_app.History.Count:N0} capture{(_app.History.Count == 1 ? "" : "s")} in the history, using {Format.Bytes(bytes)}. Saved to {S.FolderLabel()}.";
    }

    private void Save()
    {
        _app.SaveSettings();
        Summary();
    }

    // Building blocks

    private static TextBlock Text(string s, double size, string brush, FontWeight? weight = null)
    {
        var t = new TextBlock { Text = s, FontSize = size, FontWeight = weight ?? FontWeights.Normal };
        t.SetResourceReference(TextBlock.ForegroundProperty, brush);
        return t;
    }

    private StackPanel Section(string title)
    {
        _root.Children.Add(new TextBlock { Text = title, Style = (Style)FindResource("SectionLabel") });
        var panel = new StackPanel();
        _root.Children.Add(new Border { Style = (Style)FindResource("Group"), Child = panel });
        return panel;
    }

    private Grid Row(StackPanel group, string title, TextBlock? hint, FrameworkElement? control, bool first = false)
    {
        if (!first && group.Children.Count > 0) group.Children.Add(new Rectangle { Style = (Style)FindResource("Divider") });
        var grid = new Grid { Style = (Style)FindResource("Row") };
        grid.ColumnDefinitions.Add(new ColumnDefinition());
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var text = new StackPanel { Margin = new Thickness(0, 0, 16, 0), VerticalAlignment = VerticalAlignment.Center };
        text.Children.Add(new TextBlock { Style = (Style)FindResource("RowTitle"), Text = title });
        if (hint is not null) { hint.Style = (Style)FindResource("RowHint"); text.Children.Add(hint); }
        grid.Children.Add(text);
        if (control is not null)
        {
            control.VerticalAlignment = VerticalAlignment.Center;
            Grid.SetColumn(control, 1);
            grid.Children.Add(control);
            System.Windows.Automation.AutomationProperties.SetName(control, title);
        }
        group.Children.Add(grid);
        return grid;
    }

    private Button Quiet(string label, Action click)
    {
        var b = new Button { Content = label, Style = (Style)FindResource("Quiet"), Padding = new Thickness(10, 4, 10, 4) };
        b.Click += (_, _) => click();
        return b;
    }

    private void Switch(StackPanel group, string title, string? hint, bool value, Action<bool> set, bool first = false)
    {
        var sw = new SwitchBox { Style = (Style)FindResource("Switch"), IsChecked = value };
        sw.Click += (_, _) => { set(sw.IsChecked == true); Save(); };
        var row = Row(group, title, hint is null ? null : new TextBlock { Text = hint }, sw, first);
        // The whole row is clickable.
        row.Background = Brushes.Transparent;
        row.MouseLeftButtonUp += (_, e) =>
        {
            if (sw.IsMouseOver) return;
            sw.IsChecked = !sw.IsChecked;
            set(sw.IsChecked == true);
            Save();
        };
    }

    private void Combo(StackPanel group, string title, IEnumerable<(string Label, object Value)> options, object current, Action<object> set,
        bool first = false, string? hint = null, bool wide = false)
    {
        var box = new ComboBox { Width = wide ? 180 : 150 };
        ComboBoxItem? match = null;
        foreach (var (label, value) in options)
        {
            var item = new ComboBoxItem { Content = label, Tag = value, ToolTip = label };
            box.Items.Add(item);
            if (Equals(value, current)) match = item;
        }
        box.SelectedItem = match ?? (box.Items.Count > 0 ? box.Items[0] : null);
        box.SelectionChanged += (_, _) => { if (box.SelectedItem is ComboBoxItem i) { set(i.Tag); Save(); } };
        Row(group, title, hint is null ? null : new TextBlock { Text = hint }, box, first);
    }

    // Uploads

    private void BuildUploads()
    {
        var g = _uploadGroup!;
        g.Children.Clear();
        var providers = Cloud.Uploads.Providers;
        var choice = new List<(string, object)> { ("Off", "") };
        choice.AddRange(providers.Select(p => (p.Name, (object)p.Id)));
        Combo(g, "Upload to", choice, S.UploadProvider, v =>
        {
            S.UploadProvider = (string)v;
            Dispatcher.BeginInvoke(BuildUploads);
        }, first: true, wide: true, hint: "Captures are only uploaded when you press Upload on a thumbnail or in the history. Choose Off to stop.");

        if (providers.FirstOrDefault(p => p.Id == S.UploadProvider) is not { } provider) return;
        if (provider.Id != "folder")
            group(g, $"Uploading sends the capture and its file name to the service or server you set up here. It keeps them under its own terms, and anyone with the link may be able to open them.");
        if (provider.About.Length > 0)
        {
            group(g, provider.About);
        }
        if (!S.UploadSettings.TryGetValue(provider.Id, out var values)) S.UploadSettings[provider.Id] = values = new();
        foreach (var field in provider.Fields)
        {
            values.TryGetValue(field.Key, out var current);
            FrameworkElement input;
            if (field.Secret)
            {
                var pw = new PasswordBox { Width = 200, Password = Cloud.Secrets.Reveal(current ?? "") };
                pw.LostFocus += (_, _) => { values[field.Key] = Cloud.Secrets.Hide(pw.Password); Save(); };
                input = pw;
            }
            else
            {
                var tb = new TextBox { Width = 200, Text = current ?? field.Default ?? "" };
                tb.LostFocus += (_, _) => { values[field.Key] = tb.Text.Trim(); Save(); };
                input = tb;
            }
            Row(g, field.Label, field.Hint is null ? null : new TextBlock { Text = field.Hint }, input);
        }
        Switch(g, "Copy the link after uploading", null, S.CopyLinkAfterUpload, v => S.CopyLinkAfterUpload = v);
        var status = new TextBlock { Text = "" };
        Row(g, "Check the connection", status, Quiet("Test", async () =>
        {
            status.Text = "Uploading a small test picture…";
            var result = await _app.Cloud.Test();
            status.Text = result;
        }));

        static void group(StackPanel g, string about)
        {
            var t = new TextBlock { Text = about, TextWrapping = TextWrapping.Wrap, FontSize = 12, Margin = new Thickness(16, 0, 16, 12) };
            t.SetResourceReference(TextBlock.ForegroundProperty, "Ink2");
            g.Children.Add(t);
        }
    }

    // Recording a new shortcut, the Brisket way: click it, press the keys.

    private void Shortcut(StackPanel group, ShortcutAction action, string title, bool first = false)
    {
        var defaultHint = action == ShortcutAction.Area ? "Click the shortcut, then press the keys you want. Backspace clears it." : "";
        var hint = new TextBlock { Text = defaultHint };
        var button = new Button { Style = (Style)FindResource("Quiet"), MinWidth = 150, Padding = new Thickness(10, 4, 10, 4) };
        button.Click += (_, _) =>
        {
            if (_recording == action) { StopRecording(); return; }
            StopRecording();
            _recording = action;
            _app.SuspendShortcuts(); // so pressing a current shortcut doesn't start a capture
            button.Content = "Press keys";
            hint.Text = "Press the new shortcut, with Ctrl, Alt, Shift or Win. Esc cancels, Backspace clears it.";
        };
        _shortcuts[action] = (button, hint, defaultHint);
        Row(group, title, hint, button, first);
        ShowShortcut(action);
    }

    private void ShowShortcut(ShortcutAction a)
    {
        var (button, hint, def) = _shortcuts[a];
        var keys = S.Shortcuts.GetValueOrDefault(a, "");
        button.Content = keys.Length > 0 ? Shortcuts.Display(keys) : "Not set";
        hint.Text = _app.FailedShortcuts.Contains(a)
            ? $"{Shortcuts.Display(keys)} is taken by another app. Click it to record a different one."
            : def;
        hint.Visibility = hint.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    protected override void OnPreviewKeyDown(KeyEventArgs e)
    {
        if (_recording is not { } action) { base.OnPreviewKeyDown(e); return; }
        e.Handled = true;
        var key = e.Key == Key.System ? e.SystemKey : e.Key;
        var (_, hint, _) = _shortcuts[action];
        if (key == Key.Escape) { StopRecording(); return; }
        if (key is Key.Back or Key.Delete && Keyboard.Modifiers == ModifierKeys.None)
        {
            S.Shortcuts[action] = "";
            Finish();
            return;
        }
        var shortcut = Shortcuts.FromKeyPress(Keyboard.Modifiers, key);
        if (shortcut is null) return;

        if (S.Shortcuts.Any(kv => kv.Key != action && kv.Value == shortcut))
        {
            hint.Text = $"{Shortcuts.Display(shortcut)} is already Toastie's shortcut for something else. Try another.";
            return;
        }
        if (!_app.TryRegister(action, shortcut))
        {
            hint.Text = $"{Shortcuts.Display(shortcut)} is taken by another app or by Windows. Try another.";
            return;
        }
        S.Shortcuts[action] = shortcut;
        Finish();

        void Finish()
        {
            Save();
            _recording = null;
            _app.RegisterShortcuts();
            foreach (var a in _shortcuts.Keys) ShowShortcut(a);
        }
    }

    private void StopRecording()
    {
        if (_recording is null) return;
        _recording = null;
        _app.RegisterShortcuts();
        foreach (var a in _shortcuts.Keys) ShowShortcut(a);
    }

    protected override void OnDeactivated(EventArgs e)
    {
        base.OnDeactivated(e);
        StopRecording(); // never leave the shortcuts switched off
    }

    protected override void OnClosed(EventArgs e)
    {
        StopRecording();
        base.OnClosed(e);
    }
}
