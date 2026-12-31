using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace Toastie;

/// <summary>Make your own gradient background: two to four colours and a direction, with a live preview.</summary>
public sealed class GradientEditor : FloatingWindow
{
    private readonly List<string> _colours;
    private double _angle;
    private readonly Border _preview = new() { Width = 280, Height = 120, CornerRadius = new CornerRadius(6), BorderThickness = new Thickness(1) };
    private readonly StackPanel _stops = new() { Orientation = Orientation.Horizontal, Margin = new Thickness(-6, 10, 0, 0) };
    private readonly Button _add, _remove;
    private readonly TextBlock _angleText = new() { FontSize = 12, VerticalAlignment = VerticalAlignment.Center, Width = 40, TextAlignment = TextAlignment.Right };
    private readonly string _id;
    private Gradient? _result;

    private GradientEditor(Gradient? start)
    {
        Title = start is null ? "New gradient" : "Edit gradient";
        ShowActivated = true;
        SizeToContent = SizeToContent.WidthAndHeight;
        _id = start?.Id ?? "custom-" + Guid.NewGuid().ToString("N")[..8];
        _colours = start?.Colours.ToList() ?? new List<string> { "#1C2530", "#D9825B" };
        _angle = start?.Angle ?? 135;

        var root = new StackPanel { Margin = new Thickness(14) };
        var heading = new TextBlock { Text = Title, FontSize = 13, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 0, 0, 10) };
        heading.SetResourceReference(TextBlock.ForegroundProperty, "Ink");
        root.Children.Add(heading);
        _preview.SetResourceReference(Border.BorderBrushProperty, "Line");
        root.Children.Add(_preview);

        root.Children.Add(Label("Colours, in order. Click one to change it."));
        root.Children.Add(_stops);
        var stopButtons = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 6, 0, 0) };
        _add = new Button { Content = "Add a colour", Style = (Style)FindResource("Quiet") };
        _add.Click += (_, _) => { _colours.Add(_colours[^1]); Refresh(); };
        _remove = new Button { Content = "Remove the last", Style = (Style)FindResource("Quiet"), Margin = new Thickness(8, 0, 0, 0) };
        _remove.Click += (_, _) => { if (_colours.Count > 2) _colours.RemoveAt(_colours.Count - 1); Refresh(); };
        stopButtons.Children.Add(_add);
        stopButtons.Children.Add(_remove);
        root.Children.Add(stopButtons);

        root.Children.Add(Label("Direction"));
        var angleRow = new DockPanel { Margin = new Thickness(0, 4, 0, 0) };
        _angleText.SetResourceReference(TextBlock.ForegroundProperty, "Ink2");
        System.Windows.Documents.Typography.SetNumeralAlignment(_angleText, FontNumeralAlignment.Tabular);
        DockPanel.SetDock(_angleText, Dock.Right);
        angleRow.Children.Add(_angleText);
        var slider = new Slider { Minimum = 0, Maximum = 345, TickFrequency = 15, IsSnapToTickEnabled = true, SmallChange = 15, LargeChange = 45, Value = _angle, Width = 228 };
        System.Windows.Automation.AutomationProperties.SetName(slider, "Direction");
        slider.ValueChanged += (_, e) => { _angle = e.NewValue; Refresh(); };
        angleRow.Children.Add(slider);
        root.Children.Add(angleRow);

        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 14, 0, 0) };
        var cancel = new Button { Content = "Cancel", Style = (Style)FindResource("Quiet") };
        cancel.Click += (_, _) => Close();
        var save = new Button { Content = "Save gradient", Style = (Style)FindResource("Solid"), Margin = new Thickness(8, 0, 0, 0), IsDefault = true };
        save.Click += (_, _) => { _result = Current(); Close(); };
        buttons.Children.Add(cancel);
        buttons.Children.Add(save);
        root.Children.Add(buttons);
        Content = root;
        Refresh();
    }

    private TextBlock Label(string text)
    {
        var t = new TextBlock { Text = text, FontSize = 12, Margin = new Thickness(0, 12, 0, 0) };
        t.SetResourceReference(TextBlock.ForegroundProperty, "Ink2");
        return t;
    }

    private Gradient Current() => new(_id, "Your gradient", _colours.ToArray(), _angle);

    private void Refresh()
    {
        _preview.Background = Gradients.Swatch(Current());
        _angleText.Text = $"{_angle:0}°";
        _stops.Children.Clear();
        for (var i = 0; i < _colours.Count; i++)
        {
            var index = i;
            var b = new RadioButton
            {
                Style = (Style)FindResource("Swatch"), Background = new SolidColorBrush(ColourPicker.Parse(_colours[i]) ?? Colors.Gray),
                ToolTip = $"Colour {i + 1}: {_colours[i]}", GroupName = "Stops" + GetHashCode(),
            };
            System.Windows.Automation.AutomationProperties.SetName(b, $"Colour {i + 1}, {_colours[i]}");
            b.Click += (_, _) =>
            {
                if (ColourPicker.Pick(this, _colours[index], $"Colour {index + 1}") is { } hex) { _colours[index] = hex; Refresh(); }
            };
            _stops.Children.Add(b);
        }
        _add.IsEnabled = _colours.Count < 4;
        _remove.IsEnabled = _colours.Count > 2;
    }

    /// <summary>Opens the editor near the pointer. Saves the gradient to Settings and returns it, or null if cancelled.</summary>
    public static Gradient? Edit(Window? owner, Gradient? start = null)
    {
        var e = new GradientEditor(start) { Owner = owner };
        var m = Native.MonitorAtCursor();
        e.Loaded += (_, _) =>
        {
            Native.GetCursorPos(out var pt);
            var (w, h) = e.PhysicalSize();
            e.PlacePhysical(Native.Within(pt.X - w / 2, m.Work.Left + 12, m.Work.Right - w - 12), Native.Within(pt.Y + 16, m.Work.Top + 12, m.Work.Bottom - h - 12));
        };
        e.ShowDialog();
        if (e._result is not { } g) return null;
        var list = App.Current.Settings.CustomGradients;
        var at = list.FindIndex(x => x.Id == g.Id);
        if (at >= 0) list[at] = g; else list.Add(g);
        App.Current.Settings.Save();
        return g;
    }

    /// <summary>A right-click menu for a custom gradient swatch: edit or delete it.</summary>
    public static ContextMenu Menu(Window owner, Gradient g, Action changed)
    {
        var m = new ContextMenu();
        var edit = new MenuItem { Header = "Edit gradient" };
        edit.Click += (_, _) => { if (Edit(owner, g) is not null) changed(); };
        var delete = new MenuItem { Header = "Delete gradient" };
        delete.Click += (_, _) =>
        {
            App.Current.Settings.CustomGradients.RemoveAll(x => x.Id == g.Id);
            App.Current.Settings.Save();
            changed();
        };
        m.Items.Add(edit);
        m.Items.Add(delete);
        return m;
    }

    protected override void OnPreviewKeyDown(KeyEventArgs e)
    {
        if (e.Key == Key.Escape) { Close(); e.Handled = true; return; }
        base.OnPreviewKeyDown(e);
    }
}
