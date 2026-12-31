using System.Windows;
using System.Windows.Media;
using Microsoft.Win32;

namespace Toastie;

/// <summary>Monochrome colours for light and dark mode. Same values as Brisket.</summary>
public static class Palette
{
    /// <summary>Black at 45%, over everything outside the selection while capturing. Same in both modes.</summary>
    public static readonly Color Scrim = Color.FromArgb(115, 0, 0, 0);
    public static readonly Color EdgeLight = Colors.White;
    public static readonly Color EdgeDark = Color.FromArgb(153, 0, 0, 0);
    public static readonly Color Record = Color.FromRgb(0xE5, 0x37, 0x2B);

    /// <summary>Annotation colours. Content only: they never colour a button, border or tab.</summary>
    public static readonly (string Name, Color Color)[] Annotation =
    {
        ("Red", Color.FromRgb(0xE5, 0x37, 0x2B)),
        ("Orange", Color.FromRgb(0xE8, 0x71, 0x0A)),
        ("Yellow", Color.FromRgb(0xF5, 0xC4, 0x00)),
        ("Green", Color.FromRgb(0x1E, 0x8E, 0x3E)),
        ("Blue", Color.FromRgb(0x1A, 0x73, 0xE8)),
        ("Black", Color.FromRgb(0x11, 0x11, 0x11)),
        ("White", Color.FromRgb(0xFF, 0xFF, 0xFF)),
    };

    /// <summary>Brisket's pinboard colours, used as flat background presets in the editor and Studio.</summary>
    public static readonly (string Name, Color Color)[] Backgrounds =
    {
        ("Paper", Color.FromRgb(0xF4, 0xF4, 0xF4)),
        ("Ink", Color.FromRgb(0x11, 0x11, 0x11)),
        ("Grey", Color.FromRgb(0x8A, 0x8A, 0x8A)),
        ("Brick", Color.FromRgb(0xC0, 0x56, 0x3F)),
        ("Mustard", Color.FromRgb(0xC9, 0x93, 0x3A)),
        ("Sage", Color.FromRgb(0x5E, 0x8F, 0x5A)),
        ("Slate blue", Color.FromRgb(0x4C, 0x7B, 0xA8)),
        ("Plum", Color.FromRgb(0x8A, 0x64, 0xA8)),
    };

    public static bool IsDark()
    {
#if DEBUG
        // Development aid: TOASTIE_PREVIEW_THEME=light|dark overrides the system setting in Debug builds.
        var preview = System.Environment.GetEnvironmentVariable("TOASTIE_PREVIEW_THEME");
        if (preview is "light") return false;
        if (preview is "dark") return true;
#endif
        using var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
        return key?.GetValue("AppsUseLightTheme") is int v && v == 0;
    }

    public static void Apply(ResourceDictionary resources)
    {
        var dark = IsDark();
        // Keep the built-in Windows 11 controls (drop-downs, menus) on the same light/dark mode as the palette.
        Application.Current.ThemeMode = dark ? ThemeMode.Dark : ThemeMode.Light;

        if (SystemParameters.HighContrast)
        {
            // High contrast: hand every token to the system colours the person picked.
            resources["Paper"] = SystemColors.WindowBrush;
            resources["Surface"] = SystemColors.WindowBrush;
            resources["Ink"] = SystemColors.WindowTextBrush;
            resources["Ink2"] = SystemColors.WindowTextBrush;
            // Not GrayText: that means "disabled", and these are times, shortcuts and borders people need to see.
            resources["Ink3"] = SystemColors.WindowTextBrush;
            resources["Line"] = SystemColors.WindowTextBrush;
            resources["Hover"] = SystemColors.WindowBrush;
            resources["Selected"] = SystemColors.HighlightBrush;
            resources["Checker"] = CheckerBrush();
            return;
        }

        Set(resources, "Paper",   dark ? "#121212" : "#F4F4F4");
        Set(resources, "Surface", dark ? "#1A1A1A" : "#FFFFFF");
        Set(resources, "Line",    dark ? "#2C2C2C" : "#E2E2E2");
        resources["Hover"] = resources["Line"];
        Set(resources, "Ink",     dark ? "#F2F2F2" : "#111111");
        Set(resources, "Ink2",    dark ? "#A6A6A6" : "#5E5E5E");
        Set(resources, "Ink3",    dark ? "#8E8E8E" : "#6E6E6E");
        resources["Selected"] = resources["Ink"];
        resources["Checker"] = CheckerBrush();
    }

    /// <summary>Looks up a palette brush for code that draws by hand.</summary>
    public static Brush Brush(string key) => Application.Current.TryFindResource(key) as Brush ?? Brushes.Gray;

    public static Color ColorOf(string key) => Brush(key) is SolidColorBrush b ? b.Color : Colors.Gray;

    private static void Set(ResourceDictionary r, string key, string hex)
    {
        var brush = new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex));
        brush.Freeze();
        r[key] = brush;
    }

    /// <summary>The usual grey checkerboard, for "transparent".</summary>
    private static Brush CheckerBrush()
    {
        var group = new DrawingGroup();
        group.Children.Add(new GeometryDrawing(Brushes.White, null, new RectangleGeometry(new Rect(0, 0, 10, 10))));
        var squares = new GeometryGroup();
        squares.Children.Add(new RectangleGeometry(new Rect(0, 0, 5, 5)));
        squares.Children.Add(new RectangleGeometry(new Rect(5, 5, 5, 5)));
        group.Children.Add(new GeometryDrawing(new SolidColorBrush(Color.FromRgb(0xC4, 0xC4, 0xC4)), null, squares));
        var brush = new DrawingBrush(group)
        {
            TileMode = TileMode.Tile, Stretch = Stretch.None,
            Viewport = new Rect(0, 0, 10, 10), ViewportUnits = BrushMappingMode.Absolute,
            Viewbox = new Rect(0, 0, 10, 10), ViewboxUnits = BrushMappingMode.Absolute,
        };
        brush.Freeze();
        return brush;
    }
}
