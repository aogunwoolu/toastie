using System.Collections.Generic;
using System.Drawing;
using Microsoft.Win32;

namespace Toastie;

/// <summary>Loads the tray icons, picking the variant that is readable on the current taskbar colour.</summary>
public static class IconStore
{
    private static readonly Dictionary<string, Icon> Cache = new();

    /// <summary>The toast glyph normally; a stop square while recording, so a click reads as "stop".</summary>
    public static Icon Tray(bool recording)
    {
        var glyph = TaskbarIsLight() ? "black" : "white";
        return Load($"tray-{glyph}-{(recording ? "stop" : "on")}.ico");
    }

    private static Icon Load(string file)
    {
        if (Cache.TryGetValue(file, out var cached)) return cached;
        using var stream = typeof(IconStore).Assembly.GetManifestResourceStream($"Toastie.Assets.{file}")!;
        var icon = new Icon(stream, System.Windows.Forms.SystemInformation.SmallIconSize);
        Cache[file] = icon;
        return icon;
    }

    private static bool TaskbarIsLight()
    {
        using var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
        return key?.GetValue("SystemUsesLightTheme") is int v && v == 1;
    }
}

/// <summary>A hidden window that receives global shortcut presses.</summary>
public sealed class HotkeyWindow : System.IDisposable
{
    private readonly System.Windows.Interop.HwndSource _source;
    public System.IntPtr Handle => _source.Handle;
    public event System.Action<int>? Pressed;

    public HotkeyWindow()
    {
        var p = new System.Windows.Interop.HwndSourceParameters("Toastie shortcuts") { ParentWindow = new System.IntPtr(-3) /* HWND_MESSAGE */, WindowStyle = 0 };
        _source = new System.Windows.Interop.HwndSource(p);
        _source.AddHook((System.IntPtr hwnd, int msg, System.IntPtr w, System.IntPtr l, ref bool handled) =>
        {
            if (msg == Native.WM_HOTKEY) { Pressed?.Invoke(w.ToInt32()); handled = true; }
            return System.IntPtr.Zero;
        });
    }

    public void Dispose() => _source.Dispose();
}
