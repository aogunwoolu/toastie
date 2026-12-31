using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;

namespace Toastie;

/// <summary>
/// Toastie's colour picker, in place of Windows' old colour dialog: a saturation and brightness square, a hue strip,
/// the hex value, the annotation colours and your recent ones. Everything is drawn with brushes, so dragging is smooth.
/// </summary>
public sealed class ColourPicker : FloatingWindow
{
    private const double SquareW = 240, SquareH = 160, StripH = 14;
    private double _h, _s, _v;
    private readonly Rectangle _hueFill = new() { Width = SquareW, Height = SquareH };
    private readonly Ellipse _svMark = new() { Width = 12, Height = 12, Stroke = Brushes.White, StrokeThickness = 2, IsHitTestVisible = false };
    private readonly Ellipse _svMarkOuter = new() { Width = 14, Height = 14, Stroke = new SolidColorBrush(Color.FromArgb(153, 0, 0, 0)), StrokeThickness = 1, IsHitTestVisible = false };
    private readonly Rectangle _hueMark = new() { Width = 4, Height = StripH + 4, Stroke = Brushes.White, StrokeThickness = 1.5, IsHitTestVisible = false };
    private readonly Border _preview = new() { Width = 28, Height = 28, CornerRadius = new CornerRadius(14), BorderThickness = new Thickness(1) };
    private readonly TextBox _hex = new() { Width = 96, VerticalAlignment = VerticalAlignment.Center };
    private readonly Canvas _square = new() { Width = SquareW, Height = SquareH, ClipToBounds = true, Cursor = Cursors.Cross, Focusable = true };
    private readonly Canvas _strip = new() { Width = SquareW, Height = StripH + 4, Cursor = Cursors.Hand, Focusable = true };
    private bool _updating;
    private string? _result;

    public string Hex => Format.Hex(Hsv(_h, _s, _v));

    private ColourPicker(string current, string title)
    {
        Title = title;
        ShowActivated = true;
        SizeToContent = SizeToContent.WidthAndHeight;
        (_h, _s, _v) = ToHsv(Parse(current) ?? Colors.Red);

        var root = new StackPanel { Margin = new Thickness(14) };
        var heading = new TextBlock { Text = title, FontSize = 13, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 0, 0, 10) };
        heading.SetResourceReference(TextBlock.ForegroundProperty, "Ink");
        root.Children.Add(heading);

        // The square: hue, then white from the left, then black from the bottom.
        var white = new Rectangle { Width = SquareW, Height = SquareH, Fill = new LinearGradientBrush(Colors.White, Color.FromArgb(0, 255, 255, 255), 0) };
        var black = new Rectangle { Width = SquareW, Height = SquareH, Fill = new LinearGradientBrush(Color.FromArgb(0, 0, 0, 0), Colors.Black, 90) };
        _square.Children.Add(_hueFill);
        _square.Children.Add(white);
        _square.Children.Add(black);
        _square.Children.Add(_svMarkOuter);
        _square.Children.Add(_svMark);
        var squareBorder = new Border { Child = _square, CornerRadius = new CornerRadius(4), BorderThickness = new Thickness(1), ClipToBounds = true };
        squareBorder.SetResourceReference(Border.BorderBrushProperty, "Line");
        System.Windows.Automation.AutomationProperties.SetName(_square, "Saturation and brightness. Arrow keys adjust.");
        root.Children.Add(squareBorder);

