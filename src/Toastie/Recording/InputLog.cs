using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Windows.Input;
using static Toastie.Native;

namespace Toastie.Recording;

/// <summary>
/// Everything about a recording that isn't pixels: where the pointer was and what it looked like, clicks and
/// shortcuts. The pointer isn't burned into the recording, so Studio can resize it, smooth it, or hide it later.
/// Saved next to the recording as JSON.
/// </summary>
public sealed class RecordingInfo
{
    public int Width { get; set; }
    public int Height { get; set; }
    public int Fps { get; set; }
    public double Scale { get; set; } = 1;
    public double Seconds { get; set; }
    public bool HasSystemAudio { get; set; }
    public bool HasMicrophone { get; set; }
    public string? CameraFile { get; set; }
    /// <summary>Time (s), x, y relative to the recorded area, cursor shape id (-1 hidden).</summary>
    public List<double[]> Cursor { get; set; } = new();
    public Dictionary<int, CursorShape> Shapes { get; set; } = new();
    /// <summary>Time (s), x, y, button (0 left, 1 right, 2 middle).</summary>
    public List<double[]> Clicks { get; set; } = new();
    public List<KeyPress> Keys { get; set; } = new();
    /// <summary>When each frame was recorded (s). The crash-proof file's own times aren't reliable; these are used to put them right.</summary>
    public List<double> Frames { get; set; } = new();

    public void Save(string path) => File.WriteAllText(path, JsonSerializer.Serialize(this));
    public static RecordingInfo Load(string path) => JsonSerializer.Deserialize<RecordingInfo>(File.ReadAllText(path)) ?? new();
}

public sealed record KeyPress(double T, string Keys);

public sealed class CursorShape
{
    public int HotX { get; set; }
    public int HotY { get; set; }
    public int Width { get; set; }
    public int Height { get; set; }
    /// <summary>Premultiplied BGRA pixels, base64.</summary>
    public string Pixels { get; set; } = "";
}

/// <summary>Watches the mouse and keyboard while recording. Only shortcuts and special keys are kept, never typing.</summary>
public sealed class InputLog : IDisposable
{
    private readonly RecordingInfo _info;
    private readonly RECT _area;
    private readonly Func<double> _clock;
    private readonly Dictionary<IntPtr, int> _shapeIds = new();
    private IntPtr _mouseHook, _keyHook;
    private HookProc? _mouseProc, _keyProc;
    private readonly object _lock = new();

    public InputLog(RecordingInfo info, RECT area, Func<double> clock)
    {
        _info = info;
        _area = area;
        _clock = clock;
    }

    /// <summary>Installs the hooks. Must run on a thread with a message loop (the UI thread).</summary>
    public void Start()
    {
        _mouseProc = MouseHook;
        _keyProc = KeyHook;
        var module = GetModuleHandle(null);
        _mouseHook = SetWindowsHookEx(14 /* WH_MOUSE_LL */, _mouseProc, module, 0);
        _keyHook = SetWindowsHookEx(13 /* WH_KEYBOARD_LL */, _keyProc, module, 0);
    }

    public bool Paused { get; set; }

    /// <summary>Saves what's been noted so far, so a recording cut short by a crash still has its pointer and clicks.</summary>
    public void SaveSoFar(string path, double seconds)
    {
        string json;
        lock (_lock) { _info.Seconds = seconds; json = JsonSerializer.Serialize(_info); }
        File.WriteAllText(path + ".tmp", json);
        File.Move(path + ".tmp", path, overwrite: true);
    }

    public void FrameWritten(double t) { lock (_lock) _info.Frames.Add(Math.Round(t, 5)); }

    /// <summary>Called once per frame from the recording thread.</summary>
    public void SampleCursor(double t)
    {
        var ci = new CURSORINFO { cbSize = Marshal.SizeOf<CURSORINFO>() };
        if (!GetCursorInfo(ref ci)) return;
        var id = (ci.flags & 1) == 0 ? -1 : ShapeId(ci.hCursor);
        lock (_lock) _info.Cursor.Add(new[] { Math.Round(t, 4), ci.ptScreenPos.X - _area.Left, ci.ptScreenPos.Y - _area.Top, id });
    }

    private int ShapeId(IntPtr cursor)
    {
        if (_shapeIds.TryGetValue(cursor, out var id)) return id;
        id = _shapeIds.Count;
        _shapeIds[cursor] = id;
        if (Grab(cursor) is { } shape) lock (_lock) _info.Shapes[id] = shape;
        return id;
    }

    /// <summary>
    /// Copies a cursor's picture with its transparency: draw it on black and on white, and the difference
    /// gives the alpha. Works for the old monochrome cursors too.
    /// </summary>
    private static CursorShape? Grab(IntPtr cursor)
    {
        var icon = CopyIcon(cursor);
        if (icon == IntPtr.Zero) return null;
        try
        {
            if (!GetIconInfo(icon, out var ii)) return null;
            if (ii.hbmMask != IntPtr.Zero) DeleteObject(ii.hbmMask);
            if (ii.hbmColor != IntPtr.Zero) DeleteObject(ii.hbmColor);
            const int size = 64;
            var black = Draw(icon, size, 0x000000);
            var white = Draw(icon, size, 0xFFFFFF);
            var px = new byte[size * size * 4];
            for (var i = 0; i < size * size; i++)
            {
                int bb = black[i * 4], bg = black[i * 4 + 1], br = black[i * 4 + 2];
                int wb = white[i * 4], wg = white[i * 4 + 1], wr = white[i * 4 + 2];
                var a = 255 - Math.Max(wr - br, Math.Max(wg - bg, wb - bb));
                a = Math.Clamp(a, 0, 255);
                px[i * 4] = (byte)bb; px[i * 4 + 1] = (byte)bg; px[i * 4 + 2] = (byte)br; px[i * 4 + 3] = (byte)a;
            }
            return new CursorShape { HotX = ii.xHotspot, HotY = ii.yHotspot, Width = size, Height = size, Pixels = Convert.ToBase64String(px) };
        }
        finally { DestroyIcon(icon); }
    }

