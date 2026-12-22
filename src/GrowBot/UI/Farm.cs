using Avalonia.Media;
using Avalonia.Threading;
using GrowBot.Core;

namespace GrowBot.UI;

/// <summary>
/// Everything behind the windows: the open profile, the bot while it runs, this run's numbers, the alerts and the safe
/// watcher. Profiles are only changed here on the window's thread; the bot's calls are handed over to it.
/// </summary>
internal sealed class Farm : IBotWatcher
{
    const int KeepRuns = 200, KeepHarvests = 20_000;

    public Store Store { get; }
    public Settings Settings => Store.Settings;
    public IMachine Machine { get; }
    public GameScreen Screen { get; }
    public Alerts Alerts { get; }
    public NoteList Notes { get; }
    public RoomState Room { get; } = new();

    public Profile? Current { get; private set; }
    public Engine? Engine { get; private set; }
    public bool Running => Engine is { Running: true };
    public bool Paused => Running && Engine!.Paused;
    public bool Live => Settings.Live && Machine.CanPlay;

    public string StatusText { get; private set; } = "";
    public BotState Status { get; private set; }
    public string LastEvent { get; private set; } = "";

    /// <summary>Something to show changed.</summary>
    public event Action? Changed;
    /// <summary>The map has moved on.</summary>
    public event Action? RoomChanged;
    /// <summary>A pop-up for over the game: text and mood.</summary>
    public event Action<string, string>? Popup;

    /// <summary>The overlay hides while the safe is open, because it can lie over the slots that have to be read.</summary>
    public bool SafeOnScreen => Room.SafeBusy || _safeSeen;

    /// <summary>Where the overlay is drawn, in screen pixels. Null while it's off or hidden.</summary>
    public Area? OverlayArea { get { lock (_overlayGate) return _overlayArea; } set { lock (_overlayGate) _overlayArea = value; } }

    readonly object _overlayGate = new();
    Area? _overlayArea;
    bool _safeSeen;
    double? _runFrom;
    Run _run = new();
    bool _closing;

    public Farm(Store store, IMachine machine)
    {
        (Store, Machine, Screen, Notes) = (store, machine, new GameScreen(machine), NoteList.Load());
        Alerts = new Alerts(Settings, () => Screen.PlayerName);
        Alerts.Shown += Notify;
    }

    static void OnWindow(Action a) => Dispatcher.UIThread.Post(a);
    public void Save() => Store.Save();
    public void Refresh() => Changed?.Invoke();

    // -- profiles ----------------------------------------------------------------

    public void Open(Profile p)
    {
        if (Running) return;
        Current = p;
        p.ClampTimers();
        Room.Reset(p);
        _run = new Run();
        LastEvent = "";
        SetStatus("Check the timers match the game, stand at the Structure Plan board, then press Start.", BotState.Idle);
    }

    public Profile NewProfile()
    {
        var p = Profile.Fresh($"Grow room {Store.Profiles.Count + 1}");
        Store.Profiles.Add(p);
        Save();
        return p;
    }

    public void Delete(Profile p)
    {
        Store.Profiles.Remove(p);
        if (Current == p) Current = null;
        Save();
    }

    /// <summary>After a table or timer was changed by hand.</summary>
    public void SetupChanged()
    {
        Current?.ClampTimers();
        Save();
        RoomChanged?.Invoke();
        Refresh();
    }

    // -- running -----------------------------------------------------------------

    /// <summary>Null when a run can start, or else what's in the way.</summary>
    public string? WhyNotStart()
    {
        if (Current is not { } p) return "Pick a profile first.";
        if (p.ActiveTables.Count == 0) return "This grow room has no tables with bushes. Double-click a table on the map to set it up.";
        if (!Live || Routes.Works(p, Settings)) return null;
        var what = $"{Fmt.Plural(p.ActiveTables.Count, "table")} {(Settings.UseSafe ? "and the safe" : "without the safe")}";
        return Routes.For(p, Settings).Route.Count == 0
            ? $"There's no route for {what} yet. Press Route to record one."
            : $"The recorded route doesn't have the right stops for {what}. Press Route to record it again.";
    }

