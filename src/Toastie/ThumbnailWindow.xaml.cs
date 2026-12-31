using System;
using System.Collections.Generic;
using System.Collections.Specialized;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Toastie.Capture;

namespace Toastie;

/// <summary>
/// The picture in the corner after every capture. Drag it out, click it to edit, or use its keys. Its buttons
/// open beside it while the pointer is over it or it has the keyboard, so they never cover the screenshot.
/// </summary>
public partial class ThumbnailWindow : FloatingWindow
{
    private readonly App _app = App.Current;
    private readonly DispatcherTimer _closeTimer = new();
    private Point? _press;
    private bool _dragged;
    private StackPanel? _confirm;
    private StackPanel? _private;
    private readonly DispatcherTimer _hideActions = new() { Interval = TimeSpan.FromMilliseconds(350) };
    private ThumbnailActions? _actions;
    private bool _uploading;

    public CaptureItem Item { get; }

    public ThumbnailWindow(CaptureItem item)
    {
        Item = item;
        InitializeComponent();
        ShowPicture();
        System.Windows.Automation.AutomationProperties.SetName(ImageBox, item.Description);
        Title = item.Description;
        if (item.IsVideo)
        {
            Duration.Visibility = Visibility.Visible;
            DurationText.Text = Format.Duration(item.Seconds);
        }

        var seconds = _app.Settings.ThumbnailSeconds;
        if (seconds > 0)
        {
            _closeTimer.Interval = TimeSpan.FromSeconds(seconds);
            _closeTimer.Tick += (_, _) => { if (!InUse) Dismiss(); };
            _closeTimer.Start();
        }
        MouseEnter += (_, _) => { _closeTimer.Stop(); ShowActions(); };
        MouseLeave += (_, _) => { if (seconds > 0) _closeTimer.Start(); _hideActions.Start(); };
        Activated += (_, _) => { Frame.SetResourceReference(BorderBrushProperty, "Ink"); ShowActions(); };
        Deactivated += (_, _) => { Frame.BorderBrush = System.Windows.Media.Brushes.Transparent; _hideActions.Start(); };
        LocationChanged += (_, _) => _actions?.PlaceBeside(this);
        SizeChanged += (_, _) => _app.Thumbnails.Resized(this);
        // A short wait, so the pointer can cross the gap to the buttons.
        _hideActions.Tick += (_, _) => { if (InUse) return; _hideActions.Stop(); _actions?.Hide(); };
        ContextMenu = new ContextMenu();
        ContextMenuOpening += (_, _) => FillMenu();
    }

    /// <summary>The pointer or the keyboard is on the picture, its buttons or its menu.</summary>
    private bool InUse => IsMouseOver || IsActive || ContextMenu?.IsOpen == true || _actions is { IsVisible: true } a && (a.IsMouseOver || a.IsActive);

    /// <summary>Sizes the window to the picture: at most 240 by 160, never blown up, and never too small to grab.</summary>
    private void ShowPicture()
    {
        var image = Item.Thumbnail(460);
        Preview.Source = image;
        if (image is null) { ImageBox.Width = 240; ImageBox.Height = 135; return; }
        double w = Item.Width > 0 ? Item.Width : image.PixelWidth, h = Item.Height > 0 ? Item.Height : image.PixelHeight;
        var k = Math.Min(1, Math.Min(240 / w, 160 / h));
        ImageBox.Width = Math.Max(72, Math.Round(w * k));
        ImageBox.Height = Math.Max(40, Math.Round(h * k));
    }

    private void ShowActions()
    {
        _hideActions.Stop();
        if (_dragged && _press is null && System.Windows.Input.Mouse.LeftButton == MouseButtonState.Pressed) return;
        _actions ??= new ThumbnailActions(this, Item.IsVideo);
        if (!_actions.IsVisible) _actions.Show();
        _actions.UpdateLayout();
        _actions.PlaceBeside(this);
    }