    private static byte[] Draw(IntPtr icon, int size, int colour)
    {
        var screen = GetDC(IntPtr.Zero);
        var dc = CreateCompatibleDC(screen);
        var bmi = ScreenGrab.Header(size, size);
        var dib = CreateDIBSection(dc, ref bmi, 0, out var bits, IntPtr.Zero, 0);
        var old = SelectObject(dc, dib);
        try
        {
            var fill = new byte[size * size * 4];
            for (var i = 0; i < size * size; i++) { fill[i * 4] = (byte)(colour >> 16); fill[i * 4 + 1] = (byte)(colour >> 8); fill[i * 4 + 2] = (byte)colour; }
            Marshal.Copy(fill, 0, bits, fill.Length);
            DrawIconEx(dc, 0, 0, icon, 0, 0, 0, IntPtr.Zero, 3);
            var result = new byte[size * size * 4];
            Marshal.Copy(bits, result, 0, result.Length);
            return result;
        }
        finally
        {
            SelectObject(dc, old);
            DeleteObject(dib);
            DeleteDC(dc);
            ReleaseDC(IntPtr.Zero, screen);
        }
    }

    private IntPtr MouseHook(int code, IntPtr w, IntPtr l)
    {
        if (code >= 0 && !Paused)
        {
            var msg = w.ToInt32();
            var button = msg switch { 0x0201 => 0, 0x0204 => 1, 0x0207 => 2, _ => -1 }; // down events
            if (button >= 0)
            {
                var data = Marshal.PtrToStructure<MSLLHOOKSTRUCT>(l);
                if (_area.Contains(data.pt.X, data.pt.Y))
                    lock (_lock) _info.Clicks.Add(new[] { Math.Round(_clock(), 4), data.pt.X - _area.Left, data.pt.Y - _area.Top, button });
            }
        }
        return CallNextHookEx(_mouseHook, code, w, l);
    }

    private IntPtr KeyHook(int code, IntPtr w, IntPtr l)
    {
        if (code >= 0 && !Paused && (w.ToInt32() is 0x0100 or 0x0104)) // key down, system key down
        {
            var data = Marshal.PtrToStructure<KBDLLHOOKSTRUCT>(l);
            var key = KeyInterop.KeyFromVirtualKey((int)data.vkCode);
            if (Describe(key) is { } text) lock (_lock) _info.Keys.Add(new KeyPress(Math.Round(_clock(), 4), text));
        }
        return CallNextHookEx(_keyHook, code, w, l);
    }

    [DllImport("user32.dll")] private static extern short GetAsyncKeyState(int vk);
    private static bool Down(int vk) => (GetAsyncKeyState(vk) & 0x8000) != 0;

    /// <summary>"Ctrl+C", "Enter", "Alt+Tab". Plain letters, digits and Shift+letter are typing and aren't shown.</summary>
    private static string? Describe(Key key)
    {
        if (key is Key.LeftCtrl or Key.RightCtrl or Key.LeftAlt or Key.RightAlt or Key.LeftShift or Key.RightShift or Key.LWin or Key.RWin) return null;
        bool ctrl = Down(0x11), alt = Down(0x12), win = Down(0x5B) || Down(0x5C), shift = Down(0x10);
        if (ctrl && alt && Down(0xA5)) return null; // AltGr types characters such as @ and €
        var special = key is Key.Enter or Key.Escape or Key.Tab or Key.Back or Key.Delete or Key.Left or Key.Right or Key.Up or Key.Down
            or Key.Home or Key.End or Key.PageUp or Key.PageDown or Key.Space or Key.Insert or (>= Key.F1 and <= Key.F24);
        if (!ctrl && !alt && !win && !special) return null;
        if (key == Key.Space && !ctrl && !alt && !win) return null; // a space while typing
        var parts = new List<string>();
        if (ctrl) parts.Add("Ctrl");
        if (alt) parts.Add("Alt");
        if (shift) parts.Add("Shift");
        if (win) parts.Add("Win");
        parts.Add(Shortcuts.Display(key.ToString()) switch
        {
            "Back" => "Backspace", "Escape" => "Esc", "Left" => "←", "Right" => "→", "Up" => "↑", "Down" => "↓", var k => k,
        });
        return string.Join("+", parts);
    }

    public void Dispose()
    {
        if (_mouseHook != IntPtr.Zero) UnhookWindowsHookEx(_mouseHook);
        if (_keyHook != IntPtr.Zero) UnhookWindowsHookEx(_keyHook);
        _mouseHook = _keyHook = IntPtr.Zero;
    }
}
