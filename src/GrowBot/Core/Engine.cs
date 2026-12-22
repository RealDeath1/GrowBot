namespace GrowBot.Core;

/// <summary>How the bot is doing, for the coloured dot.</summary>
public enum BotState { Idle, Running, Growing, Paused }

/// <summary>What the bot tells the window. Calls come from the bot's own thread.</summary>
public interface IBotWatcher
{
    void State(string text, BotState state);
    /// <summary>On the way from one stop to another; done goes from 0 to 1.</summary>
    void Walking(int from, int to, double done);
    void Arrived(int stop);
    void Harvesting(int table, bool on);
    void SafeBusy(bool on);
    void WaitingForGame();
    void Harvested(int table, long money, Dictionary<string, int> bags);
    void Deposited(long? total, long? gained, SafeLook? look, IReadOnlyList<(int Table, long Money)> trip);
    void TripDone(IReadOnlyList<(int Table, long Money)> trip);
    void BagsFull();
    void Finished(EndReason reason, bool atBoard);
}

public enum EndReason { StoppedByYou, NoTables, TimeUp, GoalReached, Downed, Problem }

/// <summary>
/// The bot. Waits until every table is ready, then does one round along the recorded route: each table, the safe, and
/// back to the board. A round always ends where it began, so GrowBot knows where you stand.
/// </summary>
public sealed class Engine(Profile profile, Settings settings, IMachine machine, GameScreen screen, IInput input, IBotWatcher watcher)
{
    const double DownedCheckEvery = 3;
    const int BagSlots = 54;

    readonly ManualResetEventSlim _done = new(false);
    readonly Random _rng = new();
    volatile bool _stop, _paused;
    double _started, _blocked, _nextDownedCheck;
    long _made;
    int _bags;
    bool _atBoard = true;
    EndReason _reason = EndReason.StoppedByYou;

    public bool Live => input.Live;
    public bool Running => !_done.IsSet;
    public bool Paused => _paused;
    public void Stop() => _stop = true;
    public void Pause(bool on) => _paused = on;
    public bool WaitForEnd(TimeSpan t) => _done.Wait(t);

    public void Start() => new Thread(() => Guard(Run)) { IsBackground = true, Name = "bot", Priority = ThreadPriority.AboveNormal }.Start();

    /// <summary>Walks the route without harvesting. The callback says whether it got to the end.</summary>
    public void StartRouteTest(Action<bool> ended) =>
        new Thread(() =>
        {
            var ok = false;
            try { ok = WalkRouteOnce(); }
            catch (Exception e) { Log.Error("route test", e); }
            finally
            {
                input.ReleaseAll();
                _done.Set();
                ended(ok);
            }
        }) { IsBackground = true, Name = "route test", Priority = ThreadPriority.AboveNormal }.Start();

    bool WalkRouteOnce()
    {
        var walks = Routes.Split(Routes.For(profile, settings).Route, settings.InteractKey).Walks;
        if (!Sleep(3)) return false;
        using var mouse = LockMouse();
        return walks.All(w => Play(w, null) && Sleep(0.8));
    }

    void Guard(Action run)
    {
        try { run(); }
        catch (Exception e)
        {
            Log.Error("bot", e);
            _reason = EndReason.Problem;
        }
        finally
        {
            input.ReleaseAll();
            _done.Set();
            Log.Write($"engine finished: {_reason}, at board: {_atBoard}");
            watcher.Finished(_reason, _atBoard);
        }
    }

    // -- your mouse ----------------------------------------------------------------

    volatile bool _usingCursor;

    IDisposable? LockMouse() => Live && settings.LockMouse ? machine.HoldMouse(() => MouseNow) : null;

    /// <summary>You get the mouse back the moment the bot stops or pauses, or another window is in front.</summary>
    internal MouseHold MouseNow => _stop || Blocked ? MouseHold.Free : _usingCursor ? MouseHold.Cursor : MouseHold.Camera;

    // -- waiting -----------------------------------------------------------------

