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

/// <summary>The thumbnail in the corner after every capture. Drag it out, or use its buttons or keys.</summary>
public partial class ThumbnailWindow : FloatingWindow
{
    private readonly App _app = App.Current;
    private readonly DispatcherTimer _closeTimer = new();
    private Point? _press;
    private bool _dragged;
    private StackPanel? _confirm;

    public CaptureItem Item { get; }

    public ThumbnailWindow(CaptureItem item)
    {
        Item = item;
        InitializeComponent();
        Preview.Source = item.Thumbnail(460);
        System.Windows.Automation.AutomationProperties.SetName(ImageBox, item.Description);
        Title = item.Description;
        if (item.IsVideo)
        {
            Duration.Visibility = Visibility.Visible;
            DurationText.Text = Format.Duration(item.Seconds);
            PinButton.Visibility = Visibility.Collapsed;
            DeleteButton.Visibility = Visibility.Visible;
            EditButton.ToolTip = "Edit in Studio (E)";
            System.Windows.Automation.AutomationProperties.SetName(EditButton, "Edit in Studio");
        }
        UploadButton.Visibility = _app.Cloud.Configured ? Visibility.Visible : Visibility.Collapsed;

        var seconds = _app.Settings.ThumbnailSeconds;
        if (seconds > 0)
        {
            _closeTimer.Interval = TimeSpan.FromSeconds(seconds);
            _closeTimer.Tick += (_, _) => { if (!IsMouseOver && !IsKeyboardFocusWithin) Dismiss(); };
            _closeTimer.Start();
        }
        MouseEnter += (_, _) => _closeTimer.Stop();
        MouseLeave += (_, _) => { if (seconds > 0) _closeTimer.Start(); };
        Activated += (_, _) => Frame.SetResourceReference(BorderBrushProperty, "Ink");
        Deactivated += (_, _) => Frame.BorderBrush = System.Windows.Media.Brushes.Transparent;
        Frame.BorderThickness = new Thickness(2);
        Frame.Margin = new Thickness(-1);
    }

    protected override void OnPreviewMouseDown(MouseButtonEventArgs e)
    {
        // The window opens without focus so it never pulls you out of your app. Clicking it gives it the keyboard.
        if (!IsActive)
        {
            Native.RemoveExStyle(Handle, Native.WS_EX_NOACTIVATE);
            Activate();
        }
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
            var folder = Path.Combine(Path.GetTempPath(), "Toastie", "Drag");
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
        Preview.Source = Item.Thumbnail(460);
        Status.Visibility = Visibility.Collapsed;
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
        UploadButton.IsEnabled = false;
        Say($"Uploading to {_app.Cloud.ProviderName}.");
        var link = await _app.Cloud.Upload(Item);
        UploadButton.IsEnabled = true;
        Say(link is null ? _app.Cloud.LastError ?? "Couldn't upload." : "Link copied to the clipboard.");
    }

    private void Delete_Click(object sender, RoutedEventArgs e)
    {
        if (_confirm is not null) return;
        _closeTimer.Stop();
        _confirm = new StackPanel { Margin = new Thickness(2, 6, 0, 0) };
        var q = new TextBlock { Text = $"Delete this recording? It's {Format.Long(Item.Seconds)} long.", FontSize = 12, TextWrapping = TextWrapping.Wrap };
        q.SetResourceReference(TextBlock.ForegroundProperty, "Ink");
        var row = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 6, 0, 0) };
        var keep = new Button { Content = "Keep it", Style = (Style)FindResource("Quiet") };
        keep.Click += (_, _) => { ((Panel)_confirm!.Parent).Children.Remove(_confirm); _confirm = null; };
        var del = new Button { Content = "Delete recording", Style = (Style)FindResource("Solid"), Margin = new Thickness(6, 0, 0, 0) };
        del.Click += (_, _) => { _app.History.Delete(Item); if (Item.SavedTo is { } s) TryDelete(s); Dismiss(); };
        row.Children.Add(keep);
        row.Children.Add(del);
        _confirm.Children.Add(q);
        _confirm.Children.Add(row);
        ((Panel)Status.Parent).Children.Add(_confirm);
        keep.Focus();
    }

    private static void TryDelete(string path) { try { File.Delete(path); } catch { } }

    private void Close_Click(object sender, RoutedEventArgs e) => Dismiss();

    private void Say(string text)
    {
        Status.Text = text;
        Status.Visibility = Visibility.Visible;
        Announcer.Say(text);
    }

    public void Dismiss()
    {
        _closeTimer.Stop();
        _app.Thumbnails.Closed(this);
        Close();
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        var ctrl = Keyboard.Modifiers.HasFlag(ModifierKeys.Control);
        switch (e.Key)
        {
            case Key.Escape: Dismiss(); break;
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

