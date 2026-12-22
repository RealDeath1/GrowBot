#if WINDOWS
using GrowBot.Core;
using SkiaSharp;

namespace GrowBot.Tests;

/// <summary>The parts that talk to Windows itself. Needs a desktop, like GitHub's Windows machines have.</summary>
public class WindowsTests
{
    readonly WindowsMachine _pc = new();

    [Theory]
    [InlineData("w")]
    [InlineData("e")]
    [InlineData("space")]
    [InlineData("ctrl")]
    [InlineData("f6")]
    public void Keys_go_down_and_up(string key)
    {
        var input = _pc.LiveInput(new Settings());
        input.Down(key);
        Thread.Sleep(50);
        Assert.True(_pc.KeyDown(key));
        input.Suspend();
        Thread.Sleep(50);
        Assert.False(_pc.KeyDown(key));
        input.Resume();
        Thread.Sleep(50);
        Assert.True(_pc.KeyDown(key));
        input.ReleaseAll();
        Thread.Sleep(50);
        Assert.False(_pc.KeyDown(key));
    }

    [Theory]
    [InlineData("Forward mouse button", 0x06)]
    [InlineData("Keyboard: X (vk 88)", 0x58)]
    [InlineData("shift", 0x10)]
    public void The_move_items_button_is_held(string choice, int vk)
    {
        var input = _pc.LiveInput(new Settings { MoveKey = choice });
        input.MoveItemButton(true);
        Thread.Sleep(50);
        Assert.True(WindowsMachine.IsDown(vk));
        input.MoveItemButton(false);
        Thread.Sleep(50);
        Assert.False(WindowsMachine.IsDown(vk));
    }

    [Fact]
    public void The_mouse_lands_where_it_should()
    {
        _pc.LiveInput(new Settings()).MoveTo(321, 234);
        Thread.Sleep(50);
        Win32.GetCursorPos(out var at);
        Assert.InRange(at.X, 320, 322);
        Assert.InRange(at.Y, 233, 235);
    }

    /// <summary>Moves like another program or a real mouse would: without GrowBot's mark.</summary>
    static void Bump(int dx, int dy)
    {
        Win32.SendInput(1, new Win32.Input { Mouse = new Win32.MouseInput { Dx = dx, Dy = dy, Flags = 1 } }, 40);
        Thread.Sleep(15);
    }

    static (int X, int Y) Cursor()
    {
        Thread.Sleep(60);
        Win32.GetCursorPos(out var at);
        return (at.X, at.Y);
    }

    [Fact]
    public void A_bumped_mouse_is_undone_and_given_back()
    {
        var input = _pc.LiveInput(new Settings());
        var hold = MouseHold.Camera;
        using var guard = new MouseGuard(() => hold);
        Thread.Sleep(200);
        for (var i = 0; i < 20; i++) Bump(7, -3);
        Thread.Sleep(100);
        Assert.Equal((140, -60), guard.Undone); // all of it, and never its own answers
        var moves = guard.Moves;
        input.Look(60, 20); // GrowBot's own camera moves stay
        Thread.Sleep(100);
        Assert.Equal(moves, guard.Moves);

        hold = MouseHold.Cursor; // at the safe: the bot moves the cursor, you don't
        input.MoveTo(400, 300);
        var at = Cursor();
        Assert.InRange(at.X, 399, 401);
        Bump(50, 50);
        Assert.Equal(at, Cursor());

        hold = MouseHold.Free;
        Thread.Sleep(100);
        Bump(50, 50);
        Assert.NotEqual(at, Cursor());

        hold = MouseHold.Camera;
        Thread.Sleep(100);
        guard.Dispose(); // the bot stopped
        at = Cursor();
        Bump(50, 50);
        Assert.NotEqual(at, Cursor());
    }

    [Fact]
    public void Takes_a_picture_of_the_screen()
    {
        var shot = _pc.Grab(new Area(0, 0, 300, 200));
        Assert.Equal((300, 200), (shot!.Width, shot.Height));
    }

    [Fact]
    public void Sleeps_are_on_time()
    {
        var late = Enumerable.Range(0, 100).Select(_ =>
        {
            var t = Clock.Mono;
            Precise.Sleep(0.005);
            return Clock.Mono - t - 0.005;
        }).Order().ToList();
        Assert.InRange(late[50], 0, 0.002);
    }

    /// <summary>A made-up safe screen, read with the real text reader.</summary>
    sealed class Painted(Picture shot) : IMachine
    {
        public bool CanPlay => true;
        public bool IsAdmin => true;
        public bool KeyDown(string key) => false;
        public string FrontTitle() => "Rob Run";
        public Area? FrontArea() => new Area(0, 0, shot.Width, shot.Height);
        public Picture? Grab(Area a) => shot.Crop(a.X, a.Y, a.X + a.W, a.Y + a.H);
        public ReadText? Read(Picture picture) => Core.TextReader.Read(picture);
        public IInput LiveInput(Settings settings) => new DryInput();
        public IDisposable? HoldMouse(Func<MouseHold> want) => null;
    }

    [Fact]
    public void Reads_the_money_and_the_stacks()
    {
        using var bmp = new SKBitmap(new SKImageInfo(1439, 1079, SKColorType.Rgba8888, SKAlphaType.Opaque));
        using (var g = new SKCanvas(bmp))
        {
            g.Clear(new SKColor(57, 57, 54));
            using var face = SKTypeface.FromFamilyName("Segoe UI", SKFontStyle.Bold);
            using var white = new SKPaint { Color = SKColors.White, IsAntialias = true };
            using var purple = new SKPaint { Color = new SKColor(90, 45, 110) };
            using var big = new SKFont(face, 18);
            using var small = new SKFont(face, 14);
            g.DrawText("$738.000", 750, 239, SKTextAlign.Right, big, white);
            var x = 398f;
            foreach (var count in (string[])["10", "3", "7"])
            {
                g.DrawRect(x - 28, 285 - 28, 56, 56, purple);
                g.DrawText(count, x + 26, 285 + 25, SKTextAlign.Right, small, white);
                x += 62.2f;
            }
        }
        var shot = Picture.FromPixels(bmp.GetPixelSpan(), bmp.Width, bmp.Height, blueFirst: false);
        var screen = new GameScreen(new Painted(shot));
        Assert.Equal(738_000, screen.ReadMoney(new Area(0, 0, 1439, 1079)));
        Assert.Equal([(Game.Epic, 10), (Game.Epic, 3), (Game.Epic, 7)], screen.ReadSafeSlots(shot).OfType<SafeSlot>().Select(s => (s.Kind, s.Count ?? 0)));
    }
}
#endif
