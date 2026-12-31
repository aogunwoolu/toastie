using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Threading;
using Microsoft.Win32;
using Toastie.Capture;
using Toastie.Cloud;
using Toastie.Editor;
using Toastie.Recording;
using Toastie.Studio;
using Forms = System.Windows.Forms;

namespace Toastie;

public partial class App : Application
{
    private const string InstanceMutexName = @"Local\Toastie.SingleInstance";
    private const string BarEventName = @"Local\Toastie.CaptureBar";
    private const string SettingsEventName = @"Local\Toastie.Settings";
    private const string QuitEventName = @"Local\Toastie.Quit";

    private Mutex? _instanceMutex;
    private Forms.NotifyIcon? _tray;
    private HotkeyWindow? _hotkeys;
    private TrayFlyout? _flyout;
    private DateTime _flyoutClosedAt;
    private SettingsWindow? _settingsWindow;
    private HistoryWindow? _historyWindow;
    private CaptureBar? _bar;
    private DispatcherTimer? _trimTimer;
    private readonly List<PinWindow> _pins = new();

    public Settings Settings { get; private set; } = new();
    public History History { get; private set; } = null!;
    public Captures Captures { get; private set; } = null!;
    public Thumbnails Thumbnails { get; } = new();
    public Uploads Cloud { get; private set; } = null!;
    public Recorder? Recording { get; private set; }
    public HashSet<ShortcutAction> FailedShortcuts { get; } = new();
    public UpdateInfo? Update { get; private set; }
    public TextIndex Index { get; private set; } = null!;
    public bool IsQuitting { get; private set; }

    public static new App Current => (App)Application.Current;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        FitToScreen.Start();
        DispatcherUnhandledException += (_, args) =>
        {
            Log(args.Exception);
            args.Handled = true;
            // The capture overlay covers every screen. If something failed under it, take it down rather than leave the PC stuck.
            foreach (var o in Windows.OfType<Capture.OverlayWindow>().ToList()) try { o.Abandon(); } catch { }
        };
        TaskScheduler.UnobservedTaskException += (_, args) => { Log(args.Exception); args.SetObserved(); };

        var instance = InstanceMutexName;
#if DEBUG
        // A test copy with its own data folder (TOASTIE_DATA) runs beside your normal one.
        if (Environment.GetEnvironmentVariable("TOASTIE_DATA") is { Length: > 0 } data) instance += ".Test." + data.GetHashCode().ToString("X");
#endif
        _instanceMutex = new Mutex(true, instance, out var first);
        var editImage = ImageToEdit(e.Args);
        if (!first)
        {
            try
            {
                if (editImage is not null)
                {
                    // Hand the picture to the copy that's already running, and let it come to the front.
                    Directory.CreateDirectory(InboxFolder);
                    File.WriteAllText(Path.Combine(InboxFolder, Guid.NewGuid().ToString("N") + ".txt"), editImage);
                    Native.AllowSetForegroundWindow(-1);
                    EventWaitHandle.OpenExisting(EditEventName).Set();
                }
                else EventWaitHandle.OpenExisting(e.Args.Contains("--settings") ? SettingsEventName : BarEventName).Set();
            }
            catch { }
            Shutdown();
            return;
        }
        Listen(BarEventName, () => OpenCaptureBar());
        Listen(SettingsEventName, OpenSettings);
        // Brisket (or anything else) runs "Toastie.exe --edit picture.png" to open a picture in the editor.
        Listen(EditEventName, OpenInbox);
        // Buffet sets this to restart Toastie after an update, or before removing it.
        Listen(QuitEventName, () => _ = QuitAfterRecording());

        Settings = Settings.Load();
        History = new History();
        Captures = new Captures(this);
        Cloud = new Uploads(this);
        Index = new TextIndex(this);
        StartupEntry.Set(Settings.StartWithWindows);

        Palette.Apply(Resources);
        SystemEvents.UserPreferenceChanged += (_, _) => Dispatcher.BeginInvoke(() => { Palette.Apply(Resources); UpdateTray(); });

        _hotkeys = new HotkeyWindow();
        _hotkeys.Pressed += id => Dispatcher.BeginInvoke(() => OnShortcut((ShortcutAction)id));
        CreateTray();
#if DEBUG
        if (Environment.GetEnvironmentVariable("TOASTIE_DATA") is not { Length: > 0 })
#endif
        RegisterShortcuts();