    public void Start()
    {
        if (Running || WhyNotStart() is not null) return;
        var p = Current!;
        Room.Reset(p);
        _run = new Run { Start = Clock.Now };
        _runFrom = Clock.Mono;
        Log.Write($"start: {p.Name} | live: {Live} | admin: {Machine.IsAdmin} | tables: {string.Join(", ", p.ActiveTables.Select(i => i + 1))}");
        Engine = new Engine(p, Settings, Machine, Screen, Live ? Machine.LiveInput(Settings) : new DryInput(), this);
        Engine.Began += () => OnWindow(() => Alerts.Send(AlertKind.Start, Titled(p, "Started"),
            Fmt.Plural(p.ActiveTables.Count, "table") + (Live ? "" : ", test mode"), Mood.Info));
        Engine.Start();
        SetStatus(Live ? "Starting in 3 seconds. Click into Rob Run now." : "Starting", BotState.Running);
    }

    public void Stop() => Engine?.Stop();

    /// <summary>Carries on after the bags were full.</summary>
    public void CarryOn()
    {
        if (!Paused) return;
        Engine!.Pause(false);
        SetStatus("Carrying on", BotState.Running);
    }

    /// <summary>Lets go of the keys, saves, and stops everything. The last thing before GrowBot closes.</summary>
    public void Close()
    {
        if (_closing) return;
        _closing = true;
        if (Running)
        {
            Engine!.Stop();
            Engine.WaitForEnd(TimeSpan.FromSeconds(2));
        }
        EndRun();
        Save();
    }

    void EndRun()
    {
        if (_runFrom is not { } from || Current is not { } p) return;
        p.TotalSeconds += Clock.Mono - from;
        _run.End = Clock.Now;
        p.Sessions.Add(_run);
        if (p.Sessions.Count > KeepRuns) p.Sessions.RemoveRange(0, p.Sessions.Count - KeepRuns);
        _runFrom = null;
        Save();
    }

    void SetStatus(string text, BotState state)
    {
        if (text != StatusText) Log.Write($"status: {text}");
        (StatusText, Status) = (text, state);
        Refresh();
        RoomChanged?.Invoke();
    }

    // -- numbers -----------------------------------------------------------------

    public double RunSeconds => _runFrom is { } from ? Clock.Mono - from : _run.End > 0 ? _run.End - _run.Start : 0;

    public readonly record struct Number(string Value, string Below);

    public (Number Ready, Number Harvests, Number Money, Number Time) Numbers(Profile p)
    {
        var now = Clock.Now;
        var active = p.ActiveTables;
        var ready = active.Where(i => p.Tables[i].IsReady(now)).ToList();
        Number next;
        if (active.Count == 0) next = new("-", "No tables with bushes");
        else if (ready.Count > 0) next = new("Now", ready.Count == 1 ? $"Table {ready[0] + 1}" : $"Tables {string.Join(", ", ready.Select(i => i + 1))}");
        else
        {
            var i = active.MinBy(i => p.Tables[i].ReadyAt);
            next = new($"{Clock.Local(p.Tables[i].ReadyAt!.Value):HH:mm}", $"Table {i + 1}, in {Fmt.Duration(p.Tables[i].SecondsLeft(now))}");
        }
        return (next,
            new($"{_run.Harvests}", $"{p.TotalHarvests} with this profile"),
            new(Fmt.Money(_run.Money), p.MoneyGoal > 0
                ? $"Goal {Fmt.Money(p.MoneyGoal)}: {Math.Clamp(_run.Money * 100 / p.MoneyGoal, 0, 100)}% done" : $"{Fmt.Money(p.TotalMoney)} with this profile"),
            new(Fmt.Duration(RunSeconds), p.StopAfterHours > 0 ? $"Stops after {p.StopAfterHours:0.##} h" : "Runs until you stop it"));
    }

    // -- from the bot --------------------------------------------------------------

    void IBotWatcher.State(string text, BotState state) => OnWindow(() => SetStatus(text, state));

    void IBotWatcher.Walking(int from, int to, double done) => OnWindow(() =>
    {
        (Room.Leg, Room.Progress) = ((from, to), done);
        RoomChanged?.Invoke();
    });

    void IBotWatcher.Arrived(int stop) => OnWindow(() =>
    {
        (Room.Leg, Room.At) = (null, stop);
        RoomChanged?.Invoke();
    });

    void IBotWatcher.Harvesting(int table, bool on) => OnWindow(() =>
    {
        if (on) Room.Harvesting.Add(table); else Room.Harvesting.Remove(table);
        RoomChanged?.Invoke();
        Refresh();
    });

    void IBotWatcher.SafeBusy(bool on) => OnWindow(() =>
    {
        Room.SafeBusy = on;
        RoomChanged?.Invoke();
        Refresh();
    });

