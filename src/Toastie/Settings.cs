using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using System.Windows.Input;
using Microsoft.Win32;

namespace Toastie;

public enum ShortcutAction { CaptureBar, Area, Screen, Window, Text, Record, Scrolling, PreviousArea }

public sealed class Settings
{
    // Shortcuts. They follow the macOS numbering CleanShot users know and stay off Snipping Tool's keys.
    public Dictionary<ShortcutAction, string> Shortcuts { get; set; } = new()
    {
        [ShortcutAction.CaptureBar] = "Ctrl+Shift+D5",
        [ShortcutAction.Area] = "Ctrl+Shift+D4",
        [ShortcutAction.Screen] = "Ctrl+Shift+D3",
        [ShortcutAction.Text] = "Ctrl+Shift+D2",
        [ShortcutAction.Record] = "Ctrl+Shift+D6",
        [ShortcutAction.Window] = "",
        [ShortcutAction.Scrolling] = "",
        [ShortcutAction.PreviousArea] = "",
    };

    /// <summary>The last area captured, in screen pixels: left, top, right, bottom.</summary>
    public int[]? LastArea { get; set; }

    /// <summary>Read the words in screenshots so the history can be searched by them. On this PC only.</summary>
    public bool SearchableText { get; set; } = true;
    /// <summary>Point out emails, card numbers and keys in a new screenshot before it's shared.</summary>
    public bool WarnPrivate { get; set; } = true;

    // After a capture
    public bool CopyToClipboard { get; set; } = true;
    public bool SaveToFolder { get; set; } = true;
    public bool ShowThumbnail { get; set; } = true;
    public bool ThumbnailOnRight { get; set; }
    /// <summary>Seconds before the thumbnail closes by itself. 0 keeps it until you close it.</summary>
    public int ThumbnailSeconds { get; set; }
    public bool OpenEditorStraightAway { get; set; }
    /// <summary>Close a thumbnail once it has been dragged into another app.</summary>
    public bool CloseThumbnailAfterDrag { get; set; } = true;

    // Files
    public string SaveFolder { get; set; } = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyPictures), "Toastie");
    public string ImageFormat { get; set; } = "PNG";
    public int HistoryDays { get; set; } = 30;

    // Selecting
    public bool FreezeScreen { get; set; } = true;
    public bool ShowMagnifier { get; set; } = true;
    /// <summary>Width and height along the edges of the selection, instead of the size label.</summary>
    public bool ShowMeasurements { get; set; }
    public bool IncludeCursor { get; set; }
    public bool PlaySound { get; set; }
    public int TimerSeconds { get; set; }
    public bool HideDesktopIcons { get; set; }
    public bool HideWallpaper { get; set; }
    public string AspectRatio { get; set; } = "Free";

    // Window captures
    /// <summary>"Desktop", "Transparent", "Colour" or "Wallpaper".</summary>
    public string WindowBackground { get; set; } = "Desktop";
    public string WindowBackgroundColour { get; set; } = "#F4F4F4";
    public bool WindowShadow { get; set; }

    // Recording
    public string RecordFormat { get; set; } = "MP4";
    public int FrameRate { get; set; } = 30;
    public string Microphone { get; set; } = "";
    public bool SystemAudio { get; set; } = true;
    public string Camera { get; set; } = "";
    public bool RecordCursor { get; set; } = true;
    public bool ShowClicks { get; set; } = true;
    public bool ShowKeystrokes { get; set; }
    public int RecordCountdown { get; set; } = 3;
    public bool OpenStudioAfterRecording { get; set; }
    public int GifMaxWidth { get; set; } = 960;

    // Cloud
    public string UploadProvider { get; set; } = "";
    public bool CopyLinkAfterUpload { get; set; } = true;
    public Dictionary<string, Dictionary<string, string>> UploadSettings { get; set; } = new();

    // General
    public bool StartWithWindows { get; set; } = !StorePackage.IsStoreBuild;
    public bool CheckForUpdates { get; set; } = true;
    public DateTime LastUpdateCheck { get; set; }
    public bool FirstRunDone { get; set; }

    // Colours: the last few picked, and gradients you made.
    public List<string> RecentColours { get; set; } = new();
    public List<Gradient> CustomGradients { get; set; } = new();

    // Editor: each tool remembers the last style used with it.
    public Dictionary<string, ToolStyle> ToolStyles { get; set; } = new();

    public static string Folder =>
#if DEBUG
        Environment.GetEnvironmentVariable("TOASTIE_DATA") is { Length: > 0 } demo ? Path.Combine(demo, "roaming") :