    double Between(double a, double b) => a + _rng.NextDouble() * (b - a);
    bool Chance(double p) => _rng.NextDouble() < p;
    bool Exact => settings.Humanize == "off";
    bool Blocked => _paused || (Live && !machine.GameInFront(settings));

    /// <summary>
    /// Waits. False means stop. While paused, or while the game isn't in front, the keys are let go and the time doesn't count.
    /// </summary>
    bool Sleep(double seconds)
    {
        var end = Clock.Mono + seconds;
        while (true)
        {
            if (_stop) return false;
            if (Blocked)
            {
                var from = Clock.Mono;
                input.Suspend();
                if (!_paused) watcher.WaitingForGame();
                double? clearSince = null;
                while (clearSince is null || Clock.Mono - clearSince < 1.5) // the game has to be in front for a moment
                {
                    if (_stop) return false;
                    clearSince = Blocked ? null : clearSince ?? Clock.Mono;
                    Precise.Sleep(0.05);
                }
                input.Resume();
                watcher.State("Back in the game", BotState.Running);
                var lost = Clock.Mono - from;
                end += lost;
                _blocked += lost;
            }
            if (Live && Clock.Mono >= _nextDownedCheck)
            {
                _nextDownedCheck = Clock.Mono + DownedCheckEvery;
                CheckDownedSoon();
            }
            if (_downed) return GotDowned();
            var left = end - Clock.Mono;
            if (left <= 0) return true;
            Precise.Sleep(Math.Min(0.02, left));
        }
    }

    volatile bool _downed;
    Task _downedCheck = Task.CompletedTask;

    /// <summary>Looks for the FAIL! screen on another thread, so taking the picture never delays a key press.</summary>
    void CheckDownedSoon()
    {
        if (!_downedCheck.IsCompleted) return;
        _downedCheck = Task.Run(() =>
        {
            try
            {
                if (machine.GameArea(settings) is { } a && screen.IsDowned(a)) _downed = true;
            }
            catch (Exception e) { Log.Error("downed check", e); }
        });
    }

    bool GotDowned()
    {
        input.ReleaseAll();
        Log.Write("downed: FAIL! screen seen, stopping");
        _reason = EndReason.Downed;
        _stop = true;
        return false;
    }

    bool Hold(string key, double seconds)
    {
        input.Down(key);
        var ok = Sleep(seconds);
        input.Up(key);
        return ok;
    }

    bool Reaction() => Sleep(Exact ? 0.15 : Skewed(0.12, 0.2, 0.6));

    /// <summary>A random number between low and high that's most often near usual.</summary>
    double Skewed(double low, double usual, double high)
    {
        var u = _rng.NextDouble();
        var split = (usual - low) / (high - low);
        return u < split ? low + Math.Sqrt(u * (high - low) * (usual - low)) : high - Math.Sqrt((1 - u) * (high - low) * (high - usual));
    }

    bool TimeUp => profile.StopAfterHours > 0 && Clock.Mono - _started > profile.StopAfterHours * 3600;

    // -- walking -----------------------------------------------------------------

    /// <summary>Presses and lets go of keys exactly as recorded. Time spent paused doesn't count.</summary>
    bool Play(IReadOnlyList<KeyPress> walk, Action<double>? progress)
    {
        var events = walk.SelectMany(e => new[] { (At: e.Down, Up: false, e.Key), (At: e.Up, Up: true, e.Key) })
            .OrderBy(e => e.At).ThenBy(e => e.Up).ToList();
        var total = Math.Max(Routes.Length(walk), 1e-6);
        double t0 = Clock.Mono, b0 = _blocked;
        double Now() => Clock.Mono - t0 - (_blocked - b0);
        try
        {
            foreach (var e in events)
            {
                for (var now = Now(); now < e.At; now = Now())
                {
                    if (!Sleep(Math.Min(0.02, e.At - now))) return false;
                    progress?.Invoke(Math.Clamp(Now() / total, 0, 1));
                }
                if (e.Up) input.Up(e.Key); else input.Down(e.Key);
            }
            return true;
        }
        finally { input.ReleaseAll(); }
    }

