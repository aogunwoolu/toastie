using System;
using System.Collections.Generic;
using System.Collections.Specialized;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using Toastie.Capture;

namespace Toastie;

/// <summary>
/// "Capture history": everything captured recently, saved or not, newest first. Open, copy, drag out,
/// pin, upload or delete any of it.
/// </summary>
public sealed class HistoryWindow : Window
{
    private readonly App _app = App.Current;
    private readonly ListBox _list;
    private readonly TextBlock _summary;
    private readonly TextBlock _empty;
    private readonly TextBox _search;
    private readonly System.Windows.Threading.DispatcherTimer _searchDelay = new() { Interval = TimeSpan.FromMilliseconds(120) };
    private readonly ToggleButton _all, _shots, _videos;
    private Point? _press;

    public HistoryWindow()
    {
        Title = "Capture history";
        Width = 1040; Height = 720; MinWidth = 720; MinHeight = 400;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        SetResourceReference(BackgroundProperty, "Paper");
        UseLayoutRounding = true;

        var root = new DockPanel();

        // Header: the title on the left, what to show on the right.
        var header = new Grid { Height = 70 };
        header.ColumnDefinitions.Add(new ColumnDefinition());
        header.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        header.SetResourceReference(Panel.BackgroundProperty, "Surface");
        var titles = new StackPanel { Margin = new Thickness(24, 0, 24, 0), VerticalAlignment = VerticalAlignment.Center };
        var title = new TextBlock { Text = "Capture history", FontSize = 20, FontWeight = FontWeights.SemiBold };
        title.SetResourceReference(TextBlock.ForegroundProperty, "Ink");
        _summary = new TextBlock { FontSize = 12, Margin = new Thickness(0, 2, 0, 0), TextTrimming = TextTrimming.CharacterEllipsis };
        _summary.SetResourceReference(TextBlock.ForegroundProperty, "Ink2");
        titles.Children.Add(title);
        titles.Children.Add(_summary);
        header.Children.Add(titles);
        var chips = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 16, 0) };
        Grid.SetColumn(chips, 1);
        _search = new TextBox { Width = 230, FontSize = 13, Padding = new Thickness(8, 5, 8, 5), VerticalAlignment = VerticalAlignment.Center, MaxLength = 200 };
        System.Windows.Automation.AutomationProperties.SetName(_search, "Search the words in captures");
        var hint = new TextBlock { Text = "Search the words in them", FontSize = 13, Margin = new Thickness(11, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center, IsHitTestVisible = false };
        hint.SetResourceReference(TextBlock.ForegroundProperty, "Ink3");
        _searchDelay.Tick += (_, _) => { _searchDelay.Stop(); Fill(); };
        _search.TextChanged += (_, _) => { hint.Visibility = _search.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed; _searchDelay.Stop(); _searchDelay.Start(); };
        var box = new Grid { Margin = new Thickness(0, 0, 12, 0) };
        box.Children.Add(_search);
        box.Children.Add(hint);
        if (_app.Settings.SearchableText) chips.Children.Add(box);
        _all = Chip("All", true);
        _shots = Chip("Screenshots", false);
        _videos = Chip("Recordings", false);
        chips.Children.Add(_all);
        chips.Children.Add(_shots);
        chips.Children.Add(_videos);
        header.Children.Add(chips);
        DockPanel.SetDock(header, Dock.Top);
        root.Children.Add(header);
        var rule = new Rectangle { Height = 1 };
        rule.SetResourceReference(Shape.FillProperty, "Line");
        DockPanel.SetDock(rule, Dock.Top);
        root.Children.Add(rule);

        // Footer: keyboard hints, three spaces apart, as on Brisket's shelf.
        var footer = new TextBlock
        {
            Text = "Ctrl+F searches   Enter opens   Ctrl+C copies   P pins   U uploads   Delete removes   Drag a card into another app",
            FontSize = 12, Margin = new Thickness(24, 8, 24, 10),
        };
        footer.SetResourceReference(TextBlock.ForegroundProperty, "Ink2");
        DockPanel.SetDock(footer, Dock.Bottom);
        root.Children.Add(footer);

        var grid = new Grid();
        _list = new ListBox
        {
            BorderThickness = new Thickness(0), Background = Brushes.Transparent, Padding = new Thickness(16, 12, 16, 12),
            SelectionMode = SelectionMode.Extended,
        };
        ScrollViewer.SetHorizontalScrollBarVisibility(_list, ScrollBarVisibility.Disabled);
        _list.ItemsPanel = new ItemsPanelTemplate(new FrameworkElementFactory(typeof(WrapPanel)));
        _list.ItemContainerStyle = CardStyle();
        _list.MouseDoubleClick += (_, e) => { if (Under(e.OriginalSource) is { } i) Open(i); };
        _list.PreviewMouseLeftButtonDown += (_, e) => _press = e.GetPosition(_list);
        _list.PreviewMouseMove += DragOut;
        _list.KeyDown += Keys;
        _list.ContextMenuOpening += (_, e) => { if (Selected().Length == 0) e.Handled = true; else _list.ContextMenu = Menu(); };
        _list.ContextMenu = new ContextMenu();
        grid.Children.Add(_list);
        _empty = new TextBlock
        {
            Text = $"Nothing captured yet. Press {Shortcuts.Display(_app.Settings.Shortcuts.GetValueOrDefault(ShortcutAction.Area, ""))} to capture an area.",
            FontSize = 14, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
        };
        _empty.SetResourceReference(TextBlock.ForegroundProperty, "Ink2");
        grid.Children.Add(_empty);
        root.Children.Add(grid);
        Content = root;

        _app.History.Changed += Fill;
        _app.Index.Read += Reread;
        Closed += (_, _) => { _app.History.Changed -= Fill; _app.Index.Read -= Reread; _searchDelay.Stop(); };
        Fill();
        Loaded += (_, _) => { if (_list.Items.Count > 0) { _list.SelectedIndex = 0; (_list.ItemContainerGenerator.ContainerFromIndex(0) as UIElement)?.Focus(); } };
    }

    private ToggleButton Chip(string label, bool on)
    {
        var c = new OptionButton { Content = label, Style = (Style)FindResource("WordToggle"), FontWeight = FontWeights.SemiBold, IsChecked = on };
        c.Click += (_, _) =>
        {
            foreach (var other in new[] { _all, _shots, _videos }) other.IsChecked = other == c;
            Fill();
        };
        return c;
    }

    /// <summary>More captures have been read while a search is showing.</summary>
    private void Reread() { if (_search.Text.Trim().Length > 0) { _searchDelay.Stop(); _searchDelay.Start(); } }

    /// <summary>Every word typed has to be somewhere in the picture, its window title or its date.</summary>
    public static bool Matches(CaptureItem i, string search) =>
        search.Split(' ', StringSplitOptions.RemoveEmptyEntries).All(w =>
            (i.Text?.Contains(w, StringComparison.CurrentCultureIgnoreCase) ?? false)
            || i.Source.Contains(w, StringComparison.CurrentCultureIgnoreCase)
            || i.Created.ToString("d MMMM yyyy dddd").Contains(w, StringComparison.CurrentCultureIgnoreCase));

    private void Fill()
    {
        var items = _app.History.Items.Where(i => i.Exists).OrderByDescending(i => i.Created).ToList();
        if (_shots?.IsChecked == true) items = items.Where(i => !i.IsVideo).ToList();
        if (_videos?.IsChecked == true) items = items.Where(i => i.IsVideo).ToList();
        var search = _search.Text.Trim();
        if (search.Length > 0) items = items.Where(i => Matches(i, search)).ToList();
        _empty.Text = search.Length == 0
            ? $"Nothing captured yet. Press {Shortcuts.Display(_app.Settings.Shortcuts.GetValueOrDefault(ShortcutAction.Area, ""))} to capture an area."
            : $"No capture has \"{search}\" in it." + (_app.Index.Waiting > 0 ? $" Still reading {_app.Index.Waiting}." : "");
        _list.Items.Clear();
        foreach (var i in items) _list.Items.Add(i);
        _empty.Visibility = items.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        long bytes = 0;
        try { bytes = _app.History.Bytes(); } catch { }
        var days = _app.Settings.HistoryDays;
        _summary.Text = $"{_app.History.Count:N0} capture{(_app.History.Count == 1 ? "" : "s")}, {Format.Bytes(bytes)}. " +
                        (days > 0 ? $"Kept for {days} days, then deleted. Files saved to your folder stay." : "Kept until you delete them.");
    }

    /// <summary>A card: 236 wide, radius 8, Surface with a 1px Line border; hover Ink3, selected 2px Ink.</summary>
    private Style CardStyle()
    {
        var style = new Style(typeof(ListBoxItem));
        style.Setters.Add(new Setter(FocusVisualStyleProperty, null));
        style.Setters.Add(new Setter(Control.TemplateProperty, new ControlTemplate(typeof(ListBoxItem)) { VisualTree = new FrameworkElementFactory(typeof(ContentPresenter)) }));
        style.Setters.Add(new EventSetter(LoadedEvent, new RoutedEventHandler((s, _) =>
        {
            var item = (ListBoxItem)s;
            if (item.Content is CaptureItem c && item.Tag is null) { item.Tag = "built"; item.Content = Card(c, item); }
        })));
        return style;
    }

    private FrameworkElement Card(CaptureItem c, ListBoxItem container)
    {
        var border = new Border { Width = 236, Margin = new Thickness(0, 0, 12, 12), CornerRadius = new CornerRadius(8), BorderThickness = new Thickness(1), Tag = c };
        border.SetResourceReference(Border.BackgroundProperty, "Surface");
        border.SetResourceReference(Border.BorderBrushProperty, "Line");
        var stack = new StackPanel();
        var inset = new Border { Height = 140, Margin = new Thickness(6, 6, 6, 0), CornerRadius = new CornerRadius(4), ClipToBounds = true };
        inset.SetResourceReference(Border.BackgroundProperty, "Paper");
        var image = new Image { Source = c.Thumbnail(460), Stretch = Stretch.Uniform };
        RenderOptions.SetBitmapScalingMode(image, BitmapScalingMode.HighQuality);
        var g = new Grid();
        g.Children.Add(image);
        if (c.IsVideo)
        {
            var label = new Border { Style = (Style)FindResource("SizeLabel"), Margin = new Thickness(6), HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Bottom };
            label.Child = new TextBlock { Style = (Style)FindResource("SizeText"), Text = (c.Kind == CaptureKind.Gif ? "GIF  " : "") + Format.Duration(c.Seconds) };
            g.Children.Add(label);
        }
        inset.Child = g;
        stack.Children.Add(inset);
        var meta = new DockPanel { Margin = new Thickness(10, 8, 10, 9) };
        var when = new TextBlock { Text = When(c.Created), FontSize = 12 };
        when.SetResourceReference(TextBlock.ForegroundProperty, "Ink");
        var size = new TextBlock { Text = c.IsVideo ? (c.Link is not null ? "Uploaded" : c.SavedTo is not null ? "Saved" : "") : Format.Size(c.Width, c.Height), FontSize = 12, HorizontalAlignment = HorizontalAlignment.Right };
        System.Windows.Documents.Typography.SetNumeralAlignment(size, FontNumeralAlignment.Tabular);
        size.SetResourceReference(TextBlock.ForegroundProperty, "Ink2");
        DockPanel.SetDock(size, Dock.Right);
        meta.Children.Add(size);
        meta.Children.Add(when);
        stack.Children.Add(meta);
        border.Child = stack;
        System.Windows.Automation.AutomationProperties.SetName(container, c.Description);
        container.ToolTip = c.IsVideo ? "Double-click to open Studio" : "Double-click to edit";

        void Paint()
        {
            if (container.IsSelected) { border.BorderThickness = new Thickness(2); border.Margin = new Thickness(-1, -1, 11, 11); border.SetResourceReference(Border.BorderBrushProperty, "Selected"); }
            else { border.BorderThickness = new Thickness(1); border.Margin = new Thickness(0, 0, 12, 12); border.SetResourceReference(Border.BorderBrushProperty, container.IsMouseOver ? "Ink3" : "Line"); }
        }
        container.Selected += (_, _) => Paint();
        container.Unselected += (_, _) => Paint();
        container.MouseEnter += (_, _) => Paint();
        container.MouseLeave += (_, _) => Paint();
        Paint();
        return border;
    }

    private static string When(DateTime t) =>
        t.Date == DateTime.Today ? $"Today, {t:HH:mm}" :
        t.Date == DateTime.Today.AddDays(-1) ? $"Yesterday, {t:HH:mm}" :
        t.ToString("d MMM, HH:mm");

    private CaptureItem[] Selected() => _list.SelectedItems.OfType<object>()
        .Select(o => o as CaptureItem ?? (o as FrameworkElement)?.Tag as CaptureItem).Where(i => i is not null).Cast<CaptureItem>().ToArray();

    private CaptureItem? Under(object source)
    {
        var d = source as DependencyObject;
        while (d is not null and not ListBoxItem) d = VisualTreeHelper.GetParent(d);
        return (d as ListBoxItem)?.Content switch { CaptureItem c => c, FrameworkElement f => f.Tag as CaptureItem, _ => null };
    }

    // Actions

    private void Open(CaptureItem c)
    {
        if (c.IsVideo) _app.OpenStudio(c); else _app.OpenEditor(c);
    }

    private void Copy(CaptureItem[] items)
    {
        if (items.Length == 1 && !items[0].IsVideo) { Captures.CopyImage(items[0], Pixels.Load(items[0].File).ToBitmap()); return; }
        var files = new StringCollection();
        foreach (var i in items) files.Add(i.SavedTo is { } s && File.Exists(s) ? s : i.File);
        try { Clipboard.SetFileDropList(files); Notice.Show($"Copied {items.Length} capture{(items.Length == 1 ? "" : "s")} to the clipboard."); }
        catch { Notice.Show("Couldn't copy to the clipboard.", "Another app is using it. Try again in a moment."); }
    }

    private async void Upload(CaptureItem[] items)
    {
        if (!_app.Cloud.Configured) { Notice.Show("Choose where to upload first.", "Settings, Uploads."); _app.OpenSettings(); return; }
        foreach (var i in items)
        {
            Notice.Show($"Uploading to {_app.Cloud.ProviderName}.");
            var link = await _app.Cloud.Upload(i);
            if (link is null) { Notice.Show("Couldn't upload.", _app.Cloud.LastError); return; }
        }
        Notice.Show(_app.Settings.CopyLinkAfterUpload ? "Uploaded. Link copied to the clipboard." : "Uploaded.");
        Fill();
    }

    private void Delete(CaptureItem[] items)
    {
        foreach (var i in items) _app.History.Delete(i);
        Announcer.Say($"Deleted {items.Length} from the history.");
    }

    private void ShowInFolder(CaptureItem c)
    {
        var path = c.SavedTo is { } s && File.Exists(s) ? s : c.File;
        Process.Start(new ProcessStartInfo("explorer.exe", $"/select,\"{path}\"") { UseShellExecute = true });
    }

    private ContextMenu Menu()
    {
        var items = Selected();
        var m = new ContextMenu();
        void Add(string header, string key, Action a)
        {
            var i = new MenuItem { Header = header, InputGestureText = key };
            i.Click += (_, _) => a();
            m.Items.Add(i);
        }
        if (items.Length == 1) Add(items[0].IsVideo ? "Open in Studio" : "Edit", "Enter", () => Open(items[0]));
        Add("Copy", "Ctrl+C", () => Copy(items));
        if (items.Length == 1 && !items[0].IsVideo) Add("Pin to the screen", "P", () => _app.Pin(items[0]));
        if (items.Length == 1 && !items[0].IsVideo) Add("Copy text from it", "", async () => await Captures.CopyText(Pixels.Load(items[0].File)));
        if (items.Length == 1 && items[0].SavedTo is null) Add("Save to the captures folder", "", () => { _app.Captures.SaveToFolder(items[0], announce: true); Fill(); });
        Add("Upload and copy the link", "U", () => Upload(items));
        if (items.Length == 1 && items[0].Link is { } link) Add("Copy the link", "", () => Captures.SetClipboardText(link));
        if (items.Length == 1) Add("Show in File Explorer", "", () => ShowInFolder(items[0]));
        m.Items.Add(new Separator());
        Add("Delete from the history", "Delete", () => Delete(items));
        return m;
    }

    private void Keys(object sender, KeyEventArgs e)
    {
        var items = Selected();
        if (items.Length == 0) return;
        var ctrl = Keyboard.Modifiers.HasFlag(ModifierKeys.Control);
        switch (e.Key)
        {
            case Key.Enter: Open(items[0]); break;
            case Key.C when ctrl: Copy(items); break;
            case Key.P when !items[0].IsVideo: _app.Pin(items[0]); break;
            case Key.U: Upload(items); break;
            case Key.Delete: Delete(items); break;
            default: return;
        }
        e.Handled = true;
    }

    private void DragOut(object sender, MouseEventArgs e)
    {
        if (_press is not { } p || e.LeftButton != MouseButtonState.Pressed) return;
        var now = e.GetPosition(_list);
        if (Math.Abs(now.X - p.X) + Math.Abs(now.Y - p.Y) < 8) return;
        _press = null;
        if (Under(e.OriginalSource) is not { } c) return;
        var items = Selected().Contains(c) ? Selected() : new[] { c };
        var files = new StringCollection();
        foreach (var i in items) files.Add(i.SavedTo is { } s && File.Exists(s) ? s : i.File);
        var data = new DataObject();
        data.SetFileDropList(files);
        DragDrop.DoDragDrop(_list, data, DragDropEffects.Copy);
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        if (e.Key == Key.Escape && _search.Text.Length > 0) { _search.Text = ""; e.Handled = true; return; }
        if (e.Key == Key.Escape) { Close(); e.Handled = true; return; }
        if (e.Key == Key.F && Keyboard.Modifiers == ModifierKeys.Control) { _search.Focus(); _search.SelectAll(); e.Handled = true; return; }
        base.OnKeyDown(e);
    }
}