#endif
        StorePackage.DataFolder(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Toastie"));
    private static string FilePath => Path.Combine(Folder, "settings.json");

    public static Settings Load()
    {
        try
        {
            if (File.Exists(FilePath))
            {
                var s = JsonSerializer.Deserialize<Settings>(File.ReadAllText(FilePath)) ?? new Settings();
                foreach (var a in Enum.GetValues<ShortcutAction>())
                    s.Shortcuts.TryAdd(a, "");
                return s;
            }
        }
        catch
        {
            // Fall back to defaults if the file is damaged.
        }
        return new Settings();
    }

    public void Save()
    {
        Directory.CreateDirectory(Folder);
        var tmp = FilePath + ".tmp";
        File.WriteAllText(tmp, JsonSerializer.Serialize(this, new JsonSerializerOptions { WriteIndented = true }));
        File.Move(tmp, FilePath, overwrite: true);
    }

    public string FolderLabel()
    {
        var pictures = Environment.GetFolderPath(Environment.SpecialFolder.MyPictures);
        return SaveFolder.StartsWith(pictures, StringComparison.OrdinalIgnoreCase)
            ? "Pictures" + SaveFolder[pictures.Length..]
            : SaveFolder;
    }
}

public sealed class ToolStyle
{
    public string Colour { get; set; } = "#E5372B";
    public double Width { get; set; } = 4;
    public double FontSize { get; set; } = 20;
    public int Variant { get; set; }
}

/// <summary>
/// Keyboard shortcuts stored as text like "Ctrl+Shift+D4". The last part is a WPF key name;
/// everything before it is a modifier.
/// </summary>
public static class Shortcuts
{
    public static bool TryParse(string text, out uint modifiers, out uint virtualKey)
    {
        modifiers = 0;
        virtualKey = 0;
        if (string.IsNullOrWhiteSpace(text)) return false;
        var parts = text.Split('+', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (parts.Length == 0) return false;
        foreach (var mod in parts[..^1])
        {
            modifiers |= mod switch
            {
                "Ctrl" => Native.MOD_CONTROL,
                "Alt" => Native.MOD_ALT,
                "Shift" => Native.MOD_SHIFT,
                "Win" => Native.MOD_WIN,
                _ => 0u,
            };
        }
        if (!Enum.TryParse<Key>(parts[^1], out var key) || key == Key.None) return false;
        virtualKey = (uint)KeyInterop.VirtualKeyFromKey(key);
        return virtualKey != 0;
    }

    /// <summary>Turns a key press into a shortcut, or returns null if it isn't usable on its own.</summary>
    public static string? FromKeyPress(ModifierKeys modifiers, Key key)
    {
        if (key is Key.LeftCtrl or Key.RightCtrl or Key.LeftAlt or Key.RightAlt or Key.LeftShift or Key.RightShift
                or Key.LWin or Key.RWin or Key.System or Key.None or Key.Escape)
            return null;

        var standalone = key is >= Key.F1 and <= Key.F24 or Key.Snapshot;
        if (modifiers == ModifierKeys.None && !standalone) return null;
        if (modifiers == ModifierKeys.Shift && !standalone) return null; // Shift+letter would just type a capital

        var parts = new List<string>();
        if (modifiers.HasFlag(ModifierKeys.Control)) parts.Add("Ctrl");
        if (modifiers.HasFlag(ModifierKeys.Alt)) parts.Add("Alt");
        if (modifiers.HasFlag(ModifierKeys.Shift)) parts.Add("Shift");
        if (modifiers.HasFlag(ModifierKeys.Windows)) parts.Add("Win");
        parts.Add(key.ToString());
        return string.Join("+", parts);
    }

    /// <summary>How a shortcut is shown to people: "Ctrl+Shift+4" rather than "Ctrl+Shift+D4".</summary>
    public static string Display(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return "";
        var parts = text.Split('+');
        parts[^1] = parts[^1] switch
        {
            var k when k.Length == 2 && k[0] == 'D' && char.IsDigit(k[1]) => k[1..],
            var k when k.StartsWith("NumPad") => "Num " + k[6..],
            "Snapshot" => "Print Screen",
            "OemTilde" or "Oem3" => "`",
            "OemComma" => ",",
            "OemPeriod" => ".",
            "OemQuestion" or "Oem2" => "/",
            "OemMinus" => "-",
            "OemPlus" => "=",
            "OemSemicolon" or "Oem1" => ";",
            "OemQuotes" or "Oem7" => "'",
            "OemOpenBrackets" or "Oem4" => "[",
            "OemCloseBrackets" or "Oem6" => "]",
            "OemPipe" or "Oem5" => "\\",
            "Return" => "Enter",
            "Next" => "Page Down",
            "Prior" => "Page Up",
            var k => k,
        };
        return string.Join("+", parts);
    }
}

public static class StartupEntry
{
    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";

    public static void Set(bool enabled)
    {
#if STORE
        StorePackage.SetStartupTask(enabled);
#else
        using var key = Registry.CurrentUser.OpenSubKey(RunKey, writable: true);
        if (key is null) return;
        if (enabled && Environment.ProcessPath is { } exe)
            key.SetValue("Toastie", $"\"{exe}\" --background");
        else
            key.DeleteValue("Toastie", throwOnMissingValue: false);
#endif
    }
}
