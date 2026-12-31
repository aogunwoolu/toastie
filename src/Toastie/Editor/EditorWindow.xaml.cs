using System;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Toastie.Capture;

namespace Toastie.Editor;

/// <summary>
/// "Edit capture": arrows, shapes, text, step numbers, blur, spotlight, magnifier, crop and a background,
/// all kept as objects so they can be changed later. Each tool remembers the last style you used with it.
/// </summary>
public partial class EditorWindow : Window
{
    private readonly App _app = App.Current;
    private readonly Session _session;
    private TextShape? _editing;
    private bool _loading;
    private bool _closingConfirmed;
    private Action? _offer;
    private readonly System.Windows.Threading.DispatcherTimer _previewTimer = new() { Interval = TimeSpan.FromMilliseconds(90) };

    public CaptureItem Item { get; }

    private static readonly double[] Widths = { 1, 2, 4, 6, 8, 12 };
    private static readonly double[] Sizes = { 14, 16, 20, 24, 32, 48, 64 };

    public EditorWindow(CaptureItem item)
    {
        Item = item;
        _session = Session.Open(item);
        InitializeComponent();
        Canvas.Session = _session;
        Canvas.Changed += OnChanged;
        Canvas.SelectionChanged += OnSelection;
        Canvas.EditText += BeginText;
        Canvas.ZoomChanged += ShowZoom;

        foreach (RadioButton r in Tools.Children) r.Checked += (_, _) => SetTool(Enum.Parse<Tool>((string)r.Tag));
        BuildSwatches();
        foreach (var w in Widths) WidthBox.Items.Add(new ComboBoxItem { Content = $"{w} px", Tag = w });
        foreach (var s in Sizes) SizeBox.Items.Add(new ComboBoxItem { Content = $"{s} px", Tag = s });
        BuildBackdropPanel();
        ZoomBox.SelectedIndex = 0;

        SizeToImage();
        Select(Tool.Arrow);
        Refresh();
        Loaded += (_, _) => Canvas.Focus();
        _previewTimer.Tick += (_, _) => { _previewTimer.Stop(); if (FramePreview.Visibility == Visibility.Visible) ShowPreview(true); };
    }

    private void SizeToImage()
    {
        // Open at the image's size plus the toolbars, up to 90% of the screen it's on.
        var m = Native.MonitorAtCursor();
        var work = m.Work;
        var c = _session.Doc.Canvas;
        var w = Math.Min(Math.Max(c.Width / m.Scale + 120, MinWidth), work.Width / m.Scale * 0.95);
        var h = Math.Min(Math.Max(c.Height / m.Scale + 220, MinHeight), work.Height / m.Scale * 0.95);
        MinWidth = Math.Min(MinWidth, w);
        MinHeight = Math.Min(MinHeight, h);
        Width = w;
        Height = h;
        WindowStartupLocation = WindowStartupLocation.Manual;
        Left = work.Left / m.Scale + (work.Width / m.Scale - w) / 2;
        Top = work.Top / m.Scale + (work.Height / m.Scale - h) / 2;
    }

    // Tools and styles

    private void Select(Tool t)
    {
        foreach (RadioButton r in Tools.Children)
            if ((string)r.Tag == t.ToString()) r.IsChecked = true;
    }

    private string StyleKey(Tool t) => t.ToString();

    private ToolStyle StyleFor(Tool t)
    {
        if (!_app.Settings.ToolStyles.TryGetValue(StyleKey(t), out var s))
        {
            s = new ToolStyle
            {
                Colour = t == Tool.Highlight ? "#F5C400" : "#E5372B",
                Width = t is Tool.Redact ? 6 : t == Tool.Pen ? 4 : t == Tool.Counter ? 4 : 4,
                FontSize = 20,
            };
            _app.Settings.ToolStyles[StyleKey(t)] = s;
        }
        return s;
    }

