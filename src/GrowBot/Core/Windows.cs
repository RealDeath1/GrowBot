using System.Runtime.InteropServices;
using System.Text.RegularExpressions;

namespace GrowBot.Core;

/// <summary>Sleeping to the millisecond. Plain sleeps on Windows can run 15 ms late, which would bend a recorded route.</summary>
public static partial class Precise
{
    [ThreadStatic] static nint _timer;

    public static void Sleep(double seconds)
    {
        if (seconds <= 0) return;
        if (!OperatingSystem.IsWindows() || !TimerSleep(seconds)) Thread.Sleep(TimeSpan.FromSeconds(seconds));
    }

    static bool TimerSleep(double seconds)
    {
        const uint highResolution = 0x2, allAccess = 0x1F0003;
        if (_timer == 0) _timer = CreateWaitableTimerExW(0, 0, highResolution, allAccess);
        if (_timer == 0) return false;
        var due = -(long)(seconds * 1e7);
        return SetWaitableTimer(_timer, ref due, 0, 0, 0, 0) != 0 && WaitForSingleObject(_timer, uint.MaxValue) == 0;
    }

    [LibraryImport("kernel32.dll")] private static partial nint CreateWaitableTimerExW(nint attributes, nint name, uint flags, uint access);
    [LibraryImport("kernel32.dll")] private static partial int SetWaitableTimer(nint timer, ref long due, int period, nint routine, nint arg, int resume);
    [LibraryImport("kernel32.dll")] private static partial uint WaitForSingleObject(nint handle, uint ms);
}

/// <summary>The Windows calls GrowBot uses: keyboard state, the window in front, a picture of the screen, and sending input.</summary>
internal static partial class Win32
{
    [StructLayout(LayoutKind.Sequential)] public struct Point { public int X, Y; }
    [StructLayout(LayoutKind.Sequential)] public struct Rect { public int Left, Top, Right, Bottom; }
    [StructLayout(LayoutKind.Sequential)] public struct MouseInput { public int Dx, Dy; public uint Data, Flags, Time; public nuint Extra; }
    [StructLayout(LayoutKind.Sequential)] public struct KeyInput { public ushort Vk, Scan; public uint Flags, Time; public nuint Extra; }

    [StructLayout(LayoutKind.Explicit)]
    public struct Input
    {
        [FieldOffset(0)] public uint Type;
        [FieldOffset(8)] public MouseInput Mouse;
        [FieldOffset(8)] public KeyInput Key;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct BitmapInfo
    {
        public uint Size; public int Width, Height; public ushort Planes, Bits; public uint Compression, ImageSize;
        public int PpmX, PpmY; public uint Used, Important, Colours;
    }