    public void Run(string action)
    {
        var e = new RoutedEventArgs();
        switch (action)
        {
            case "Copy": Copy_Click(this, e); break;
            case "Save": Save_Click(this, e); break;
            case "Edit": Edit_Click(this, e); break;
            case "Pin": Pin_Click(this, e); break;
            case "Delete": Delete_Click(this, e); break;
            case "Upload": Upload_Click(this, e); break;
            case "Close": Dismiss(); break;
        }
    }

    /// <summary>Everything the buttons do, plus uploading.</summary>
    private void FillMenu()
    {
        var m = ContextMenu!;
        m.Items.Clear();
        void Add(string header, string key, string action)
        {
            var i = new MenuItem { Header = header, InputGestureText = key };
            i.Click += (_, _) => Run(action);
            m.Items.Add(i);
        }
        Add("Copy", "Ctrl+C", "Copy");
        Add("Save as", "Ctrl+S", "Save");
        Add(Item.IsVideo ? "Edit in Studio" : "Edit", "E", "Edit");
        if (!Item.IsVideo) Add("Pin to the screen", "P", "Pin");
        if (_app.Cloud.Configured) Add("Upload and copy the link", "U", "Upload");
        m.Items.Add(new Separator());
        if (Item.IsVideo) Add("Delete", "Delete", "Delete");
        Add("Close", "Esc", "Close");
    }

    /// <summary>The window opens without focus so it never pulls you out of your app. This gives it the keyboard.</summary>
    private void TakeKeyboard()
    {
        if (IsActive) return;
        Native.RemoveExStyle(Handle, Native.WS_EX_NOACTIVATE);
        Activate();
    }
    protected override void OnPreviewMouseDown(MouseButtonEventArgs e)
    {
        TakeKeyboard();
        base.OnPreviewMouseDown(e);
    }

    // Dragging the capture into another app

    private void Image_MouseDown(object sender, MouseButtonEventArgs e)
    {
        _press = e.GetPosition(this);
        _dragged = false;
        ImageBox.CaptureMouse();
    }

    private void Image_MouseMove(object sender, MouseEventArgs e)
    {
        if (_press is not { } p || e.LeftButton != MouseButtonState.Pressed) return;
        var now = e.GetPosition(this);
        if (Math.Abs(now.X - p.X) < SystemParameters.MinimumHorizontalDragDistance && Math.Abs(now.Y - p.Y) < SystemParameters.MinimumVerticalDragDistance) return;
        _dragged = true;
        ImageBox.ReleaseMouseCapture();
        _press = null;
        _hideActions.Stop();
        _actions?.Hide();

        // Offer just the file, the way Explorer does. Rendering the full-size picture as a bitmap as well made the drag
        // stall at the start and over every app that inspects it, and some apps (terminals among them) only take files.
        // A picture is dragged as a copy with a readable name, so an app that moves or deletes what's dropped can't touch
        // the history; that also lets the drag offer Move and Link, which some apps ask for instead of Copy.
        var (path, effects) = DragFile();
        var data = new DataObject();
        data.SetFileDropList(new StringCollection { path });
        data.SetData("Preferred DropEffect", new MemoryStream(BitConverter.GetBytes((int)DragDropEffects.Copy)));

        // Feedback: a picture follows the pointer, and the thumbnail lifts out of the stack.
        var close = _app.Settings.CloseThumbnailAfterDrag;
        Native.GetWindowRect(Handle, out var home);
        var ghost = new DragGhost(Preview.Source);
        ghost.ShowAt(ghost.Follow);
        FadeTo(close ? 0.15 : 0.5, 100);
        GiveFeedbackEventHandler follow = (_, ev) => { ghost.Follow(); ev.UseDefaultCursors = true; };
        ImageBox.GiveFeedback += follow;
        ghost.Track(true);
        DragDropEffects result;
        try { result = DragDrop.DoDragDrop(ImageBox, data, effects); }
        finally { ImageBox.GiveFeedback -= follow; ghost.Track(false); }

        if (result != DragDropEffects.None)
        {
            ghost.Dropped();
            Announcer.Say("Dropped.");
            if (close) { Dismiss(); return; }
            FadeTo(1, 120);
        }
        else
        {
            ghost.Return(home);
            FadeTo(1, 180);
        }
    }