        History.Prune(Settings.HistoryDays);
        var daily = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromHours(6) };
        daily.Tick += (_, _) => { History.Prune(Settings.HistoryDays); _ = CheckForUpdates(); };
        daily.Start();
        _ = Index.Backfill();
        _ = Recorder.RecoverUnfinished(this);
        _ = CheckForUpdates();

#if DEBUG
        // Development aids: TOASTIE_PREVIEW=editor|studio|settings|bar|flyout|history opens that window on start.
        switch (Environment.GetEnvironmentVariable("TOASTIE_PREVIEW"))
        {
            case "editor" when History.Recent(20).FirstOrDefault(i => !i.IsVideo) is { } shot: OpenEditor(shot); return;
            case "studio" when History.Recent(20).FirstOrDefault(i => i.IsVideo && i.Raw is not null) is { } rec: OpenStudio(rec); return;
            case "settings": OpenSettings(); return;
            case "import":
                // Adds the pictures in TOASTIE_IMPORT (separated by ;) to the history, for demo data.
                foreach (var file in (Environment.GetEnvironmentVariable("TOASTIE_IMPORT") ?? "").Split(';', StringSplitOptions.RemoveEmptyEntries))
                    History.AddScreenshot(Pixels.Load(file).ToBitmap(), Path.GetFileNameWithoutExtension(file));
                Shutdown();
                return;
            case "thumbs":
                Dispatcher.BeginInvoke(() => { foreach (var i in History.Recent(3).Reverse()) Thumbnails.Add(i); }, DispatcherPriority.ApplicationIdle);
                return;
            case "colour": Dispatcher.BeginInvoke(() => { ColourPicker.Pick(null, "#4C7BA8"); Shutdown(); }, DispatcherPriority.ApplicationIdle); return;
            case "gradient-editor": Dispatcher.BeginInvoke(() => { GradientEditor.Edit(null); Shutdown(); }, DispatcherPriority.ApplicationIdle); return;
            case "editor-narrow" when History.Recent(20).FirstOrDefault(i => !i.IsVideo) is { } small:
                var narrow = new EditorWindow(small) { Width = double.TryParse(Environment.GetEnvironmentVariable("TOASTIE_EDITOR_WIDTH"), out var ew) ? ew : 760, Height = 560 };
                narrow.ContentRendered += (_, _) =>
                {
                    // Reports any toolbar item whose drawn edge runs past the toolbar, for checking the layout.
                    var bar = (System.Windows.Controls.Panel)narrow.FindName("Toolbar");
                    var lines = new List<string> { $"toolbar {bar.ActualWidth:0}" };
                    void Check(FrameworkElement e)
                    {
                        var drawn = System.Windows.Media.VisualTreeHelper.GetDescendantBounds(e);
                        var at = e.TransformToAncestor(bar).Transform(new Point(0, 0));
                        var right = at.X + Math.Max(e.ActualWidth, drawn.Right);
                        if (right > bar.ActualWidth + 0.5) lines.Add($"CUT {e.GetType().Name} {(e as FrameworkElement)?.Name} right {right:0}");
                    }
                    foreach (FrameworkElement child in bar.Children)
                    {
                        Check(child);
                        if (child is System.Windows.Controls.Panel p) foreach (FrameworkElement g in p.Children) Check(g);
                    }
                    File.WriteAllLines(Path.Combine(Settings.Folder, "layout.txt"), lines);
                };
                narrow.Show();
                return;
            case "selftest":
                // Saves and reopens a project, the path Save and copy takes. Writes the outcome to selftest.txt.
                try
                {
                    var s = Editor.Session.FromImage(new Pixels(320, 200).ToBitmap());
                    s.Doc.Shapes.Add(new Editor.TextShape { At = new Point(10, 10), Text = "Toastie" });
                    s.Doc.Backdrop.On = true; s.Doc.Backdrop.Fill = "Gradient"; s.Doc.Backdrop.Grain = false;
                    var file = Path.Combine(Settings.Folder, "selftest.toastie");
                    s.Save(file);
                    var back = Editor.Session.Load(file);
                    var bmp = back.Renderer.Export(back.Doc);
                    File.WriteAllText(Path.Combine(Settings.Folder, "selftest.txt"), $"ok {back.Doc.Shapes.Count} shapes, export {bmp.PixelWidth}x{bmp.PixelHeight}");
                }
                catch (Exception ex) { File.WriteAllText(Path.Combine(Settings.Folder, "selftest.txt"), "failed " + ex); }
                Shutdown();
                return;
            case "gradients":
                // Writes every gradient background to one sheet, for checking them by eye.
                var sheet = new Pixels(3 * 400 + 40, 3 * 240 + 40);
                for (var i = 0; i < Gradients.All.Length; i++)
                    sheet.Paste(Pixels.From(Gradients.Render(Gradients.All[i], 390, 230)), 10 + i % 3 * 410, 10 + i / 3 * 250);
                Pixels.Save(sheet.ToBitmap(), Path.Combine(Settings.Folder, "gradients.png"), "PNG");
                Shutdown();
                return;
            case "bar": OpenCaptureBar(); return;
            case "area": Dispatcher.BeginInvoke(() => _ = Do(ShortcutAction.Area), DispatcherPriority.ApplicationIdle); return;
            case "history": OpenHistory(); return;
            case "record":
                // Records 3 seconds of part of the main screen, then saves it as MP4 and GIF. For checking the encoder.
                Settings.RecordCountdown = 0;
                Dispatcher.BeginInvoke(async () =>
                {
                    var main = Native.Monitors().First(x => x.Primary).Bounds;
                    var area = new Native.RECT(main.Left + main.Width / 2 - 480, main.Top + main.Height / 2 - 300, main.Left + main.Width / 2 + 480, main.Top + main.Height / 2 + 300);
                    foreach (var gif in new[] { false, true })
                    {
                        await StartRecording(new Selection(area, IntPtr.Zero, "", null, false), gif);
                        await Task.Delay(3000);
                        if (Recording is { } rec) await rec.Stop();
                        while (Recording is not null) await Task.Delay(200);
                    }
                    File.WriteAllLines(Path.Combine(Settings.Folder, "record-test.txt"), History.Items.Where(i => i.IsVideo).Select(i => $"{i.Kind} {i.File} {i.Seconds:F2}s {(File.Exists(i.File) ? new FileInfo(i.File).Length : -1)} bytes"));
                }, DispatcherPriority.ApplicationIdle);
                return;
            case "flyout": Dispatcher.BeginInvoke(() => ToggleFlyout(Forms.Cursor.Position), DispatcherPriority.ApplicationIdle); return;
        }