    private void SetTool(Tool t)
    {
        CommitText();
        ShowPreview(false);
        Canvas.Tool = t;
        Canvas.ToolStyle = StyleFor(t);
        if (t != Tool.Select) Canvas.Select(null);
        ShowStrip(t, Canvas.ToolStyle);
        Canvas.InvalidateVisual();
        Canvas.Focus();
    }

    private void ShowStrip(Tool t, ToolStyle style)
    {
        _loading = true;
        var colour = t is not (Tool.Select or Tool.Crop or Tool.Redact or Tool.Spotlight);
        Swatches.Visibility = CustomColour.Visibility = colour ? Visibility.Visible : Visibility.Collapsed;
        foreach (RadioButton s in Swatches.Children) s.IsChecked = string.Equals((string)s.Tag, style.Colour, StringComparison.OrdinalIgnoreCase);

        WidthBox.Visibility = t is Tool.Arrow or Tool.Line or Tool.Pen or Tool.Rectangle or Tool.Ellipse or Tool.Redact or Tool.Counter or Tool.Magnify
            ? Visibility.Visible : Visibility.Collapsed;
        WidthBox.SelectedItem = WidthBox.Items.Cast<ComboBoxItem>().OrderBy(i => Math.Abs((double)i.Tag - style.Width)).First();
        System.Windows.Automation.AutomationProperties.SetName(WidthBox, t == Tool.Redact ? "Strength" : t == Tool.Counter ? "Size" : "Line width");

        SizeBox.Visibility = t == Tool.Text ? Visibility.Visible : Visibility.Collapsed;
        SizeBox.SelectedItem = SizeBox.Items.Cast<ComboBoxItem>().OrderBy(i => Math.Abs((double)i.Tag - style.FontSize)).First();

        var variants = t switch
        {
            Tool.Arrow => new[] { "Straight", "Curved", "Both ends", "Tapered" },
            Tool.Rectangle or Tool.Ellipse => new[] { "Outline", "Filled" },
            Tool.Redact => new[] { "Blur", "Pixelate", "Cover" },
            Tool.Spotlight => new[] { "Rectangle", "Ellipse" },
            Tool.Text => TextShape.Presets,
            _ => Array.Empty<string>(),
        };
        VariantBox.Items.Clear();
        foreach (var v in variants) VariantBox.Items.Add(v);
        VariantBox.Visibility = variants.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        VariantBox.SelectedIndex = variants.Length > 0 ? Math.Clamp(style.Variant, 0, variants.Length - 1) : -1;
        System.Windows.Automation.AutomationProperties.SetName(VariantBox, t == Tool.Text ? "Text style" : "Style");

        ApplyCropButton.Visibility = t == Tool.Crop ? Visibility.Visible : Visibility.Collapsed;
        ClearCropButton.Visibility = t == Tool.Crop && _session.Doc.Crop is not null ? Visibility.Visible : Visibility.Collapsed;
        _loading = false;
    }

    private void BuildSwatches()
    {
        foreach (var (name, c) in Palette.Annotation)
        {
            var hex = Format.Hex(c);
            var r = new RadioButton { Style = (Style)FindResource("Swatch"), Background = new SolidColorBrush(c), Tag = hex, GroupName = "Colour", ToolTip = name };
            System.Windows.Automation.AutomationProperties.SetName(r, name);
            r.Checked += (_, _) => { if (!_loading) SetColour(hex); };
            Swatches.Children.Add(r);
        }
    }

    private void SetColour(string hex)
    {
        Canvas.ToolStyle.Colour = hex;
        Canvas.Restyle(s => s.Colour = hex);
        if (_editing is not null) { _editing.Colour = hex; StyleTextEditor(); }
        _app.Settings.Save();
    }

    private void CustomColour_Click(object sender, RoutedEventArgs e)
    {
        if (PickColour(Canvas.ToolStyle.Colour) is { } hex)
        {
            foreach (RadioButton s in Swatches.Children) s.IsChecked = false;
            SetColour(hex);
        }
    }