    /// <summary>The file to drag, and what the drag may let the target do with it.</summary>
    private (string Path, DragDropEffects Effects) DragFile()
    {
        var original = Item.SavedTo is { } s && File.Exists(s) ? s : Item.File;
        // Recordings can be large, so they're dragged in place, and never offered as a move.
        if (Item.IsVideo) return (original, DragDropEffects.Copy | DragDropEffects.Link);
        try
        {
            var folder = Path.Combine(StorePackage.TempFolder, "Drag");
            Directory.CreateDirectory(folder);
            var copy = Path.Combine(folder, $"Screenshot {Item.Created:yyyy-MM-dd HH.mm.ss}{Path.GetExtension(original)}");
            File.Copy(original, copy, overwrite: true);
            return (copy, DragDropEffects.Copy | DragDropEffects.Move | DragDropEffects.Link);
        }
        catch { return (original, DragDropEffects.Copy | DragDropEffects.Link); }
    }

    /// <summary>Shows the capture's current picture, after it has been edited.</summary>
    public void Refresh()
    {
        ShowPicture();
        Status.Visibility = Visibility.Collapsed;
        ShowMessages();
    }

    private void Image_MouseUp(object sender, MouseButtonEventArgs e)
    {
        ImageBox.ReleaseMouseCapture();
        if (_press is not null && !_dragged) Edit_Click(sender, e);
        _press = null;
    }

    // Actions

    private void Copy_Click(object sender, RoutedEventArgs e)
    {
        if (Item.IsVideo) Captures.CopyFile(Item.SavedTo ?? Item.File);
        else Captures.CopyImage(Item, Pixels.Load(Item.File).ToBitmap());
    }

    private void Save_Click(object sender, RoutedEventArgs e)
    {
        if (Item.SavedTo is null || !File.Exists(Item.SavedTo))
        {
            if (_app.Captures.SaveToFolder(Item, announce: true)) Say($"Saved to {Captures.Shorten(Path.GetDirectoryName(Item.SavedTo!)!)}.");
            return;
        }
        var ext = Path.GetExtension(Item.SavedTo);
        var dialog = new Microsoft.Win32.SaveFileDialog
        {
            FileName = Path.GetFileName(Item.SavedTo),
            InitialDirectory = Path.GetDirectoryName(Item.SavedTo),
            Filter = ext switch
            {
                ".mp4" => "MP4 video|*.mp4",
                ".gif" => "GIF|*.gif",
                _ => "PNG image|*.png|JPEG image|*.jpg",
            },
        };
        if (dialog.ShowDialog(this) != true) return;
        try
        {
            if (Path.GetExtension(dialog.FileName).Equals(".jpg", StringComparison.OrdinalIgnoreCase))
                Pixels.Save(Pixels.Load(Item.File).ToBitmap(), dialog.FileName, "JPEG");
            else File.Copy(Item.File, dialog.FileName, overwrite: true);
            Say($"Saved to {Captures.Shorten(dialog.FileName)}.");
        }
        catch (Exception ex) { Say("Couldn't save there. " + ex.Message); }
    }

    private void Edit_Click(object sender, RoutedEventArgs e)
    {
        // Close first, so the closing thumbnail can't hand the foreground to another app after the editor opens.
        Dismiss();
        if (Item.IsVideo) _app.OpenStudio(Item); else _app.OpenEditor(Item, backToThumbnail: true);
    }

    private void Pin_Click(object sender, RoutedEventArgs e)
    {
        _app.Pin(Item);
        Dismiss();
    }

    private async void Upload_Click(object sender, RoutedEventArgs e)
    {
        if (_uploading) return;
        _uploading = true;
        Say($"Uploading to {_app.Cloud.ProviderName}.");
        var link = await _app.Cloud.Upload(Item);
        _uploading = false;
        Say(link is null ? _app.Cloud.LastError ?? "Couldn't upload." : "Link copied to the clipboard.");
    }