    [LibraryImport("user32.dll")] public static partial uint SendInput(uint count, in Input input, int size);
    [LibraryImport("user32.dll")] public static partial nint GetForegroundWindow();
    [LibraryImport("user32.dll", StringMarshalling = StringMarshalling.Utf16)] public static partial int GetWindowTextW(nint window, [Out] char[] text, int max);
    [LibraryImport("user32.dll")] public static partial short GetAsyncKeyState(int vk);
    [LibraryImport("user32.dll")] public static partial short VkKeyScanW(ushort ch);
    [LibraryImport("user32.dll")] public static partial uint MapVirtualKeyW(uint code, uint type);
    [LibraryImport("user32.dll", StringMarshalling = StringMarshalling.Utf16)] public static partial int GetKeyNameTextW(int lparam, [Out] char[] text, int max);
    [LibraryImport("user32.dll")] public static partial int GetClientRect(nint window, out Rect rect);
    [LibraryImport("user32.dll")] public static partial int ClientToScreen(nint window, ref Point point);
    [LibraryImport("user32.dll")] public static partial int GetCursorPos(out Point point);
    [LibraryImport("user32.dll")] public static partial int GetSystemMetrics(int index);
    [LibraryImport("user32.dll")] public static partial nint GetDC(nint window);
    [LibraryImport("user32.dll")] public static partial int ReleaseDC(nint window, nint dc);
    [LibraryImport("user32.dll")] public static partial nint GetWindowLongPtrW(nint window, int index);
    [LibraryImport("user32.dll")] public static partial nint SetWindowLongPtrW(nint window, int index, nint value);
    [LibraryImport("user32.dll")] public static partial int SetLayeredWindowAttributes(nint window, uint key, byte alpha, uint flags);
    [LibraryImport("user32.dll")] public static partial int SetForegroundWindow(nint window);
    [LibraryImport("user32.dll", StringMarshalling = StringMarshalling.Utf16)] public static partial nint FindWindowW(string? cls, string? title);
    [LibraryImport("user32.dll")] public static partial int ShowWindow(nint window, int how);
    [LibraryImport("gdi32.dll")] public static partial nint CreateCompatibleDC(nint dc);
    [LibraryImport("gdi32.dll")] public static partial nint CreateDIBSection(nint dc, in BitmapInfo info, uint usage, out nint bits, nint section, uint offset);
    [LibraryImport("gdi32.dll")] public static partial nint SelectObject(nint dc, nint obj);
    [LibraryImport("gdi32.dll")] public static partial int BitBlt(nint to, int x, int y, int w, int h, nint from, int fx, int fy, uint op);
    [LibraryImport("gdi32.dll")] public static partial int DeleteObject(nint obj);
    [LibraryImport("gdi32.dll")] public static partial int DeleteDC(nint dc);
    [LibraryImport("shell32.dll")] public static partial int IsUserAnAdmin();
    [LibraryImport("kernel32.dll")] public static partial nint GetCurrentProcess();
    [LibraryImport("kernel32.dll")] public static partial int SetProcessInformation(nint process, int kind, in PowerThrottling info, int size);
    [LibraryImport("user32.dll", StringMarshalling = StringMarshalling.Utf16)] public static partial int MessageBoxW(nint owner, string text, string title, uint type);

    [StructLayout(LayoutKind.Sequential)] public struct PowerThrottling { public uint Version, ControlMask, StateMask; }

    /// <summary>Asks Windows not to slow GrowBot down or blur its timers while the game covers its window.</summary>
    public static void StayAwake()
    {
        const int powerThrottling = 4;
        const uint executionSpeed = 1, ignoreTimerResolution = 4;
        foreach (var what in (uint[])[executionSpeed, ignoreTimerResolution]) // the second is only known to Windows 11
            SetProcessInformation(GetCurrentProcess(), powerThrottling, new PowerThrottling { Version = 1, ControlMask = what }, 12);
    }
}

/// <summary>GrowBot on Windows.</summary>
public sealed class WindowsMachine : IMachine
{
    public bool CanPlay => true;
    public bool IsAdmin => Win32.IsUserAnAdmin() != 0;

    public bool KeyDown(string key) => IsDown(Keys.Vk(key));
    internal static bool IsDown(int vk) => (Win32.GetAsyncKeyState(vk) & 0x8000) != 0;

    public string FrontTitle()
    {
        var buffer = new char[256];
        var window = Win32.GetForegroundWindow();
        return window == 0 ? "" : new string(buffer, 0, Win32.GetWindowTextW(window, buffer, buffer.Length));
    }

    public Area? FrontArea()
    {
        var window = Win32.GetForegroundWindow();
        var corner = default(Win32.Point);
        if (window == 0 || Win32.GetClientRect(window, out var r) == 0 || Win32.ClientToScreen(window, ref corner) == 0) return null;
        var area = new Area(corner.X, corner.Y, r.Right - r.Left, r.Bottom - r.Top);
        return area is { W: >= 200, H: >= 200 } ? area : null; // anything smaller is minimised or a loading box
    }

    public unsafe Picture? Grab(Area a)
    {
        if (a.W <= 0 || a.H <= 0) return null;
        const uint copy = 0x00CC0020, withLayered = 0x40000000;
        var screen = Win32.GetDC(0);
        var dc = Win32.CreateCompatibleDC(screen);
        var info = new Win32.BitmapInfo { Size = 40, Width = a.W, Height = -a.H, Planes = 1, Bits = 32 };
        var bitmap = Win32.CreateDIBSection(dc, info, 0, out var bits, 0, 0);
        try
        {
            if (bitmap == 0) return null;
            var old = Win32.SelectObject(dc, bitmap);
            var ok = Win32.BitBlt(dc, 0, 0, a.W, a.H, screen, a.X, a.Y, copy | withLayered) != 0;
            var picture = ok ? Picture.FromPixels(new ReadOnlySpan<byte>((void*)bits, a.W * a.H * 4), a.W, a.H, blueFirst: true) : null;
            Win32.SelectObject(dc, old);
            if (!ok) Log.Write("screen: Windows didn't give a picture of the screen");
            return picture;
        }
        finally
        {
            if (bitmap != 0) Win32.DeleteObject(bitmap);
            Win32.DeleteDC(dc);
            Win32.ReleaseDC(0, screen);
        }
    }

