using GrowBot.Core;

namespace GrowBot.Tests;

/// <summary>Whole rounds against a pretend game: a safe with a bag next to it, and a player on the keyboard.</summary>
public class EngineTests
{
    sealed class FakeGame : IMachine, IInput
    {
        const int W = 1439, H = 1079;
        public readonly List<string> Keys = [];
        public readonly HashSet<string> Held = [];
        public readonly HashSet<int> Bag = [0, 1, 7];
        public volatile bool SafeOpen, InFront = true, Failed, SweepWorks = true;
        readonly HashSet<string> _suspended = [];
        bool _sweeping;

        public bool CanPlay => true;
        public bool IsAdmin => true;
        public bool Live => true;
        public bool KeyDown(string key) => false;
        public string FrontTitle() => InFront ? "Rob Run" : "Discord";
        public Area? FrontArea() => new Area(0, 0, W, H);
        public IInput LiveInput(Settings settings) => this;

        public Func<MouseHold>? Mouse;
        public readonly HashSet<MouseHold> Holds = [];
        public IDisposable? HoldMouse(Func<MouseHold> want)
        {
            Mouse = want;
            return new Release(this);
        }
        sealed class Release(FakeGame game) : IDisposable { public void Dispose() => game.Mouse = null; }

        public Picture? Grab(Area a)
        {
            lock (Keys)
            {
                var shot = new Picture(W, H, 3);
                if (Failed) Fill(shot, 676, 424, 764, 474, 220, 30, 30);
                else if (SafeOpen)
                {
                    Array.Fill(shot.Data, (byte)57);
                    foreach (var i in Bag) Fill(shot, Slot(i).X - 24, Slot(i).Y - 24, Slot(i).X + 24, Slot(i).Y + 24, 120, 60, 150);
                }
                else Array.Fill(shot.Data, (byte)90);
                return shot.Crop(a.X, a.Y, a.X + a.W, a.Y + a.H);
            }
        }

        static (int X, int Y) Slot(int i) => (812 + (int)(i % 6 * 62.2), 286 + i / 6 * 62);

        static void Fill(Picture p, int x1, int y1, int x2, int y2, byte r, byte g, byte b)
        {
            for (var y = y1; y < y2; y++)
                for (var x = x1; x < x2; x++)
                    (p.Data[(y * W + x) * 3], p.Data[(y * W + x) * 3 + 1], p.Data[(y * W + x) * 3 + 2]) = (r, g, b);
        }

        // the money box is 194 x 24, read at four times the size
        public ReadText? Read(Picture p) => new(p.Width == 776 ? $"${700 + (3 - Bag.Count) * 10}.000" : "", []);

        public void Down(string key)
        {
            lock (Keys)
            {
                Keys.Add(key);
                Held.Add(key);
                if (key == "esc") SafeOpen = false;
            }
        }

        public void Up(string key) { lock (Keys) Held.Remove(key); }
        public void ReleaseAll() { lock (Keys) { Held.Clear(); _suspended.Clear(); } }
        public void Suspend() { lock (Keys) { _suspended.UnionWith(Held); Held.Clear(); } }
        public void Resume() { lock (Keys) { Held.UnionWith(_suspended); _suspended.Clear(); } }
        public void Look(int dx, int dy) { }
        public void MoveTo(int x, int y) { if (Mouse is { } m) Holds.Add(m()); if (_sweeping && SweepWorks) Take(x, y); }
        public void MoveItemButton(bool down) => _sweeping = down;
        public void Click(int x, int y) { if (Held.Contains("ctrl")) Take(x, y); }

        void Take(int x, int y)
        {
            lock (Keys) Bag.RemoveWhere(i => Math.Abs(Slot(i).X - x) < 28 && Math.Abs(Slot(i).Y - y) < 28);
        }
    }

    sealed class Watcher(FakeGame game) : IBotWatcher
    {
        public readonly List<int> Stops = [];
        public readonly List<int> Tables = [];
        public (long? Total, long? Gained)? Deposit;
        public (EndReason Reason, bool AtBoard)? End;
        public volatile bool Waited, Full;
        public Action? OnTrip;

        public void State(string text, BotState state) { }
        public void Walking(int from, int to, double done) { }
        public void Arrived(int stop) => Stops.Add(stop);
        public void Harvesting(int table, bool on) { }
        public void SafeBusy(bool on) { if (on) game.SafeOpen = true; }
        public void WaitingForGame() => Waited = true;
        public void Harvested(int table, long money, Dictionary<string, int> bags) => Tables.Add(table);
        public void Deposited(long? total, long? gained, SafeLook? look, IReadOnlyList<(int Table, long Money)> trip) => Deposit = (total, gained);
        public void TripDone(IReadOnlyList<(int Table, long Money)> trip) => OnTrip?.Invoke();
        public void BagsFull() => Full = true;
        public void Finished(EndReason reason, bool atBoard) => End = (reason, atBoard);
    }