    private void Delete_Click(object sender, RoutedEventArgs e)
    {
        if (_confirm is not null) return;
        _closeTimer.Stop();
        TakeKeyboard();
        _confirm = new StackPanel { Margin = new Thickness(10, 8, 10, 10) };
        var q = new TextBlock { Text = $"Delete this recording? It's {Format.Long(Item.Seconds)} long.", FontSize = 12, TextWrapping = TextWrapping.Wrap };
        q.SetResourceReference(TextBlock.ForegroundProperty, "Ink");
        var row = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 6, 0, 0) };
        var keep = new Button { Content = "Keep it", Style = (Style)FindResource("Quiet") };
        keep.Click += (_, _) => { Messages.Children.Remove(_confirm); _confirm = null; ShowMessages(); };
        var del = new Button { Content = "Delete recording", Style = (Style)FindResource("Solid"), Margin = new Thickness(6, 0, 0, 0) };
        del.Click += (_, _) => { _app.History.Delete(Item); if (Item.SavedTo is { } s) TryDelete(s); Dismiss(); };
        row.Children.Add(keep);
        row.Children.Add(del);
        _confirm.Children.Add(q);
        _confirm.Children.Add(row);
        Messages.Children.Add(_confirm);
        ShowMessages();
        keep.Focus();
    }

    private static void TryDelete(string path) { try { File.Delete(path); } catch { } }

    private void Close_Click(object sender, RoutedEventArgs e) => Dismiss();

    private void Say(string text)
    {
        Status.Text = text;
        Status.Visibility = Visibility.Visible;
        ShowMessages();
        Announcer.Say(text);
    }

    /// <summary>"Shows an email address and a key." with a button to hide them. It never hides anything by itself.</summary>
    public void OfferToHide(List<(string Kind, Rect Area)> found)
    {
        if (_private is not null) return;
        var kinds = found.GroupBy(f => f.Kind).Select(g => g.Count() == 1 ? (g.Key == "email address" ? "an " : "a ") + g.Key : $"{g.Count()} {g.Key}{(g.Key.EndsWith('s') ? "es" : "s")}").ToList();
        var text = "Shows " + (kinds.Count > 1 ? string.Join(", ", kinds.Take(kinds.Count - 1)) + " and " + kinds[^1] : kinds[0]) + ".";
        _private = new StackPanel { Margin = new Thickness(10, 8, 10, 10) };
        var q = new TextBlock { Text = text, FontSize = 12, TextWrapping = TextWrapping.Wrap };
        q.SetResourceReference(TextBlock.ForegroundProperty, "Ink");
        var row = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 6, 0, 0) };
        var hide = new Button { Content = found.Count == 1 ? "Hide it" : "Hide them", Style = (Style)FindResource("Solid") };
        var leave = new Button { Content = "Leave", Style = (Style)FindResource("Quiet"), Margin = new Thickness(6, 0, 0, 0) };
        void Done() { Messages.Children.Remove(_private); _private = null; ShowMessages(); }
        hide.Click += (_, _) =>
        {
            var ok = TextIndex.Hide(_app, Item, found.Select(f => f.Area).ToList());
            Done();
            if (ok) Refresh();
            Say(ok ? (_app.Settings.CopyToClipboard ? "Hidden, and the clipboard has the safe version." : "Hidden.") : "Couldn't hide them. Open the editor to do it by hand.");
        };
        leave.Click += (_, _) => Done();
        row.Children.Add(hide);
        row.Children.Add(leave);
        _private.Children.Add(q);
        _private.Children.Add(row);
        Messages.Children.Add(_private);
        ShowMessages();
        Announcer.Say(text);
    }

    private void ShowMessages() =>
        Messages.Visibility = Status.Visibility == Visibility.Visible || _confirm is not null || _private is not null ? Visibility.Visible : Visibility.Collapsed;

    public void Dismiss()
    {
        _app.Thumbnails.Closed(this);
        Close();
    }

    protected override void OnClosed(EventArgs e)
    {
        _closeTimer.Stop();
        _hideActions.Stop();
        _actions?.Close();
        _actions = null;
        base.OnClosed(e);
    }

    /// <summary>Keys pressed while the buttons have the keyboard work the same as on the picture.</summary>
    public void HandleKey(KeyEventArgs e) => OnKeyDown(e);

    protected override void OnKeyDown(KeyEventArgs e)
    {
        var ctrl = Keyboard.Modifiers.HasFlag(ModifierKeys.Control);
        switch (e.Key)
        {
            case Key.Escape: Dismiss(); break;
            case Key.Tab when _confirm is null: ShowActions(); _actions?.TakeKeyboard(); break;
            case Key.C when ctrl: Copy_Click(this, e); break;
            case Key.S when ctrl: Save_Click(this, e); break;
            case Key.E: Edit_Click(this, e); break;
            case Key.P when !Item.IsVideo: Pin_Click(this, e); break;
            case Key.U when _app.Cloud.Configured: Upload_Click(this, e); break;
            case Key.Delete when Item.IsVideo: Delete_Click(this, e); break;
            default: base.OnKeyDown(e); return;
        }
        e.Handled = true;
    }
}