    void IBotWatcher.WaitingForGame()
    {
        Log.Write($"focus: the window in front is '{Machine.FrontTitle()}', looking for '{Settings.GameTitle}'");
        OnWindow(() => SetStatus("Waiting: Rob Run isn't the window in front. Click back into the game to continue.", BotState.Paused));
    }

    void IBotWatcher.Harvested(int table, long money, Dictionary<string, int> bags) => OnWindow(() =>
    {
        var p = Current!;
        _run.Harvests++;
        _run.Money += money;
        p.TotalHarvests++;
        p.TotalMoney += money;
        p.History.Add(new Harvest { Time = Clock.Now, Table = table, Bags = bags, Money = money });
        if (p.History.Count > KeepHarvests) p.History.RemoveRange(0, p.History.Count - KeepHarvests);
        Save();
        LastEvent = $"Table {table + 1} harvested at {DateTime.Now:HH:mm}: {bags.Values.Sum()} bags, about {Fmt.Money(money)}";
        Log.Write(LastEvent);
        Refresh();
    });

    void IBotWatcher.Deposited(long? total, long? gained, SafeLook? look, IReadOnlyList<(int Table, long Money)> trip) => OnWindow(() =>
    {
        var p = Current!;
        if (total is { } t) p.SafeMoney = t;
        look?.SaveTo(p);
        if (gained is { } real) UseRealMoney(p, real, trip);
        LastEvent = $"Bags put in the safe at {DateTime.Now:HH:mm}" + (gained is null || total is null ? "" : $": +{Fmt.Money(gained.Value)} (safe worth {Fmt.Money(total.Value)})");
        Log.Write(LastEvent);
        Save();
        Refresh();
    });

    /// <summary>The safe says what the round was really worth, so that replaces the estimate everywhere.</summary>
    void UseRealMoney(Profile p, long real, IReadOnlyList<(int Table, long Money)> trip)
    {
        var estimate = trip.Sum(x => x.Money);
        _run.Money += real - estimate;
        p.TotalMoney += real - estimate;
        foreach (var h in p.History.TakeLast(trip.Count)) h.Money = (long)Math.Round((double)h.Money * real / estimate);
        Log.Write($"real money this round: {Fmt.Money(real)} (the estimate was {Fmt.Money(estimate)})");
    }

    void IBotWatcher.TripDone(IReadOnlyList<(int Table, long Money)> trip) => OnWindow(() =>
    {
        var p = Current!;
        if (trip.Count == 0) return;
        var made = p.History.TakeLast(trip.Count).Sum(h => h.Money);
        var text = $"**{Fmt.Money(made)}**";
        if (p.ActiveTables.Select(i => p.Tables[i].ReadyAt).Max() is { } next) text += $", next at {Clock.Local(next):HH:mm}";
        Alerts.Send(AlertKind.Harvest, Titled(p, "Harvested"), text, Mood.Good);
    });

    void IBotWatcher.BagsFull() => OnWindow(() =>
    {
        SetStatus("Bags are full. Sell them, come back to the Structure Plan board, then press F8 to carry on.", BotState.Paused);
        Alerts.Send(AlertKind.Bags, Titled(Current!, "Bags full"), "Sell, then press F8 at the board", Mood.Warn);
    });

    void IBotWatcher.Finished(EndReason reason, bool atBoard) => OnWindow(() =>
    {
        if (_closing || Current is not { } p) return;
        var summary = $"**{Fmt.Money(_run.Money)}** in {Fmt.Duration(RunSeconds)}";
        Room.Harvesting.Clear();
        Room.SafeBusy = false;
        EndRun();
        var (why, state) = reason switch
        {
            EndReason.Downed => ("You got downed in Rob Run, so GrowBot stopped.", BotState.Idle),
            EndReason.TimeUp => ("Reached the stop time.", BotState.Idle),
            EndReason.GoalReached => ($"Goal reached: {Fmt.Money(_run.Money)} this run.", BotState.Idle),
            EndReason.NoTables => ("This profile has no tables with bushes.", BotState.Idle),
            EndReason.Problem => ("Something went wrong, so GrowBot stopped. Open Debug and send what it shows.", BotState.Paused),
            _ when !atBoard => ("Stopped on the way. Walk back to the Structure Plan board before you start again.", BotState.Paused),
            _ => ("Stopped. Timers are kept, so you can start again any time.", BotState.Idle),
        };
        SetStatus(why, state);
        if (reason == EndReason.Downed)
            Alerts.Send(AlertKind.Downed, Titled(p, "Downed"), $"Stopped. {summary}", Mood.Stop);
        else
            Alerts.Send(AlertKind.Stop, Titled(p, reason switch
            {
                EndReason.GoalReached => "Goal reached", EndReason.TimeUp => "Time's up", EndReason.Problem => "Stopped by a problem", _ => "Stopped",
            }), summary,
                reason == EndReason.GoalReached ? Mood.Good : Mood.Stop);
    });

