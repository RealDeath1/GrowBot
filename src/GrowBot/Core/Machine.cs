namespace GrowBot.Core;

/// <summary>A window's inner area on screen, in real pixels.</summary>
public readonly record struct Area(int X, int Y, int W, int H);

/// <summary>A word the text reader found, and where.</summary>
public readonly record struct Word(string Text, double X, double Y, double W, double H);

public sealed record ReadText(string Text, IReadOnlyList<Word> Words);

/// <summary>
/// Everything GrowBot can see of the PC: the keyboard, which window is in front, and the picture on the screen.
/// It has no way to look into the game's files or memory.
/// </summary>
public interface IMachine
{
    bool CanPlay { get; }
    bool IsAdmin { get; }
    bool KeyDown(string key);
    string FrontTitle();
    Area? FrontArea();
    Picture? Grab(Area area);
    ReadText? Read(Picture picture);
    IInput LiveInput(Settings settings);
    /// <summary>Keeps your real mouse from getting in the way, for as long as the answer says so. Dispose gives it back for good.</summary>
    IDisposable? HoldMouse(Func<MouseHold> want);
}

/// <summary>The keys and mouse moves GrowBot sends.</summary>
public interface IInput
{
    bool Live { get; }
    void Down(string key);
    void Up(string key);
    void ReleaseAll();
    /// <summary>Lets go of everything but remembers it, for <see cref="Resume"/>.</summary>
    void Suspend();
    void Resume();
    void Look(int dx, int dy);
    void MoveTo(int x, int y);
    void Click(int x, int y);
    void MoveItemButton(bool down);
}

/// <summary>Test mode: everything runs, but nothing is sent.</summary>
public sealed class DryInput : IInput
{
    public bool Live => false;
    public void Down(string key) { }
    public void Up(string key) { }
    public void ReleaseAll() { }
    public void Suspend() { }
    public void Resume() { }
    public void Look(int dx, int dy) { }
    public void MoveTo(int x, int y) { }
    public void Click(int x, int y) { }
    public void MoveItemButton(bool down) { }
}

/// <summary>Any system that isn't Windows: only test mode works.</summary>
public sealed class NoMachine : IMachine
{
    public bool CanPlay => false;
    public bool IsAdmin => false;
    public bool KeyDown(string key) => false;
    public string FrontTitle() => "";
    public Area? FrontArea() => null;
    public Picture? Grab(Area area) => null;
    public ReadText? Read(Picture picture) => null;
    public IInput LiveInput(Settings settings) => new DryInput();
    public IDisposable? HoldMouse(Func<MouseHold> want) => null;
}

public static class MachineExtensions
{
    public static bool GameInFront(this IMachine m, Settings s) =>
        s.GameTitle.Trim() is { Length: > 0 } want && m.FrontTitle().Contains(want, StringComparison.OrdinalIgnoreCase);

    public static Area? GameArea(this IMachine m, Settings s) => m.GameInFront(s) ? m.FrontArea() : null;
}