#endif

        if (e.Args.FirstOrDefault(x => x.EndsWith(".toastie", StringComparison.OrdinalIgnoreCase) && File.Exists(x)) is { } project) OpenProject(project);
        else if (editImage is not null) OpenImage(editImage);
        else if (e.Args.Contains("--settings")) OpenSettings();
        else if (StorePackage.IsStoreBuild && !StorePackage.StartedAtSignIn(e.Args))
        {
            // Opened from Start: always show something. First the settings, which list the shortcuts, then the capture bar.
            if (Settings.FirstRunDone) { Dispatcher.BeginInvoke(OpenCaptureBar, DispatcherPriority.ApplicationIdle); return; }
            Settings.FirstRunDone = true;
            Settings.Save();
            OpenSettings();
        }
        else if (!StorePackage.IsStoreBuild && !Settings.FirstRunDone)
        {
            // First run: show the menu once so the shortcuts are in front of you. No welcome screen.
            Settings.FirstRunDone = true;
            Settings.Save();
            Dispatcher.BeginInvoke(() =>
            {
                var m = Native.Monitors().First(x => x.Primary);
                ToggleFlyout(new System.Drawing.Point(m.Work.Right - 160, m.Work.Bottom));
            }, DispatcherPriority.ApplicationIdle);
        }
    }

    private void Listen(string name, Action action)
    {
        var ev = new EventWaitHandle(false, EventResetMode.AutoReset, name);
        new Thread(() => { while (ev.WaitOne()) Dispatcher.BeginInvoke(action); }) { IsBackground = true }.Start();
    }

    // Shortcuts

    public void RegisterShortcuts()
    {
        if (_hotkeys is null) return;
        FailedShortcuts.Clear();
        foreach (var (action, keys) in Settings.Shortcuts)
        {
            if (string.IsNullOrWhiteSpace(keys)) { Native.UnregisterHotKey(_hotkeys.Handle, (int)action); continue; }
            if (!TryRegister(action, keys)) FailedShortcuts.Add(action);
        }
        if (FailedShortcuts.Count > 0)
        {
            var names = string.Join(", ", FailedShortcuts.Select(a => Shortcuts.Display(Settings.Shortcuts[a])));
            _tray?.ShowBalloonTip(6000, "Shortcut in use", $"Another app is using {names}. Pick a different one in Toastie's settings.", Forms.ToolTipIcon.None);
        }
    }

    /// <summary>Registers a global shortcut. Returns false if it's invalid or another app already has it.</summary>
    public bool TryRegister(ShortcutAction action, string shortcut)
    {
        if (_hotkeys is null) return false;
        Native.UnregisterHotKey(_hotkeys.Handle, (int)action);
        return Shortcuts.TryParse(shortcut, out var mods, out var key)
               && Native.RegisterHotKey(_hotkeys.Handle, (int)action, mods | Native.MOD_NOREPEAT, key);
    }

    /// <summary>Stops listening for every shortcut, so they can be pressed while recording a new one.</summary>
    public void SuspendShortcuts()
    {
        if (_hotkeys is null) return;
        foreach (var a in Enum.GetValues<ShortcutAction>()) Native.UnregisterHotKey(_hotkeys.Handle, (int)a);
    }

    private void OnShortcut(ShortcutAction action) => _ = Do(action);

    public async Task Do(ShortcutAction action)
    {
        CloseFlyout();
        switch (action)
        {
            case ShortcutAction.CaptureBar: OpenCaptureBar(); break;
            case ShortcutAction.Area: await Captures.Area(); break;
            case ShortcutAction.Window: await Captures.Window(); break;
            case ShortcutAction.PreviousArea: await Captures.PreviousArea(); break;
            case ShortcutAction.Screen: await Captures.Screen(); break;
            case ShortcutAction.Text: await Captures.Text(); break;
            case ShortcutAction.Scrolling: await Captures.Scrolling(); break;
            case ShortcutAction.Record: await Captures.Record(Settings.RecordFormat == "GIF"); break;
        }
    }

    // Windows

    public void OpenCaptureBar()
    {
        CloseFlyout();
        if (Recording is not null) return;
        if (_bar is not null) { _bar.Activate(); return; }
        _bar = new CaptureBar();
        _bar.Closed += (_, _) => { _bar = null; ScheduleTrim(); };
        _bar.Open();
    }

    public void OpenSettings()
    {
        CloseFlyout();
        if (_settingsWindow is null)
        {
            _settingsWindow = new SettingsWindow();
            _settingsWindow.Closed += (_, _) => { _settingsWindow = null; ScheduleTrim(); };
        }
        _settingsWindow.Show();
        if (_settingsWindow.WindowState == WindowState.Minimized) _settingsWindow.WindowState = WindowState.Normal;
        _settingsWindow.Activate();
    }

    public void OpenHistory()
    {
        CloseFlyout();
        if (_historyWindow is null)
        {
            _historyWindow = new HistoryWindow();
            _historyWindow.Closed += (_, _) => { _historyWindow = null; ScheduleTrim(); };
        }
        _historyWindow.Show();
        if (_historyWindow.WindowState == WindowState.Minimized) _historyWindow.WindowState = WindowState.Normal;
        _historyWindow.Activate();
    }

    /// <param name="backToThumbnail">Opened from a corner thumbnail: when the editor closes, the thumbnail comes back, showing any edits.</param>
    public void OpenEditor(CaptureItem item, bool backToThumbnail = false)
    {
        CloseFlyout();
        var existing = Windows.OfType<EditorWindow>().FirstOrDefault(w => w.Item == item);
        if (existing is not null) { BringForward(existing); return; }
        var editor = new EditorWindow(item);
        if (backToThumbnail) editor.Closed += (_, _) => { if (!IsQuitting && item.Exists) Thumbnails.Add(item, quiet: true); };
        editor.Show();
        BringForward(editor);
    }

    /// <summary>Shows a window in front of everything and gives it the keyboard, now and again once it has settled.</summary>
    public static void BringForward(Window w)
    {
        if (w.WindowState == WindowState.Minimized) w.WindowState = WindowState.Normal;
        w.Activate();
        var hwnd = new System.Windows.Interop.WindowInteropHelper(w).Handle;
        Native.ForceForeground(hwnd);
        // Whatever opened it (a thumbnail closing, a menu) can take the foreground back a moment later.
        w.Dispatcher.BeginInvoke(() => { if (w.IsVisible) { Native.ForceForeground(hwnd); w.Activate(); } }, DispatcherPriority.ApplicationIdle);
    }

    /// <summary>Opens a saved .toastie project in the editor, with its marks still editable.</summary>
    public void OpenProject(string path)
    {
        try
        {
            var session = Session.Load(path);
            var item = History.AddScreenshot(session.Renderer.Export(session.Doc), Path.GetFileNameWithoutExtension(path));
            item.Project = History.PathFor(item.Id, ".toastie");
            File.Copy(path, item.Project, overwrite: true);
            History.Update(item);
            OpenEditor(item);
        }
        catch (Exception ex) { Notice.Show("Couldn't open that project.", ex.Message); Log(ex); }
    }

    private const string EditEventName = @"Local\Toastie.Edit";
    private static string InboxFolder => Path.Combine(Settings.Folder, "inbox");

    /// <summary>The picture named by "--edit path" on the command line, if there is one and it exists.</summary>
    private static string? ImageToEdit(string[] args)
    {
        var i = Array.FindIndex(args, a => a.Equals("--edit", StringComparison.OrdinalIgnoreCase));
        return i >= 0 && i + 1 < args.Length && File.Exists(args[i + 1]) ? Path.GetFullPath(args[i + 1]) : null;
    }

    /// <summary>Opens each picture another Toastie process left in the inbox.</summary>
    private void OpenInbox()
    {
        try
        {
            if (!Directory.Exists(InboxFolder)) return;
            foreach (var note in Directory.GetFiles(InboxFolder, "*.txt"))
            {
                string path;
                try { path = File.ReadAllText(note).Trim(); File.Delete(note); }
                catch { continue; }
                if (File.Exists(path)) OpenImage(path);
            }
        }
        catch (Exception ex) { Log(ex); }
    }

    /// <summary>Adds a picture from outside Toastie to the history and opens it in the editor.</summary>
    public void OpenImage(string path)
    {
        try
        {
            var item = History.AddScreenshot(Pixels.Load(path).ToBitmap(), Path.GetFileNameWithoutExtension(path));
            OpenEditor(item);
            if (Windows.OfType<EditorWindow>().FirstOrDefault(w => w.Item == item) is { } editor)
            {
                if (editor.WindowState == WindowState.Minimized) editor.WindowState = WindowState.Normal;
                editor.Activate();
            }
        }
        catch (Exception ex) { Notice.Show("Couldn't open that picture.", ex.Message); Log(ex); }
    }

    public void OpenStudio(CaptureItem item)
    {
        CloseFlyout();
        if (item.Raw is null || !File.Exists(item.Raw))
        {
            Notice.Show("This recording can't be edited.", "Its original was removed from the history. You can still open the saved file.");
            return;
        }
        var existing = Windows.OfType<StudioWindow>().FirstOrDefault(w => w.Item == item);
        if (existing is not null) { BringForward(existing); return; }
        var studio = new StudioWindow(item);
        studio.Show();
        BringForward(studio);
    }

    public void OpenFolder()
    {
        CloseFlyout();
        try
        {
            Directory.CreateDirectory(Settings.SaveFolder);
            Process.Start(new ProcessStartInfo(Settings.SaveFolder) { UseShellExecute = true });
        }
        catch (Exception ex) { Notice.Show("Couldn't open the folder.", ex.Message); }
    }

    // Pins

    public void Pin(CaptureItem item)
    {
        var w = new PinWindow(item);
        w.Closed += (_, _) => _pins.Remove(w);
        _pins.Add(w);
        w.ShowAtCursor();
    }

    public bool AnyPinLocked => _pins.Any(p => p.Locked);

    public void UnlockPins()
    {
        foreach (var p in _pins.Where(p => p.Locked).ToList()) p.Unlock();
    }

    public void PinsChanged() => UpdateTray();

    // Recording

    public async Task StartRecording(Selection sel, bool gif)
    {
        if (Recording is not null) return;
        var r = new Recorder(this, sel, gif);
        Recording = r;
        UpdateTray();
        r.Finished += () => { Recording = null; UpdateTray(); ScheduleTrim(); };
        r.Tick += UpdateTray;
        await r.Start();
    }

    // Updates

    private async Task CheckForUpdates()
    {
        // The Store keeps its copy up to date.
        if (StorePackage.IsStoreBuild || !Settings.CheckForUpdates || (DateTime.Now - Settings.LastUpdateCheck).TotalHours < 23) return;
        // Buffet is keeping Toastie up to date, so there's nothing for Toastie to say about it.
        if (UpdateChecker.BuffetKeepsUpdated()) { Update = null; return; }
        Settings.LastUpdateCheck = DateTime.Now;
        Settings.Save();
        Update = await UpdateChecker.CheckAsync();
    }

    // Settings

    public event Action? SettingsChanged;

    public void SaveSettings()
    {
        Settings.Save();
        StartupEntry.Set(Settings.StartWithWindows);
        History.Prune(Settings.HistoryDays);
        UpdateTray();
        SettingsChanged?.Invoke();
    }

    // Tray

    private void CreateTray()
    {
        _tray = new Forms.NotifyIcon { Visible = true };
        _tray.MouseUp += (_, args) =>
        {
            if (args.Button == Forms.MouseButtons.Left && Recording is { } r) { _ = r.Stop(); return; }
            if (args.Button is Forms.MouseButtons.Left or Forms.MouseButtons.Right) ToggleFlyout(Forms.Cursor.Position);
        };
        UpdateTray();
    }

    public void UpdateTray()
    {
        if (_tray is null) return;
        var icon = IconStore.Tray(Recording is not null);
        if (!ReferenceEquals(_tray.Icon, icon)) _tray.Icon = icon;
        var text = Recording is { } r
            ? $"Toastie: recording, {Format.Timer(r.Elapsed)}. Click to stop."
            : Settings.Shortcuts.TryGetValue(ShortcutAction.Area, out var s) && s.Length > 0
                ? $"Toastie: {Shortcuts.Display(s)} captures an area"
                : "Toastie";
        if (text.Length > 63) text = text[..63];
        if (_tray.Text != text) _tray.Text = text;
        _flyout?.Refresh();
    }

    private void ToggleFlyout(System.Drawing.Point at)
    {
        if (_flyout is not null) { _flyout.Close(); return; }
        if ((DateTime.UtcNow - _flyoutClosedAt).TotalMilliseconds < 300) return;
        _flyout = new TrayFlyout(at);
        _flyout.Closed += (_, _) => { _flyout = null; _flyoutClosedAt = DateTime.UtcNow; ScheduleTrim(); };
        _flyout.Show();
    }

    public void CloseFlyout() => _flyout?.Close();

    // Quitting and memory

    /// <summary>Quitting when asked by another app: a recording in progress is stopped and saved, not thrown away.</summary>
    private async Task QuitAfterRecording()
    {
        if (Recording is { } r) await r.Stop();
        for (var i = 0; Recording is not null && i < 600; i++) await Task.Delay(100); // already being saved: let it finish
        Recording = null;
        Quit();
    }

    public void Quit()
    {
        // Quitting saves a recording in progress. It used to throw it away.
        if (Recording is not null) { _ = QuitAfterRecording(); return; }
        IsQuitting = true;
        CloseFlyout();
        foreach (Window w in Windows.OfType<Window>().ToList()) w.Close();
        Shutdown();
    }

    protected override void OnExit(ExitEventArgs e)
    {
        SuspendShortcuts();
        _hotkeys?.Dispose();
        if (_tray is not null) { _tray.Visible = false; _tray.Dispose(); }
        _instanceMutex?.Dispose();
        base.OnExit(e);
    }

    /// <summary>Once windows have been closed for a while, hand unused memory back to Windows.</summary>
    public void ScheduleTrim()
    {
        _trimTimer ??= new DispatcherTimer(DispatcherPriority.ApplicationIdle) { Interval = TimeSpan.FromSeconds(20) };
        _trimTimer.Stop();
        _trimTimer.Tick -= TrimTick;
        _trimTimer.Tick += TrimTick;
        _trimTimer.Start();
    }

    private void TrimTick(object? sender, EventArgs e)
    {
        _trimTimer!.Stop();
        if (Windows.OfType<Window>().Any(w => w.IsVisible && w is not PinWindow and not ThumbnailWindow) || Recording is not null) return;
        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();
        using var self = Process.GetCurrentProcess();
        Native.SetProcessWorkingSetSize(self.Handle, -1, -1);
    }

    public static void Log(Exception ex)
    {
        try
        {
            Directory.CreateDirectory(Settings.Folder);
            var path = Path.Combine(Settings.Folder, "toastie.log");
            if (File.Exists(path) && new FileInfo(path).Length > 1024 * 1024) File.Move(path, path + ".old", overwrite: true);
            File.AppendAllText(path, $"{DateTime.Now:yyyy-MM-dd HH:mm:ss} {ex}\n\n");
        }
        catch { }
    }
}