    /// <summary>Test mode has no route to follow, so the marker just walks across the map.</summary>
    bool Pretend(int from, int to)
    {
        double secs = Between(1.8, 2.6), t0 = Clock.Mono, b0 = _blocked;
        while (true)
        {
            var f = (Clock.Mono - t0 - (_blocked - b0)) / secs;
            watcher.Walking(from, to, Math.Clamp(f, 0, 1));
            if (f >= 1) return true;
            if (!Sleep(0.03)) return false;
        }
    }

    static string Opposite(string key) => key switch { "w" => "s", "s" => "w", "a" => "d", "d" => "a", _ => key };

    /// <summary>Now and then a step too far, then a step back.</summary>
    bool Overshoot(IReadOnlyList<KeyPress> walk)
    {
        if (walk.Count == 0 || settings.Humanize != "full" || !Chance(0.4)) return true;
        var last = walk.MaxBy(e => e.Up).Key;
        var t = Between(0.08, 0.2);
        return Hold(last, t) && Sleep(Between(0.12, 0.35)) && Hold(Opposite(last), t);
    }

    /// <summary>A small harmless input. It always ends exactly where it began.</summary>
    bool Fidget()
    {
        if (Exact) return true;
        var kind = settings.Humanize == "full" ? _rng.Next(5) : 0; // light: only jump in place
        if (kind <= 1) return Hold("space", Between(0.06, 0.12)) && Sleep(Between(0.6, 1.0));
        if (kind == 2)
        {
            var key = Chance(0.5) ? "a" : "d";
            var t = Between(0.06, 0.14);
            return Hold(key, t) && Sleep(Between(0.1, 0.35)) && Hold(Opposite(key), t);
        }
        int dx = _rng.Next(-140, 141), dy = _rng.Next(-30, 31);
        input.Look(dx, dy);
        var ok = Sleep(Between(0.4, 1.0));
        input.Look(-dx, -dy);
        return ok;
    }

    // -- the main loop -----------------------------------------------------------

    void Run()
    {
        _started = Clock.Mono;
        if (profile.ActiveTables.Count == 0)
        {
            _reason = EndReason.NoTables;
            return;
        }
        if (Live)
        {
            if (!Sleep(3)) return; // time to click into the game
            if (machine.GameArea(settings) is { } a) screen.ReadPlayerName(a);
        }
        using var mouse = LockMouse(); // from here on the camera has to stay as it is
        watcher.Arrived(Game.Board);
        Began?.Invoke();
        while (!_stop)
        {
            if (TimeUp)
            {
                _reason = EndReason.TimeUp;
                return;
            }
            var now = Clock.Now;
            var ok = profile.ActiveTables.All(i => profile.Tables[i].IsReady(now)) ? Round() : WaitForPlants();
            if (!ok) return;
        }
    }

    /// <summary>The bot is up and running, and has had a chance to read your name.</summary>
    public event Action? Began;

    bool WaitForPlants()
    {
        // one round does every table, so wait for the slowest, and a little longer
        var target = profile.ActiveTables.Max(i => profile.Tables[i].ReadyAt ?? 0) + (Exact ? Between(1, 3) : Between(15, 90));
        watcher.State("Waiting for plants to grow", BotState.Growing);
        var nextFidget = Clock.Now + Between(30, 120);
        while (Clock.Now < target)
        {
            if (!Sleep(Math.Min(1, target - Clock.Now))) return false;
            if (Clock.Now >= nextFidget)
            {
                if (!Fidget()) return false;
                nextFidget = Clock.Now + Between(30, 120);
            }
            if (TimeUp) return true;
        }
        return true;
    }

    bool Walk(IReadOnlyList<KeyPress> walk, int from, int to)
    {
        watcher.State($"Walking to {Game.StopName(to)}", BotState.Running);
        _atBoard = false;
        watcher.Walking(from, to, 0);
        var ok = Live ? Play(walk, f => watcher.Walking(from, to, f)) && Overshoot(walk) : Pretend(from, to);
        if (!ok) return false;
        watcher.Arrived(to);
        _atBoard = to == Game.Board;
        return true;
    }