    public ReadText? Read(Picture picture) => TextReader.Read(picture);
    public IInput LiveInput(Settings settings) => new LiveInput(settings);
    public IDisposable? HoldMouse(Func<MouseHold> want) => new MouseGuard(want);
}

/// <summary>Key names and codes.</summary>
internal static partial class Keys
{
    static readonly Dictionary<string, (int Vk, ushort Scan)> Named = new()
    {
        ["space"] = (0x20, 0x39), ["ctrl"] = (0x11, 0x1D), ["esc"] = (0x1B, 0x01), ["shift"] = (0x10, 0x2A), ["alt"] = (0x12, 0x38),
        ["f6"] = (0x75, 0x40), ["f7"] = (0x76, 0x41), ["f8"] = (0x77, 0x42),
    };

    public static int Vk(string key) => Named.TryGetValue(key, out var k) ? k.Vk : Win32.VkKeyScanW(key[0]) & 0xFF;

    /// <summary>Hardware scan codes are what games listen to.</summary>
    public static ushort Scan(string key) => Named.TryGetValue(key, out var k) ? k.Scan : (ushort)Win32.MapVirtualKeyW((uint)Vk(key), 0);

    static string? MouseName(int vk) => vk switch
    {
        0x02 => "Right mouse button", 0x04 => "Middle mouse button", 0x05 => "Back mouse button", 0x06 => "Forward mouse button", _ => null,
    };

    /// <summary>A readable name, like "Keyboard: Caps Lock (vk 20)".</summary>
    public static string Label(int vk)
    {
        if (MouseName(vk) is { } mouse) return mouse;
        var extended = vk is >= 0x21 and <= 0x28 or 0x2D or 0x2E or 0xA3 or 0xA5;
        var buffer = new char[64];
        var n = Win32.GetKeyNameTextW((int)(Win32.MapVirtualKeyW((uint)vk, 0) << 16) | (extended ? 1 << 24 : 0), buffer, buffer.Length);
        return $"Keyboard: {(n > 0 ? new string(buffer, 0, n) : "key")} (vk {vk})";
    }

    /// <summary>The code inside a label made by <see cref="Label"/>.</summary>
    public static int? FromLabel(string label) => VkInLabel().Match(label) is { Success: true } m ? int.Parse(m.Groups[1].Value) : null;

    /// <summary>Every key and mouse button that's down now, without left click and the either-side Shift, Ctrl and Alt codes.</summary>
    public static HashSet<int> AllDown() =>
        [.. Enumerable.Range(2, 0xFD).Where(vk => vk is not (0x10 or 0x11 or 0x12) && WindowsMachine.IsDown(vk))];

    /// <summary>Whether a move-items setting is one GrowBot can press.</summary>
    public static bool ValidMoveKey(string s) =>
        MoveKeys.Choices.Contains(s) || FromLabel(s) is not null || s.ToLowerInvariant() is "shift" or "ctrl" or "alt" or "space"
        || (s.Length == 1 && !char.IsControl(s[0]) && s != " ");

    [GeneratedRegex(@"\(vk (\d+)\)")] private static partial Regex VkInLabel();
}

/// <summary>Real key presses and mouse moves, sent with SendInput like any keyboard or mouse program.</summary>
internal sealed class LiveInput(Settings settings) : IInput
{
    const uint KeyUp = 0x2, ScanCode = 0x8;
    const uint Relative = 0x1, LeftDown = 0x2, LeftUp = 0x4, Absolute = 0x8000, WholeDesktop = 0x4000;

    readonly HashSet<string> _held = [];
    readonly object _gate = new();

    public bool Live => true;

