using System.Runtime.InteropServices;

namespace GrowBot.Core;

/// <summary>What happens to your real mouse right now.</summary>
public enum MouseHold
{
    /// <summary>It's yours.</summary>
    Free,
    /// <summary>The camera has to stay where it is.</summary>
    Camera,
    /// <summary>GrowBot is moving bags with the cursor.</summary>
    Cursor,
}

/// <summary>
/// Keeps a bumped mouse from turning the camera while GrowBot plays. Rob Run listens to the mouse directly (raw input), which
/// Windows doesn't let a program block. So GrowBot listens the same way and answers every move with the exact opposite one.
/// A mouse hook also keeps the cursor and clicks away from ordinary windows, such as the safe screen.
/// It asks many times a second whether it should still hold on, and Windows drops all of it if GrowBot closes or crashes.
/// </summary>
internal sealed unsafe partial class MouseGuard : IDisposable
{
    /// <summary>Marks GrowBot's own mouse input, so it's never blocked or undone.</summary>
    public const nuint Tag = 0x47524F57;

    const uint AskEveryMs = 25;
    const uint WmInput = 0xFF, InputSink = 0x100, Remove = 0x10, MouseData = 0x10000003;

    [ThreadStatic] static MouseGuard? _here;

    readonly Func<MouseHold> _want;
    readonly Thread _thread;
    volatile bool _stop;
    MouseHold _hold;
    nint _window, _hook;
    int _dx, _dy;

    /// <summary>Every move that was undone, added up.</summary>
    public (int X, int Y) Undone { get; private set; }
    public int Moves { get; private set; }
    public int Blocked { get; private set; }

    public MouseGuard(Func<MouseHold> want)
    {
        _want = want;
        _thread = new Thread(Run) { IsBackground = true, Name = "mouse lock", Priority = ThreadPriority.Highest };
        _thread.Start();
    }

    public void Dispose()
    {
        _stop = true;
        _thread.Join(1000);
    }

    void Run()
    {
        _here = this;
        try
        {
            _window = CreateWindowExW(0, "STATIC", null, 0, 0, 0, 0, 0, -3, 0, 0, 0); // -3: a window only for messages
            var next = 0.0;
            while (!_stop)
            {
                if (Clock.Mono >= next)
                {
                    Hold(_want());
                    next = Clock.Mono + AskEveryMs / 1000.0;
                }
                MsgWaitForMultipleObjectsEx(0, 0, AskEveryMs, 0x04FF, 0x4);
                while (PeekMessageW(out var m, 0, 0, 0, 1) != 0)
                {
                    if (m.Id == WmInput) Heard(m.LParam);
                    DispatchMessageW(m);
                }
                Undo();
            }
        }
        catch (Exception e) { Log.Error("mouse lock", e); }
        finally
        {
            Hold(MouseHold.Free);
            if (_window != 0) DestroyWindow(_window);
            _here = null;
        }
    }

    void Hold(MouseHold hold)
    {
        if (hold == _hold) return;
        if (_hold == MouseHold.Free) TurnOn();
        _hold = hold;
        if (hold == MouseHold.Free) TurnOff();
    }

    void TurnOn()
    {
        (Undone, Moves, Blocked, _dx, _dy) = ((0, 0), 0, 0, 0, 0);
        var listening = Listen(InputSink, _window);
        _hook = SetWindowsHookExW(14, &OnMouse, GetModuleHandleW(0), 0);
        Log.Write($"mouse lock: on{(listening ? "" : ", but can't hear the mouse")}{(_hook != 0 ? "" : ", but can't block the cursor")}");
    }

    void TurnOff()
    {
        if (_hook != 0) UnhookWindowsHookEx(_hook);
        _hook = 0;
        Listen(Remove, 0);
        Log.Write($"mouse lock: off, {Moves} moves undone, {Blocked} events kept from the cursor");
    }