    bool Round()
    {
        var stops = profile.Stops(settings.UseSafe);
        var walks = Live ? Routes.Split(Routes.For(profile, settings).Route, settings.InteractKey).Walks : null;
        var trip = new List<(int Table, long Money)>();
        var here = Game.Board;
        for (var i = 0; i < stops.Count; i++)
        {
            if (!Walk(walks?[i] ?? [], here, stops[i]) || !Reaction()) return false;
            here = stops[i];
            if (here == Game.Safe)
            {
                if (!UseSafe(trip)) return false;
            }
            else
            {
                if (profile.BagSpace > 0 && _bags >= profile.BagSpace)
                {
                    _paused = true;
                    watcher.BagsFull();
                    if (!Sleep(0)) return false; // stays here until you carry on or stop
                    _bags = 0;
                }
                if (Chance(0.15) && !Fidget()) return false;
                if (!HarvestTable(here, trip)) return false;
            }
            if (!Reaction()) return false;
        }
        if (!Walk(walks?[^1] ?? [], here, Game.Board)) return false;
        watcher.TripDone(trip);
        if (profile.MoneyGoal > 0 && _made >= profile.MoneyGoal)
        {
            _reason = EndReason.GoalReached;
            return false;
        }
        return true;
    }

    bool HarvestTable(int slot, List<(int, long)> trip)
    {
        var table = profile.Tables[slot];
        watcher.State($"Harvesting table {slot + 1}", BotState.Running);
        watcher.Harvesting(slot, true);
        var ok = Hold(settings.InteractKey, settings.HarvestSeconds + Between(0.2, 1.2)); // hold a little past done
        watcher.Harvesting(slot, false);
        if (!ok) return false;
        var bags = Game.Rarities.ToDictionary(r => r, r => Enumerable.Range(0, table.Count(r)).Sum(_ => _rng.Next(2, 5)));
        if (Live)
        {
            if (!Sleep(Between(0.25, 0.45))) return false; // let the "+4 Harvest Bag" notes show
            if (machine.GameArea(settings) is { } a && screen.ReadHarvestBags(a) is { } seen)
            {
                Log.Write($"harvest: game showed {seen} bags (estimate was {bags.Values.Sum()})");
                bags = Share(seen, table);
            }
        }
        _bags += bags.Values.Sum();
        var money = bags.Sum(b => (long)b.Value * Game.BagPrice[b.Key]);
        _made += money;
        table.ReadyAt = Clock.Now + table.GrowMinutes(profile.GrowMin) * 60;
        trip.Add((slot, money));
        watcher.Harvested(slot, money, bags);
        return true;
    }

    /// <summary>Splits the bags the game showed over the kinds of bush on the table.</summary>
    internal static Dictionary<string, int> Share(int bags, Table table)
    {
        var bushes = Math.Max(1, table.BushCount);
        var share = Game.Rarities.ToDictionary(r => r, r => (int)Math.Round((double)bags * table.Count(r) / bushes));
        share[Game.Rarities.MaxBy(table.Count)!] += bags - share.Values.Sum();
        return share;
    }

    // -- the safe ----------------------------------------------------------------

    bool UseSafe(IReadOnlyList<(int Table, long Money)> trip)
    {
        watcher.State("Opening the safe", BotState.Running);
        watcher.SafeBusy(true);
        try { return EmptyBagsIntoSafe(trip); }
        finally { watcher.SafeBusy(false); }
    }