    static bool Send(Win32.Input input) => Win32.SendInput(1, input, Marshal.SizeOf<Win32.Input>()) == 1;
    static bool Key(ushort scan, bool up) =>
        Send(new Win32.Input { Type = 1, Key = new Win32.KeyInput { Scan = scan, Flags = ScanCode | (up ? KeyUp : 0) } });
    static void Mouse(uint flags, int dx = 0, int dy = 0, uint data = 0) =>
        Send(new Win32.Input { Type = 0, Mouse = new Win32.MouseInput { Dx = dx, Dy = dy, Data = data, Flags = flags, Extra = MouseGuard.Tag } });

    /// <summary>One relative move, exactly this far.</summary>
    internal static void Move(int dx, int dy) => Mouse(Relative, dx, dy);

    static void Press(string key, bool up)
    {
        var ok = Key(Keys.Scan(key), up);
        Log.Write($"send {key} {(up ? "up" : "down")}{(ok ? "" : " FAILED (is Rob Run running as admin?)")}");
    }

    public void Down(string key)
    {
        lock (_gate) { _held.Add(key); Press(key, up: false); }
    }

    public void Up(string key)
    {
        lock (_gate) { _held.Remove(key); Press(key, up: true); }
    }

    public void ReleaseAll()
    {
        lock (_gate)
        {
            foreach (var k in _held) Press(k, up: true);
            _held.Clear();
        }
    }

    public void Suspend()
    {
        lock (_gate) foreach (var k in _held) Press(k, up: true);
    }

    public void Resume()
    {
        lock (_gate) foreach (var k in _held) Press(k, up: false);
    }

    static double Between(double a, double b) => a + Random.Shared.NextDouble() * (b - a);

    /// <summary>Turns the camera in small steps, not one jump.</summary>
    public void Look(int dx, int dy)
    {
        var steps = Math.Max(1, Math.Max(Math.Abs(dx), Math.Abs(dy)) / 12);
        int doneX = 0, doneY = 0;
        for (var i = 1; i <= steps; i++)
        {
            int x = (int)Math.Round((double)dx * i / steps), y = (int)Math.Round((double)dy * i / steps);
            Move(x - doneX, y - doneY);
            (doneX, doneY) = (x, y);
            Precise.Sleep(0.008);
        }
    }

    /// <summary>Glides the cursor to a spot on screen.</summary>
    public void MoveTo(int x, int y)
    {
        int left = Win32.GetSystemMetrics(76), top = Win32.GetSystemMetrics(77);
        int w = Math.Max(2, Win32.GetSystemMetrics(78)), h = Math.Max(2, Win32.GetSystemMetrics(79));
        Win32.GetCursorPos(out var from);
        var steps = Random.Shared.Next(6, 12);
        for (var i = 1; i <= steps; i++)
        {
            var f = (double)i / steps;
            f = f * f * (3 - 2 * f);
            double px = from.X + (x - from.X) * f, py = from.Y + (y - from.Y) * f;
            Mouse(Relative | Absolute | WholeDesktop, (int)Math.Round((px - left) * 65535 / (w - 1)), (int)Math.Round((py - top) * 65535 / (h - 1)));
            Precise.Sleep(Between(0.006, 0.014));
        }
    }

    public void Click(int x, int y)
    {
        MoveTo(x, y);
        Precise.Sleep(Between(0.04, 0.1));
        Mouse(LeftDown);
        Precise.Sleep(Between(0.05, 0.11));
        Mouse(LeftUp);
        Log.Write($"click {x} {y}");
    }

    /// <summary>Holds the "move items" button from Settings. While it's held, the game moves the stacks under the cursor.</summary>
    public void MoveItemButton(bool down)
    {
        var choice = settings.MoveKey;
        (uint Down, uint Up, uint Data)? mouse = choice switch
        {
            "Right mouse button" => (0x8, 0x10, 0), "Middle mouse button" => (0x20, 0x40, 0),
            "Back mouse button" => (0x80, 0x100, 1), "Forward mouse button" => (0x80, 0x100, 2), _ => null,
        };
        if (mouse is { } m) Mouse(down ? m.Down : m.Up, data: m.Data);
        else if (Keys.FromLabel(choice) is { } vk) Key((ushort)Win32.MapVirtualKeyW((uint)vk, 0), !down);
        else if (down) Down(choice.Trim().ToLowerInvariant());
        else Up(choice.Trim().ToLowerInvariant());
        Log.Write($"move key '{choice}' {(down ? "down" : "up")}");
    }
}