    private string? PickColour(string current, string title = "Choose a colour") => ColourPicker.Pick(this, current, title);

    private void Width_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (_loading || WidthBox.SelectedItem is not ComboBoxItem i) return;
        var w = (double)i.Tag;
        Canvas.ToolStyle.Width = w;
        Canvas.Restyle(s => s.Width = w);
        _app.Settings.Save();
    }

    private void Size_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (_loading || SizeBox.SelectedItem is not ComboBoxItem i) return;
        var size = (double)i.Tag;
        Canvas.ToolStyle.FontSize = size;
        Canvas.Restyle(s => { if (s is TextShape t) t.Size = size; });
        if (_editing is not null) { _editing.Size = size; StyleTextEditor(); }
        _app.Settings.Save();
    }

    private void Variant_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (_loading || VariantBox.SelectedIndex < 0) return;
        var v = VariantBox.SelectedIndex;
        Canvas.ToolStyle.Variant = v;
        Canvas.Restyle(s => s.Variant = v);
        if (_editing is not null) { _editing.Variant = v; StyleTextEditor(); }
        _app.Settings.Save();
    }

    private void OnSelection()
    {
        // Selecting a shape shows its style in the strip, so changes apply to it.
        if (Canvas.Selected is { } s and not ImageLayer && Canvas.Tool == Tool.Select)
        {
            var t = s switch
            {
                LineShape { Arrow: true } => Tool.Arrow, LineShape => Tool.Line, PenShape => Tool.Pen, TextShape => Tool.Text,
                CounterShape => Tool.Counter,
                BoxShape b => b.Kind switch
                {
                    BoxKind.Ellipse => Tool.Ellipse, BoxKind.Highlight => Tool.Highlight, BoxKind.Redact => Tool.Redact,
                    BoxKind.Magnify => Tool.Magnify, BoxKind.Spotlight => Tool.Spotlight, _ => Tool.Rectangle,
                },
                _ => Tool.Select,
            };
            ShowStrip(t, new ToolStyle { Colour = s.Colour, Width = s.Width, Variant = s.Variant, FontSize = (s as TextShape)?.Size ?? 20 });
            Canvas.ToolStyle = new ToolStyle { Colour = s.Colour, Width = s.Width, Variant = s.Variant, FontSize = (s as TextShape)?.Size ?? 20 };
        }
        Refresh();
    }

    // Text

    private void BeginText(TextShape t)
    {
        CommitText();
        _editing = t;
        TextEditor.Text = t.Text;
        TextEditor.Visibility = Visibility.Visible;
        StyleTextEditor();
        TextEditor.Focus();
        TextEditor.CaretIndex = TextEditor.Text.Length;
        t.Text = "";
        Canvas.InvalidateVisual();
        t.Text = TextEditor.Text;
    }

    private void StyleTextEditor()
    {
        if (_editing is not { } t) return;
        var s = Canvas.Scale;
        var pad = Renderer.TextPadding(t);
        var pos = Canvas.ToView(new Point(t.At.X + pad.Left, t.At.Y + pad.Top));
        System.Windows.Controls.Canvas.SetLeft(TextEditor, pos.X - 2);
        System.Windows.Controls.Canvas.SetTop(TextEditor, pos.Y);
        TextEditor.FontSize = (t.Variant == 6 ? t.Size * 1.6 : t.Size) * s;
        TextEditor.FontFamily = t.Variant == 5 ? (FontFamily)FindResource("Mono") : SystemFonts.MessageFontFamily;
        TextEditor.FontWeight = t.Variant == 6 ? FontWeights.Bold : FontWeights.SemiBold;
        // The text is drawn on the canvas underneath; the box only shows the caret and selection.
        TextEditor.Foreground = Brushes.Transparent;
        TextEditor.CaretBrush = new SolidColorBrush(t.Variant is 2 or 4 or 5 ? Renderer.Contrast(t.Color) : t.Color);
        TextEditor.SelectionBrush = new SolidColorBrush(Color.FromArgb(90, 0x1A, 0x73, 0xE8));
    }

    private void TextEditor_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (_editing is null) return;
        _editing.Text = TextEditor.Text;
        Canvas.InvalidateVisual();
    }

    private void TextEditor_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape || (e.Key == Key.Enter && Keyboard.Modifiers.HasFlag(ModifierKeys.Control)))
        {
            CommitText();
            Canvas.Focus();
            e.Handled = true;
        }
    }

    private void TextEditor_LostFocus(object sender, KeyboardFocusChangedEventArgs e) => CommitText();

    private void CommitText()
    {
        if (_editing is not { } t) return;
        _editing = null;
        TextEditor.Visibility = Visibility.Collapsed;
        t.Text = TextEditor.Text.TrimEnd();
        if (t.Text.Length == 0) { _session.Doc.Shapes.Remove(t); Canvas.Select(null); }
        OnChanged();
    }

    // Changes, undo, zoom

    private void OnChanged()
    {
        Refresh();
        Canvas.InvalidateVisual();
        if (FramePreview.Visibility == Visibility.Visible) { _previewTimer.Stop(); _previewTimer.Start(); }
    }

    private void Refresh()
    {
        UndoButton.IsEnabled = _session.CanUndo;
        RedoButton.IsEnabled = _session.CanRedo;
        var o = _session.Doc.Output;
        var saved = _session.Dirty ? "Not saved yet" : Item.SavedTo is not null ? "Saved" : "No changes";
        var bg = _session.Doc.Backdrop.On ? "   With background" : "";
        Status.Text = $"{Format.Size((int)o.Width, (int)o.Height)} px   {_app.Settings.ImageFormat}{bg}   {saved}";
        ClearCropButton.Visibility = Canvas.Tool == Tool.Crop && _session.Doc.Crop is not null ? Visibility.Visible : Visibility.Collapsed;
    }

    private void Undo_Click(object sender, RoutedEventArgs e) { CommitText(); _session.Undo(); Canvas.Select(null); OnChanged(); }
    private void Redo_Click(object sender, RoutedEventArgs e) { CommitText(); _session.Redo(); Canvas.Select(null); OnChanged(); }

    private void Zoom_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (_loading || ZoomBox.SelectedItem is not ComboBoxItem i || !IsLoaded) return;
        if (Level(i) is { } z) Canvas.SetZoom(z == 0 ? null : z);
    }

    private static double? Level(ComboBoxItem i) =>
        double.TryParse(i.Tag as string, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var z) ? z : null;

    private void ShowZoom()
    {
        _loading = true;
        ZoomBox.Text = "";
        if (Canvas.Zoom is null) ZoomBox.SelectedIndex = 0;
        else
        {
            var match = ZoomBox.Items.Cast<ComboBoxItem>().FirstOrDefault(i => Level(i) is { } z && Math.Abs(z - Canvas.Scale) < 0.01);
            if (match is not null) ZoomBox.SelectedItem = match;
            else
            {
                var custom = ZoomBox.Items.Cast<ComboBoxItem>().FirstOrDefault(i => (string)i.Tag == "custom");
                if (custom is null) { custom = new ComboBoxItem { Tag = "custom" }; ZoomBox.Items.Add(custom); }
                custom.Content = $"{Math.Round(Canvas.Scale * 100)}%";
                custom.Tag = "custom";
                ZoomBox.SelectedItem = custom;
            }
        }
        _loading = false;
        StyleTextEditor();
    }

    // Crop

    private void ApplyCrop_Click(object sender, RoutedEventArgs e) => Canvas.ApplyCrop();
    private void ClearCrop_Click(object sender, RoutedEventArgs e) => Canvas.ClearCrop();

    // Background

    private void BuildBackdropPanel()
    {        foreach (var p in new[] { 0, 16, 32, 48, 64, 96, 128 }) PaddingBox.Items.Add(new ComboBoxItem { Content = $"{p} px", Tag = (double)p });
        foreach (var r in new[] { 0, 4, 8, 12, 16, 24 }) CornersBox.Items.Add(new ComboBoxItem { Content = $"{r} px", Tag = (double)r });
        foreach (var a in new[] { "Auto", "16:9", "4:3", "1:1", "9:16" }) AspectBox.Items.Add(new ComboBoxItem { Content = a, Tag = a });
        BuildBackdropSwatches(); // after the lists above, which it selects in
    }

    /// <summary>Solid colours, the gradient presets, then your own gradients (right-click one to edit or delete it).</summary>
    private void BuildBackdropSwatches()
    {
        BackdropSwatches.Children.Clear();
        RadioButton Add(string tag, string name, Brush fill, Action pick)
        {
            var r = new RadioButton { Style = (Style)FindResource("Swatch"), GroupName = "Backdrop", Tag = tag, ToolTip = name, Background = fill };
            System.Windows.Automation.AutomationProperties.SetName(r, name);
            r.Checked += (_, _) =>
            {
                if (_loading) return;
                _session.Checkpoint();
                pick();
                OnChanged();
            };
            BackdropSwatches.Children.Add(r);
            return r;
        }
        var b = _session.Doc.Backdrop;
        Add("Transparent", "None (transparent)", (Brush)FindResource("Checker"), () => b.Fill = "Transparent");
        foreach (var (name, c) in Palette.Backgrounds)
        {
            var hex = Format.Hex(c);
            Add(hex, name, new SolidColorBrush(c), () => { b.Fill = "Colour"; b.Colour = hex; });
        }
        foreach (var g in Gradients.Everything)
        {
            var custom = Gradients.Custom.Contains(g);
            var r = Add("g:" + g.Id, custom ? "Your gradient. Right-click to edit or delete it." : g.Name, Gradients.Swatch(g), () => { b.Fill = "Gradient"; b.Gradient = g.Id; });
            System.Windows.Automation.AutomationProperties.SetName(r, custom ? "Your gradient" : g.Name + " gradient");
            if (custom) r.ContextMenu = GradientEditor.Menu(this, g, () => { BuildBackdropSwatches(); OnChanged(); });
        }
        LoadBackdrop();
    }

    private void BackdropGradient_Click(object sender, RoutedEventArgs e)
    {
        if (GradientEditor.Edit(this) is not { } g) return;
        _session.Checkpoint();
        _session.Doc.Backdrop.Fill = "Gradient";
        _session.Doc.Backdrop.Gradient = g.Id;
        BuildBackdropSwatches();
        OnChanged();
    }

    private void LoadBackdrop()
    {
        _loading = true;
        var b = _session.Doc.Backdrop;
        foreach (RadioButton r in BackdropSwatches.Children)
            r.IsChecked = b.Fill switch
            {
                "Transparent" => (string)r.Tag == "Transparent",
                "Gradient" => (string)r.Tag == "g:" + b.Gradient,
                _ => b.Fill == "Colour" && string.Equals((string)r.Tag, b.Colour, StringComparison.OrdinalIgnoreCase),
            };
        PaddingBox.SelectedItem = PaddingBox.Items.Cast<ComboBoxItem>().OrderBy(i => Math.Abs((double)i.Tag - b.Padding)).First();
        CornersBox.SelectedItem = CornersBox.Items.Cast<ComboBoxItem>().OrderBy(i => Math.Abs((double)i.Tag - b.Radius)).First();
        AspectBox.SelectedItem = AspectBox.Items.Cast<ComboBoxItem>().FirstOrDefault(i => (string)i.Tag == b.Aspect) ?? AspectBox.Items[0];
        BalanceSwitch.IsChecked = b.AutoBalance;
        ShadowSwitch.IsChecked = b.Shadow;
        GrainSwitch.IsChecked = b.Grain;
        _loading = false;
    }

    private void Backdrop_Changed(object sender, RoutedEventArgs e)
    {
        if (_loading) return;
        var b = _session.Doc.Backdrop;
        _session.Checkpoint();
        if (PaddingBox.SelectedItem is ComboBoxItem p) b.Padding = (double)p.Tag;
        if (CornersBox.SelectedItem is ComboBoxItem c) b.Radius = (double)c.Tag;
        if (AspectBox.SelectedItem is ComboBoxItem a) b.Aspect = (string)a.Tag;
        b.AutoBalance = BalanceSwitch.IsChecked == true;
        b.Shadow = ShadowSwitch.IsChecked == true;
        b.Grain = GrainSwitch.IsChecked == true;
        OnChanged();
    }

    private void BackdropColour_Click(object sender, RoutedEventArgs e)
    {
        var b = _session.Doc.Backdrop;
        if (PickColour(b.Colour, "Background colour") is not { } hex) return;
        _session.Checkpoint();
        b.Fill = "Colour";
        b.Colour = hex;
        LoadBackdrop();
        OnChanged();
    }

    private void BackdropImage_Click(object sender, RoutedEventArgs e)
    {
        var d = new Microsoft.Win32.OpenFileDialog { Filter = "Images|*.png;*.jpg;*.jpeg;*.bmp;*.webp" };
        if (d.ShowDialog(this) != true) return;
        _session.Checkpoint();
        _session.Doc.Backdrop.Fill = "Image";
        _session.Doc.Backdrop.ImagePath = d.FileName;
        LoadBackdrop();
        OnChanged();
    }

    private void BackdropToggle_Click(object sender, RoutedEventArgs e)
    {
        var on = BackdropToggle.IsChecked == true;
        _session.Checkpoint();
        _session.Doc.Backdrop.On = on;
        BackdropPanel.Visibility = on ? Visibility.Visible : Visibility.Collapsed;
        LoadBackdrop();
        ShowPreview(on);
        OnChanged();
    }

    /// <summary>With the background panel open, the canvas shows the finished picture. Picking a tool goes back to editing.</summary>
    private void ShowPreview(bool on)
    {
        if (on && _session.Doc.Backdrop.On)
        {
            FramePreview.Source = _session.Renderer.Export(_session.Doc);
            FramePreview.MaxWidth = FramePreview.Source.Width;
            FramePreview.MaxHeight = FramePreview.Source.Height;
            FramePreview.Visibility = Visibility.Visible;
            Canvas.Visibility = Visibility.Hidden;
        }
        else
        {
            FramePreview.Visibility = Visibility.Collapsed;
            Canvas.Visibility = Visibility.Visible;
            BackdropPanel.Visibility = Visibility.Collapsed;
        }
        BackdropToggle.IsChecked = _session.Doc.Backdrop.On;
    }

    // Reading text

    private async void CopyText_Click(object sender, RoutedEventArgs e)
    {
        Status.Text = "Reading text…";
        await Captures.CopyText(Pixels.From(_session.Renderer.Export(_session.Doc)));
        Refresh();
    }

    private async void Private_Click(object sender, RoutedEventArgs e)
    {
        Status.Text = "Looking for private details…";
        var (px, rect) = _session.Renderer.Base(_session.Doc);
        var ocr = await TextReader.ReadAsync(px);
        var found = TextReader.FindPrivate(ocr);
        Refresh();
        if (found.Count == 0)
        {
            Offer("Found nothing that looks private: no emails, card numbers, IP addresses or keys.", null, "Close", null);
            return;
        }
        var kinds = found.GroupBy(f => f.Kind).Select(g => $"{g.Count()} {g.Key}{(g.Count() == 1 ? "" : (g.Key.EndsWith("s") ? "es" : "s"))}");
        Offer($"Found {string.Join(", ", kinds)}. Cover them up?", "Hide them", "Leave them", () =>
        {
            _session.Checkpoint();
            foreach (var (_, area) in found)
                _session.Doc.Shapes.Add(new BoxShape { Kind = BoxKind.Redact, Variant = 2, Width = 4, Rect = Rect.Offset(area, (Vector)rect.TopLeft) });
            OnChanged();
        });
    }

    private void Offer(string text, string? yes, string no, Action? action)
    {
        OfferText.Text = text;
        OfferYes.Visibility = yes is null ? Visibility.Collapsed : Visibility.Visible;
        OfferYes.Content = yes;
        OfferNo.Content = no;
        _offer = action;
        OfferBar.Visibility = Visibility.Visible;
        Announcer.Say(text);
        (yes is null ? OfferNo : OfferYes).Focus();
    }

    private void OfferYes_Click(object sender, RoutedEventArgs e) { OfferBar.Visibility = Visibility.Collapsed; _offer?.Invoke(); _offer = null; }
    private void OfferNo_Click(object sender, RoutedEventArgs e) { OfferBar.Visibility = Visibility.Collapsed; _offer = null; Canvas.Focus(); }

    // Saving

    private BitmapSource Render()
    {
        CommitText();
        if (Canvas.PendingCrop is not null) Canvas.ApplyCrop();
        return _session.Renderer.Export(_session.Doc);
    }

    /// <summary>Saves over the capture, keeps the project so the marks stay editable, and copies the result.</summary>
    private void SaveCopy_Click(object sender, RoutedEventArgs e)
    {
        var bmp = Render();
        try
        {
            // The project first: it holds the original, which the next line replaces.
            var project = History.PathFor(Item.Id, ".toastie");
            _session.Save(project);
            Pixels.Save(bmp, Item.File, "PNG");
            Item.Width = bmp.PixelWidth;
            Item.Height = bmp.PixelHeight;
            Item.Project = project;
            Item.Text = null; // cropped or covered words shouldn't still be found
            _app.Index.Add(Item, isNew: false);
            if (_app.Settings.SaveToFolder || Item.SavedTo is not null) _app.Captures.SaveToFolder(Item);
            _app.History.Update(Item);
            Captures.CopyImage(Item, bmp, quiet: true);
            Notice.Show("Saved and copied to the clipboard.");
            _closingConfirmed = true;
            Close();
        }
        catch (Exception ex)
        {
            Notice.Show("Couldn't save the capture.", ex.Message);
            App.Log(ex);
        }
    }

    private void Copy_Click(object sender, RoutedEventArgs e)
    {
        var bmp = Render();
        try
        {
        Captures.CopyImage(Item, bmp, quiet: true);
        // Paste-as-file uses the history file, which is the unedited capture until you save: point it at this version.
        var tmp = Path.Combine(StorePackage.TempFolder, $"Screenshot {Item.Created:yyyy-MM-dd HH.mm.ss}.png");
        Pixels.Save(bmp, tmp, "PNG");
        var data = Clipboard.GetDataObject() as DataObject;
        if (data is not null) { data.SetFileDropList(new System.Collections.Specialized.StringCollection { tmp }); Clipboard.SetDataObject(data, true); }
        }
        catch (Exception ex) { App.Log(ex); Status.Text = "Couldn't copy. Another app may be using the clipboard."; return; }
        Status.Text = "Copied to the clipboard.";
        Announcer.Say("Copied to the clipboard.");
    }

    private void SaveAs_Click(object sender, RoutedEventArgs e)
    {
        var d = new Microsoft.Win32.SaveFileDialog
        {
            FileName = $"Screenshot {Item.Created:yyyy-MM-dd HH.mm.ss}",
            InitialDirectory = _app.Settings.SaveFolder,
            Filter = "PNG image|*.png|JPEG image|*.jpg|Toastie project, keeps the marks editable|*.toastie",
        };
        if (d.ShowDialog(this) != true) return;
        try
        {
            if (d.FileName.EndsWith(".toastie", StringComparison.OrdinalIgnoreCase)) _session.Save(d.FileName);
            else Pixels.Save(Render(), d.FileName, d.FileName.EndsWith(".jpg", StringComparison.OrdinalIgnoreCase) ? "JPEG" : "PNG");
            Status.Text = $"Saved a copy to {Captures.Shorten(d.FileName)}.";
            Announcer.Say(Status.Text);
        }
        catch (Exception ex) { Notice.Show("Couldn't save there.", ex.Message); }
    }

    private void Cancel_Click(object sender, RoutedEventArgs e) => Close();

    protected override void OnClosing(System.ComponentModel.CancelEventArgs e)
    {
        CommitText();
        if (!_closingConfirmed && _session.Dirty && !_app.IsQuitting)
        {
            e.Cancel = true;
            Offer("Close without saving your changes?", "Keep editing", "Discard changes", null);
            OfferNo.Click -= Discard;
            OfferNo.Click += Discard;
        }
        base.OnClosing(e);
    }

    private void Discard(object sender, RoutedEventArgs e)
    {
        OfferNo.Click -= Discard;
        _closingConfirmed = true;
        Close();
    }

    // Keys

    protected override void OnPreviewKeyDown(KeyEventArgs e)
    {
        if (TextEditor.IsKeyboardFocused) { base.OnPreviewKeyDown(e); return; }
        if (Keyboard.FocusedElement is TextBox or ComboBox && e.Key is not (Key.Escape or Key.Enter)) { base.OnPreviewKeyDown(e); return; }
        var ctrl = Keyboard.Modifiers.HasFlag(ModifierKeys.Control);
        var shift = Keyboard.Modifiers.HasFlag(ModifierKeys.Shift);
        switch (e.Key)
        {
            case Key.Z when ctrl && shift: Redo_Click(this, e); break;
            case Key.Z when ctrl: Undo_Click(this, e); break;
            case Key.Y when ctrl: Redo_Click(this, e); break;
            case Key.C when ctrl: Copy_Click(this, e); break;
            case Key.S when ctrl && shift: SaveAs_Click(this, e); break;
            case Key.S when ctrl: SaveCopy_Click(this, e); break;
            case Key.Enter when ctrl: SaveCopy_Click(this, e); break;
            case Key.D0 when ctrl: Canvas.SetZoom(null); break;
            case Key.D1 when ctrl: Canvas.SetZoom(1); break;
            case Key.OemPlus when ctrl: Canvas.SetZoom(Canvas.Scale * 1.25); break;
            case Key.OemMinus when ctrl: Canvas.SetZoom(Canvas.Scale / 1.25); break;
            case Key.Enter when Canvas.Tool == Tool.Crop: Canvas.ApplyCrop(); break;
            case Key.Escape when OfferBar.Visibility == Visibility.Visible: OfferNo_Click(this, e); break;
            case Key.Escape when Canvas.PendingCrop is not null: Canvas.ClearCrop(); break;
            case Key.Escape when Canvas.Selected is not null: Canvas.Select(null); break;
            case Key.Escape: Close(); break;
            case Key.Delete or Key.Back when Canvas.Selected is not null: Canvas.DeleteSelected(); break;
            default:
                if (!ctrl && !Keyboard.Modifiers.HasFlag(ModifierKeys.Alt) && ToolForKey(e.Key) is { } t) { Select(t); break; }
                base.OnPreviewKeyDown(e);
                return;
        }
        e.Handled = true;
    }

    private static Tool? ToolForKey(Key k) => k switch
    {
        Key.V => Tool.Select, Key.A => Tool.Arrow, Key.R => Tool.Rectangle, Key.O => Tool.Ellipse, Key.L => Tool.Line,
        Key.P => Tool.Pen, Key.T => Tool.Text, Key.H => Tool.Highlight, Key.B => Tool.Redact, Key.N => Tool.Counter,
        Key.M => Tool.Magnify, Key.S => Tool.Spotlight, Key.C => Tool.Crop, _ => null,
    };
}