/// <summary>
/// The column of buttons beside a thumbnail. A window of its own, so the gap between it and the picture is really
/// empty and nothing covers the screenshot. It opens towards the middle of the screen.
/// </summary>
public sealed class ThumbnailActions : FloatingWindow
{
    private readonly ThumbnailWindow _for;
    private readonly StackPanel _buttons = new() { Margin = new Thickness(3) };

    public ThumbnailActions(ThumbnailWindow owner, bool video)
    {
        _for = owner;
        Owner = owner;
        ShowActivated = false;
        SizeToContent = SizeToContent.WidthAndHeight;
        Title = "Capture actions";
        KeyboardNavigation.SetDirectionalNavigation(_buttons, KeyboardNavigationMode.Cycle);
        KeyboardNavigation.SetTabNavigation(_buttons, KeyboardNavigationMode.Cycle);
        Add("", "Copy", "Copy", "Ctrl+C");
        Add("", "Save", "Save as", "Ctrl+S");
        Add("", "Edit", video ? "Edit in Studio" : "Edit", "E");
        if (video) Add("", "Delete", "Delete", "Delete"); else Add("", "Pin", "Pin to the screen", "P");
        Add("", "Close", "Close", "Esc");
        Content = _buttons;
    }

    private void Add(string glyph, string action, string name, string key)
    {
        var b = new Button { Content = glyph, Style = (Style)FindResource("IconButton"), Margin = new Thickness(0, 1, 0, 1), ToolTip = $"{name} ({key})" };
        System.Windows.Automation.AutomationProperties.SetName(b, name);
        System.Windows.Automation.AutomationProperties.SetAcceleratorKey(b, key);
        b.Click += (_, _) => _for.Run(action);
        _buttons.Children.Add(b);
    }

    /// <summary>Beside the picture, bottoms level. It keeps its full height, so it can rise above a short picture.</summary>
    public void PlaceBeside(ThumbnailWindow w)
    {
        if (!IsVisible) return;
        Native.GetWindowRect(w.Handle, out var r);
        var m = Native.MonitorAt((r.Left + r.Right) / 2, (r.Top + r.Bottom) / 2);
        var (pw, ph) = PhysicalSize();
        var gap = (int)Math.Round(8 * m.Scale);
        var towardsLeft = (r.Left + r.Right) / 2 > (m.Work.Left + m.Work.Right) / 2;
        var y = Math.Clamp(r.Bottom - ph, m.Work.Top, Math.Max(m.Work.Top, m.Work.Bottom - ph));
        PlacePhysical(towardsLeft ? r.Left - gap - pw : r.Right + gap, y);
    }

    /// <summary>Tab from the picture lands on the first button.</summary>
    public void TakeKeyboard()
    {
        Native.RemoveExStyle(Handle, Native.WS_EX_NOACTIVATE);
        Activate();
        Keyboard.Focus(_buttons.Children[0]);
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        if (e.Key is not (Key.Tab or Key.Enter or Key.Space)) _for.HandleKey(e);
        if (!e.Handled) base.OnKeyDown(e);
    }
}