    /// <summary>The profile's name only when there's more than one.</summary>
    string Titled(Profile p, string title) => Store.Profiles.Count > 1 ? $"{p.Name}: {title.ToLowerInvariant()}" : title;

    // -- alerts --------------------------------------------------------------------

    public void Notify(string title, string body, string mood)
    {
        Notes.Add(title, body, mood);
        if (Settings.Popups) Popup?.Invoke(body == "" ? title : $"{title}: {body.Replace('\n', ' ')}", mood);
        Refresh();
    }

    /// <summary>
    /// One "ready to harvest" alert per harvest, for every profile, farming or not. A harvest is ready when every table in
    /// it is, because the bot does them in one round. The profile remembers it, so it isn't sent again after a restart.
    /// </summary>
    public void CheckReady()
    {
        if (!Alerts.OnDiscord(AlertKind.Ready) && !Alerts.InApp(AlertKind.Ready)) return;
        foreach (var p in Store.Profiles)
        {
            var tables = p.ActiveTables;
            if (tables.Select(i => p.Tables[i].ReadyAt).Max() is not { } last || last > Clock.Now || p.ReadyAlerted == last) continue;
            p.ReadyAlerted = last;
            Save();
            var which = (tables.Count == 1 ? "Table " : "Tables ") + string.Join(", ", tables.Select(i => i + 1));
            Alerts.Send(AlertKind.Ready, Titled(p, "Ready to harvest"), which, Mood.Good);
        }
    }

    // -- watching the safe -----------------------------------------------------------

    /// <summary>
    /// Whenever you open the safe in Rob Run, farming or not, saves what's in it and shows a small note. It only looks.
    /// </summary>
    public void WatchSafe()
    {
        if (!Machine.CanPlay) return;
        new Thread(() =>
        {
            bool wasOpen = false;
            long? last = null;
            while (!_closing)
            {
                Precise.Sleep(1.5);
                try { LookAtSafe(ref wasOpen, ref last); }
                catch (Exception e) { Log.Error("safe watch", e); }
            }
        }) { IsBackground = true, Name = "safe watch", Priority = ThreadPriority.BelowNormal }.Start();
    }

    void SafeSeen(bool open) => OnWindow(() =>
    {
        _safeSeen = open;
        Refresh();
    });

    void LookAtSafe(ref bool wasOpen, ref long? last)
    {
        var p = Current ?? Store.Profiles.FirstOrDefault();
        if (p is null || (Running && Room.SafeBusy) || Machine.GameArea(Settings) is not { } a || !Screen.SafeIsOpen(a, OverlayArea))
        {
            if (wasOpen) SafeSeen(false);
            wasOpen = false;
            return;
        }
        if (!wasOpen)
        {
            SafeSeen(true);
            Precise.Sleep(0.8); // the overlay goes away, and the safe counts up for a moment when it opens
        }
        var money = Screen.ReadMoney(a);
        if (wasOpen && money == last) return;
        if (money is not null)
        {
            Precise.Sleep(0.6);
            money = Screen.ReadMoney(a) ?? money;
        }
        (wasOpen, last) = (true, money);
        if (!Screen.SafeIsOpen(a) || Screen.LookInSafe(a, p, money) is not { } look) return;
        if (look.Worth is { } worth && (money is null || (worth > 0 && Math.Abs(money.Value - worth) > worth * 0.5)))
        {
            Log.Write($"safe watch: {money?.ToString() ?? "nothing"} was read, but the bags are worth {worth}, so that's used");
            money = worth;
        }
        OnWindow(() =>
        {
            if (money is { } m) p.SafeMoney = m;
            look.SaveTo(p);
            Save();
            if (Alerts.InApp(AlertKind.Safe))
                Notify("Safe saved", money is { } v ? Fmt.Money(v) : Fmt.Plural(look.Stacks, "stack"), Mood.Good);
        });
    }
}