    static bool Listen(uint flags, nint window) =>
        RegisterRawInputDevices(new RawDevice { Page = 1, Usage = 2, Flags = flags, Window = window }, 1, (uint)sizeof(RawDevice)) != 0;

    /// <summary>A raw mouse move, as the game gets it too.</summary>
    void Heard(nint handle)
    {
        RawMouse raw;
        var size = (uint)sizeof(RawMouse);
        if (GetRawInputData(handle, MouseData, &raw, ref size, 24) is 0 or uint.MaxValue) return;
        const ushort absolute = 1; // tablets and remote desktops send places instead of moves
        if (_hold != MouseHold.Camera || raw.Type != 0 || raw.Extra == (uint)Tag || (raw.Flags & absolute) != 0) return;
        _dx += raw.X;
        _dy += raw.Y;
    }

    void Undo()
    {
        if (_dx == 0 && _dy == 0) return;
        if (_hold == MouseHold.Camera)
        {
            LiveInput.Move(-_dx, -_dy);
            Undone = (Undone.X + _dx, Undone.Y + _dy);
            Moves++;
        }
        (_dx, _dy) = (0, 0);
    }

    [UnmanagedCallersOnly]
    static nint OnMouse(int code, nint wParam, HookData* data)
    {
        if (code < 0 || _here is not { _hold: not MouseHold.Free } guard || data->Extra == Tag) return CallNextHookEx(0, code, wParam, (nint)data);
        guard.Blocked++;
        return 1;
    }

    [StructLayout(LayoutKind.Sequential)] struct HookData { public int X, Y; public uint Data, Flags, Time; public nuint Extra; }
    [StructLayout(LayoutKind.Sequential)] struct RawDevice { public ushort Page, Usage; public uint Flags; public nint Window; }
    [StructLayout(LayoutKind.Sequential)] struct Message { public nint Window; public uint Id; public nint WParam, LParam; public uint Time; public int X, Y; public uint Private; }

    /// <summary>RAWINPUT for a mouse: a 24 byte header, then the move.</summary>
    [StructLayout(LayoutKind.Explicit, Size = 48)]
    struct RawMouse
    {
        [FieldOffset(0)] public uint Type;
        [FieldOffset(24)] public ushort Flags;
        [FieldOffset(36)] public int X;
        [FieldOffset(40)] public int Y;
        [FieldOffset(44)] public uint Extra;
    }

    [LibraryImport("user32.dll", StringMarshalling = StringMarshalling.Utf16)]
    private static partial nint CreateWindowExW(uint ex, string cls, string? title, uint style, int x, int y, int w, int h, nint parent, nint menu, nint module, nint arg);
    [LibraryImport("user32.dll")] private static partial int DestroyWindow(nint window);
    [LibraryImport("user32.dll")] private static partial int RegisterRawInputDevices(in RawDevice device, uint count, uint size);
    [LibraryImport("user32.dll")] private static partial uint GetRawInputData(nint handle, uint what, void* data, ref uint size, uint header);
    [LibraryImport("user32.dll")] private static partial nint SetWindowsHookExW(int kind, delegate* unmanaged<int, nint, HookData*, nint> hook, nint module, uint thread);
    [LibraryImport("user32.dll")] private static partial int UnhookWindowsHookEx(nint hook);
    [LibraryImport("user32.dll")] private static partial nint CallNextHookEx(nint hook, int code, nint wParam, nint lParam);
    [LibraryImport("user32.dll")] private static partial uint MsgWaitForMultipleObjectsEx(uint count, nint handles, uint ms, uint wake, uint flags);
    [LibraryImport("user32.dll")] private static partial int PeekMessageW(out Message m, nint window, uint from, uint to, uint remove);
    [LibraryImport("user32.dll")] private static partial nint DispatchMessageW(in Message m);
    [LibraryImport("kernel32.dll")] private static partial nint GetModuleHandleW(nint name);
}
