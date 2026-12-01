using System;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Media.Imaging;

namespace Toastie.Capture;

/// <summary>
/// Puts a captured window on a new background: transparent, a flat colour, or your wallpaper,
/// with an optional shadow. The shadow belongs to the picture you're making, not to Toastie's own windows.
/// </summary>
public static class WindowBackdrop
{
    public static BitmapSource Compose(Pixels window, string background, Color colour, bool shadow, double scale)
    {
        var img = window.ToBitmap();
        var pad = background == "Transparent" ? (shadow ? (int)(40 * scale) : 0) : (int)(64 * scale);
        var w = img.PixelWidth + pad * 2;
        var h = img.PixelHeight + pad * 2;

        var root = new Grid { Width = w, Height = h };
        switch (background)
        {
            case "Colour":
                root.Background = new SolidColorBrush(colour);
                break;
            case "Wallpaper" when Wallpaper() is { } wall:
                root.Background = new ImageBrush(wall) { Stretch = Stretch.UniformToFill };
                break;
            case "Wallpaper":
                root.Background = new SolidColorBrush(colour);
                break;
        }
        var image = new Image { Source = img, Width = img.PixelWidth, Height = img.PixelHeight, Stretch = Stretch.None };
        if (shadow)
            image.Effect = new DropShadowEffect { BlurRadius = 36 * scale, ShadowDepth = 10 * scale, Direction = 270, Opacity = 0.35, Color = Colors.Black };
        root.Children.Add(image);
        root.Measure(new Size(w, h));
        root.Arrange(new Rect(0, 0, w, h));
        root.UpdateLayout();
        return Pixels.Render(root, w, h);
    }

    private static BitmapSource? Wallpaper()
    {
        try
        {
            var path = Native.WallpaperPath();
            if (path is null || !File.Exists(path)) return null;
            var bmp = new BitmapImage();
            bmp.BeginInit();
            bmp.CacheOption = BitmapCacheOption.OnLoad;
            bmp.DecodePixelWidth = 2560;
            bmp.UriSource = new Uri(path);
            bmp.EndInit();
            bmp.Freeze();
            return bmp;
        }
        catch { return null; }
    }
}