    static (Engine, FakeGame, Watcher, Profile, Settings) Make()
    {
        var p = Profile.Fresh("Test");
        p.Tables[2].Owned = true;
        p.Paths[Profile.RouteKey] =
            [new("w", 0, 0.2), new("e", 0.3, 0.4), new("a", 0.5, 0.7), new("e", 0.8, 0.9), new("s", 1, 1.2), new("e", 1.3, 1.4), new("d", 1.5, 1.7)];
        var s = new Settings { Live = true, Humanize = "off", HarvestSeconds = 0.1 };
        var game = new FakeGame();
        var w = new Watcher(game);
        return (new Engine(p, s, game, new GameScreen(game), game, w), game, w, p, s);
    }

    static void Until(Func<bool> done)
    {
        for (var i = 0; i < 1200 && !done(); i++) Thread.Sleep(25);
        Assert.True(done(), "took too long");
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)] // the sweep does nothing, so every stack takes a Ctrl+click
    public void A_round_harvests_every_table_and_empties_the_bag(bool sweepWorks)
    {
        var (bot, game, w, p, _) = Make();
        game.SweepWorks = sweepWorks;
        w.OnTrip = bot.Stop;
        bot.Start();
        Assert.True(bot.WaitForEnd(TimeSpan.FromSeconds(60)));
        Until(() => w.End is not null);
        Assert.Equal((EndReason.StoppedByYou, true), w.End);
        Assert.Equal([Game.Board, 0, 2, Game.Safe, Game.Board], w.Stops);
        Assert.Equal([0, 2], w.Tables);
        Assert.Equal(["w", "e", "a", "e", "s", "e"], game.Keys.Where(k => k is not ("ctrl" or "esc")).Take(6));
        Assert.Equal("d", game.Keys[^1]);
        Assert.Empty(game.Bag);
        Assert.Equal([MouseHold.Cursor], game.Holds); // the mouse was GrowBot's at the safe
        Assert.Null(game.Mouse); // and is yours again
        Assert.Empty(game.Held);
        Assert.False(game.SafeOpen);
        Assert.Equal(730_000, w.Deposit!.Value.Total);
        Assert.All([p.Tables[0], p.Tables[2]], t => Assert.InRange(t.SecondsLeft(Clock.Now), 3000, 3600));
    }

    [Fact]
    public void Keys_are_let_go_while_another_window_is_in_front()
    {
        var (bot, game, w, _, _) = Make();
        bot.Start();
        Until(() => game.Held.Contains("w"));
        Assert.Equal(MouseHold.Camera, game.Mouse!());
        game.InFront = false;
        Assert.Equal(MouseHold.Free, game.Mouse!()); // at once, not when the bot gets to it
        Until(() => w.Waited);
        Assert.Empty(game.Held);
        game.InFront = true;
        Until(() => game.Held.Contains("w")); // and pressed again where it left off
        bot.Stop();
        Until(() => w.End is not null);
        Assert.Equal((EndReason.StoppedByYou, false), w.End);
        Assert.Empty(game.Held);
    }

    [Fact]
    public void The_mouse_lock_can_be_turned_off()
    {
        var (bot, game, w, _, s) = Make();
        s.LockMouse = false;
        bot.Start();
        Until(() => game.Held.Contains("w"));
        Assert.Null(game.Mouse);
        bot.Stop();
        Until(() => w.End is not null);
    }

    [Fact]
    public void Stops_when_downed()
    {
        var (bot, game, w, _, _) = Make();
        game.Failed = true;
        bot.Start();
        Until(() => w.End is not null);
        Assert.Equal(EndReason.Downed, w.End!.Value.Reason);
        Assert.Empty(game.Held);
    }

    [Fact]
    public void Waits_for_you_when_the_bags_are_full()
    {
        var (bot, game, w, p, _) = Make();
        p.BagSpace = 1;
        bot.Start();
        Until(() => w.Full);
        Assert.True(bot.Paused);
        Assert.Equal(MouseHold.Free, game.Mouse!());
        Assert.Equal([0], w.Tables);
        bot.Pause(false);
        Until(() => w.Tables.Count == 2);
        bot.Stop();
        Until(() => w.End is not null);
    }
}