    /// <summary>A quick tap opens the safe (holding the key there means Take all). Then every filled bag slot is moved in.</summary>
    bool EmptyBagsIntoSafe(IReadOnlyList<(int Table, long Money)> trip)
    {
        if (!Hold(settings.InteractKey, Between(0.06, 0.13)) || !Sleep(Between(0.9, 1.4))) return false;
        if (!Live)
        {
            _bags = 0;
            watcher.Deposited(null, null, null, trip);
            return true;
        }
        if (machine.GameArea(settings) is not { } a)
        {
            watcher.State("Couldn't find the game window to read the safe screen", BotState.Paused);
            return CloseSafe();
        }
        var before = screen.ReadMoney(a);
        watcher.State("Moving the bags into the safe", BotState.Running);
        _usingCursor = true;
        int? swept;
        try { swept = MoveBags(a); }
        finally { _usingCursor = false; }
        if (swept is not { } moved) return false;

        var after = before;
        if (moved > 0) // the safe counts up for a moment, so read until two readings agree
        {
            after = screen.ReadMoney(a);
            for (var i = 0; i < 4; i++)
            {
                if (!Sleep(0.7)) return false;
                var again = screen.ReadMoney(a);
                if (again is not null && again == after) break;
                after = again ?? after;
            }
        }
        var look = screen.LookInSafe(a, profile, after); // while it's still open
        if (!Sleep(Between(0.3, 0.7)) || !CloseSafe()) return false;
        _bags = 0;

        // Compare with the safe after the last deposit. If that doesn't fit (you took money out), use the opening reading.
        long? stored = profile.SafeMoney > 0 ? profile.SafeMoney : null;
        var from = stored is not null && after >= stored ? stored : before;
        var gained = after >= from ? after - from : null;
        Log.Write($"safe: moved {moved} slots | saved before {stored} | read before {before} | after {after} | gained {gained}");
        gained = Believable(gained, trip.Sum(t => t.Money));
        if (gained is { } real) _made += real - trip.Sum(t => t.Money);
        watcher.Deposited(after, gained, look, trip);
        return true;
    }

    /// <summary>A reading far from the estimate is most likely misread, so the estimate stays.</summary>
    internal static long? Believable(long? gained, long estimate)
    {
        if (gained is null || estimate <= 0) return null;
        if (gained >= estimate * 0.2 && gained <= estimate * 5) return gained;
        Log.Write($"safe: {Fmt.Money(gained.Value)} doesn't fit this harvest (about {Fmt.Money(estimate)}), keeping the estimate");
        return null;
    }

    bool CloseSafe()
    {
        input.Down("esc");
        Precise.Sleep(Between(0.06, 0.12));
        input.Up("esc");
        return Sleep(0.2);
    }

    /// <summary>How many stacks were moved. Null means stop.</summary>
    int? MoveBags(Area a)
    {
        var moved = 0;
        var wobble = Math.Max(2, (int)Math.Round(8 * a.H / 1079.0));
        (int, int) Near((int X, int Y) p) => (p.X + _rng.Next(-wobble, wobble + 1), p.Y + _rng.Next(-wobble, wobble + 1));

        // first sweep over the stacks with the "move items" button held
        for (var round = 0; round < 3 && settings.MoveKey != MoveKeys.CtrlClick; round++)
        {
            if (screen.FilledBagSlots(a) is not { Count: > 0 } filled) break;
            Log.Write($"safe: {filled.Count} bag slots with bags, sweeping with {settings.MoveKey}");
            input.MoveTo(filled[0].X, filled[0].Y);
            input.MoveItemButton(true);
            try
            {
                foreach (var slot in filled)
                {
                    if (_stop || Blocked) break; // never drag around another window
                    var (x, y) = Near(slot);
                    input.MoveTo(x, y);
                    Precise.Sleep(Between(0.12, 0.22));
                    moved++;
                }
            }
            finally { input.MoveItemButton(false); }
            if (!Sleep(Between(0.35, 0.6))) return null;
        }

        // then Ctrl+click what's left, one at a time: moving a stack can shift the others
        for (var i = 0; i < BagSlots + 6; i++)
        {
            if (screen.FilledBagSlots(a) is not { Count: > 0 } filled) break;
            Log.Write($"safe: {filled.Count} bag slots with bags, moving the first");
            var (x, y) = Near(filled[0]);
            input.Down("ctrl");
            Precise.Sleep(Between(0.04, 0.09));
            input.Click(x, y);
            Precise.Sleep(Between(0.03, 0.07));
            input.Up("ctrl");
            moved++;
            if (!Sleep(Between(0.3, 0.55))) return null;
        }
        return moved;
    }
}