        // The hue strip.
        var hues = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(1, 0) };
        for (var i = 0; i <= 6; i++) hues.GradientStops.Add(new GradientStop(Hsv(i * 60 % 360, 1, 1), i / 6.0));
        var hueBar = new Rectangle { Width = SquareW, Height = StripH, Fill = hues, RadiusX = 3, RadiusY = 3, Margin = new Thickness(0, 2, 0, 0) };
        _strip.Children.Add(hueBar);
        _strip.Children.Add(_hueMark);
        _strip.Margin = new Thickness(0, 10, 0, 0);
        System.Windows.Automation.AutomationProperties.SetName(_strip, "Hue. Left and Right adjust.");
        root.Children.Add(_strip);

        // Preview, hex value.
        var row = new DockPanel { Margin = new Thickness(0, 12, 0, 0) };
        _preview.SetResourceReference(Border.BorderBrushProperty, "Line");
        row.Children.Add(_preview);
        _hex.FontFamily = (FontFamily)FindResource("Mono");
        _hex.Margin = new Thickness(10, 0, 0, 0);
        System.Windows.Automation.AutomationProperties.SetName(_hex, "Hex value");
        _hex.TextChanged += (_, _) =>
        {
            if (_updating || Parse(_hex.Text) is not { } c) return;
            (_h, _s, _v) = ToHsv(c);
            Show(updateHex: false);
        };
        row.Children.Add(_hex);
        root.Children.Add(row);

        // Annotation colours and recent ones.
        root.Children.Add(Swatches(Palette.Annotation.Select(a => (a.Name, Format.Hex(a.Color)))));
        var recent = App.Current.Settings.RecentColours;
        if (recent.Count > 0) root.Children.Add(Swatches(recent.Select(h => ("Recent colour " + h, h))));

        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 14, 0, 0) };
        var cancel = new Button { Content = "Cancel", Style = (Style)FindResource("Quiet") };
        cancel.Click += (_, _) => Close();
        var use = new Button { Content = "Use colour", Style = (Style)FindResource("Solid"), Margin = new Thickness(8, 0, 0, 0), IsDefault = true };
        use.Click += (_, _) => Accept();
        buttons.Children.Add(cancel);
        buttons.Children.Add(use);
        root.Children.Add(buttons);
        Content = root;

        _square.MouseLeftButtonDown += (_, e) => { _square.Focus(); _square.CaptureMouse(); PickSv(e.GetPosition(_square)); };
        _square.MouseMove += (_, e) => { if (_square.IsMouseCaptured) PickSv(e.GetPosition(_square)); };
        _square.MouseLeftButtonUp += (_, _) => _square.ReleaseMouseCapture();
        _square.MouseLeftButtonDown += (_, e) => { if (e.ClickCount == 2) Accept(); };
        _strip.MouseLeftButtonDown += (_, e) => { _strip.Focus(); _strip.CaptureMouse(); PickHue(e.GetPosition(_strip).X); };
        _strip.MouseMove += (_, e) => { if (_strip.IsMouseCaptured) PickHue(e.GetPosition(_strip).X); };
        _strip.MouseLeftButtonUp += (_, _) => _strip.ReleaseMouseCapture();
        Show(updateHex: true);
    }

    private WrapPanel Swatches(IEnumerable<(string Name, string Hex)> colours)
    {
        var wrap = new WrapPanel { Margin = new Thickness(-6, 8, 0, 0), MaxWidth = SquareW + 12 };
        foreach (var (name, hex) in colours)
        {
            if (Parse(hex) is not { } c) continue;
            var b = new RadioButton { Style = (Style)FindResource("Swatch"), Background = new SolidColorBrush(c), ToolTip = name, GroupName = "Pick" + GetHashCode() };
            System.Windows.Automation.AutomationProperties.SetName(b, name);
            b.Click += (_, _) => { (_h, _s, _v) = ToHsv(c); Show(updateHex: true); };
            b.MouseDoubleClick += (_, _) => Accept();
            wrap.Children.Add(b);
        }
        return wrap;
    }

    /// <summary>Shows the picker near the pointer. Returns the chosen colour as #RRGGBB, or null if cancelled.</summary>
    public static string? Pick(Window? owner, string current, string title = "Choose a colour")
    {
        var p = new ColourPicker(current, title) { Owner = owner };
        var m = Native.MonitorAtCursor();
        p.SourceInitialized += (_, _) => { };
        p.Loaded += (_, _) =>
        {
            Native.GetCursorPos(out var pt);
            var (w, h) = p.PhysicalSize();
            p.PlacePhysical(Native.Within(pt.X - w / 2, m.Work.Left + 12, m.Work.Right - w - 12), Native.Within(pt.Y + 16, m.Work.Top + 12, m.Work.Bottom - h - 12));
            p._square.Focus();
        };
        p.ShowDialog();
        return p._result;
    }

    private void Accept()
    {
        _result = Hex;
        var recent = App.Current.Settings.RecentColours;
        recent.RemoveAll(r => string.Equals(r, _result, StringComparison.OrdinalIgnoreCase));
        recent.Insert(0, _result);
        if (recent.Count > 7) recent.RemoveRange(7, recent.Count - 7);
        App.Current.Settings.Save();
        Close();
    }

    private void PickSv(Point p)
    {
        _s = Math.Clamp(p.X / SquareW, 0, 1);
        _v = 1 - Math.Clamp(p.Y / SquareH, 0, 1);
        Show(updateHex: true);
    }

    private void PickHue(double x)
    {
        _h = Math.Clamp(x / SquareW, 0, 1) * 359.9;
        Show(updateHex: true);
    }

    private void Show(bool updateHex)
    {
        _hueFill.Fill = new SolidColorBrush(Hsv(_h, 1, 1));
        var x = _s * SquareW;
        var y = (1 - _v) * SquareH;
        Canvas.SetLeft(_svMark, x - 6); Canvas.SetTop(_svMark, y - 6);
        Canvas.SetLeft(_svMarkOuter, x - 7); Canvas.SetTop(_svMarkOuter, y - 7);
        Canvas.SetLeft(_hueMark, _h / 360 * SquareW - 2); Canvas.SetTop(_hueMark, 0);
        _preview.Background = new SolidColorBrush(Hsv(_h, _s, _v));
        if (updateHex)
        {
            _updating = true;
            _hex.Text = Hex;
            _updating = false;
        }
    }

    protected override void OnPreviewKeyDown(KeyEventArgs e)
    {
        var step = Keyboard.Modifiers.HasFlag(ModifierKeys.Shift) ? 0.1 : 0.02;
        if (e.Key == Key.Escape) { Close(); e.Handled = true; return; }
        if (e.Key == Key.Enter && !_hex.IsKeyboardFocused) { Accept(); e.Handled = true; return; }
        if (_square.IsKeyboardFocused)
        {
            switch (e.Key)
            {
                case Key.Left: _s = Math.Max(0, _s - step); break;
                case Key.Right: _s = Math.Min(1, _s + step); break;
                case Key.Up: _v = Math.Min(1, _v + step); break;
                case Key.Down: _v = Math.Max(0, _v - step); break;
                default: base.OnPreviewKeyDown(e); return;
            }
            Show(true);
            e.Handled = true;
            return;
        }
        if (_strip.IsKeyboardFocused && e.Key is Key.Left or Key.Right)
        {
            _h = (_h + (e.Key == Key.Left ? -1 : 1) * step * 360 + 360) % 360;
            Show(true);
            e.Handled = true;
            return;
        }
        base.OnPreviewKeyDown(e);
    }

    // Colour maths

    public static Color? Parse(string? s)
    {
        if (string.IsNullOrWhiteSpace(s)) return null;
        s = s.Trim().TrimStart('#');
        if (s.Length == 3) s = string.Concat(s.Select(ch => $"{ch}{ch}"));
        if (s.Length != 6 || !int.TryParse(s, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var v)) return null;
        return Color.FromRgb((byte)(v >> 16), (byte)(v >> 8), (byte)v);
    }

    public static Color Hsv(double h, double s, double v)
    {
        var c = v * s;
        var x = c * (1 - Math.Abs(h / 60 % 2 - 1));
        var m = v - c;
        var (r, g, b) = (h % 360) switch
        {
            < 60 => (c, x, 0.0), < 120 => (x, c, 0.0), < 180 => (0.0, c, x),
            < 240 => (0.0, x, c), < 300 => (x, 0.0, c), _ => (c, 0.0, x),
        };
        return Color.FromRgb((byte)Math.Round((r + m) * 255), (byte)Math.Round((g + m) * 255), (byte)Math.Round((b + m) * 255));
    }

    public static (double H, double S, double V) ToHsv(Color c)
    {
        double r = c.R / 255.0, g = c.G / 255.0, b = c.B / 255.0;
        var max = Math.Max(r, Math.Max(g, b));
        var min = Math.Min(r, Math.Min(g, b));
        var d = max - min;
        double h = 0;
        if (d > 0)
        {
            if (max == r) h = 60 * ((g - b) / d % 6);
            else if (max == g) h = 60 * ((b - r) / d + 2);
            else h = 60 * ((r - g) / d + 4);
        }
        if (h < 0) h += 360;
        return (h, max == 0 ? 0 : d / max, max);
    }
}
