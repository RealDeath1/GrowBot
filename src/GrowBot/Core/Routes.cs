namespace GrowBot.Core;

/// <summary>
/// A route is one whole round, walked once by you: board, every table, the safe, back to the board,
/// with a tap of the harvest key at each stop.
/// </summary>
public static class Routes
{
    public enum Source { None, Own, SavedDefault }

    public static string PresetKey(Profile p, Settings s) => $"{p.ActiveTables.Count}|{(s.UseSafe ? "safe" : "nosafe")}";

    /// <summary>The profile's own recording, or else the default saved for this many tables.</summary>
    public static (List<KeyPress> Route, Source From) For(Profile p, Settings s)
    {
        if (p.Paths.TryGetValue(Profile.RouteKey, out var own) && own.Count > 0) return (own, Source.Own);
        if (s.RoutePresets.TryGetValue(PresetKey(p, s), out var saved) && saved.Count > 0) return (saved, Source.SavedDefault);
        return ([], Source.None);
    }

    /// <summary>Cuts a route at each tap of the harvest key. There is one walk more than there are stops.</summary>
    public static (List<List<KeyPress>> Walks, int Stops) Split(IReadOnlyList<KeyPress> route, string harvestKey)
    {
        var stops = route.Where(e => e.Key == harvestKey).OrderBy(e => e.Down).ToList();
        var moves = route.Where(e => e.Key != harvestKey).ToList();
        var walks = new List<List<KeyPress>>();
        for (var i = 0; i <= stops.Count; i++)
        {
            var from = i == 0 ? 0 : stops[i - 1].Up;
            var to = i == stops.Count ? double.PositiveInfinity : stops[i].Down;
            walks.Add([.. moves
                .Select(m => m with { Down = Math.Max(m.Down, from), Up = Math.Min(m.Up, to) })
                .Where(m => m.Up - m.Down > 0.01)
                .Select(m => m with { Down = Math.Round(m.Down - from, 3), Up = Math.Round(m.Up - from, 3) })
                .OrderBy(m => m.Down)]);
        }
        return (walks, stops.Count);
    }

    public static double Length(IReadOnlyList<KeyPress> walk) => walk.Count == 0 ? 0 : walk.Max(e => e.Up);

    /// <summary>True when the profile has a route with the right number of stops.</summary>
    public static bool Works(Profile p, Settings s)
    {
        var route = For(p, s).Route;
        return route.Count > 0 && Split(route, s.InteractKey).Stops == p.Stops(s.UseSafe).Count;
    }
}

/// <summary>
/// Writes down when W, A, S, D and the harvest key go down and up while you walk. It only looks at the keyboard.
/// F7 starts it and F7 again ends it.
/// </summary>
public sealed class RouteRecorder(IReadOnlyList<string> keys, Func<string, bool> isDown)
{
    readonly CancellationTokenSource _cancel = new();
    volatile bool _recording;

    public bool Recording => _recording;
    public void Cancel() => _cancel.Cancel();

    /// <summary>Empty when it was cancelled or nothing was pressed.</summary>
    public Task<List<KeyPress>> Start() =>
        Task.Factory.StartNew(Run, CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default);

    bool Wait(bool down)
    {
        while (isDown("f7") != down)
        {
            if (_cancel.IsCancellationRequested) return false;
            Precise.Sleep(0.005);
        }
        return true;
    }

    List<KeyPress> Run()
    {
        var events = new List<KeyPress>();
        Log.Write($"route: waiting for F7 (keys watched: {string.Join(", ", keys)})");
        if (!(Wait(false) && Wait(true) && Wait(false)))
        {
            Log.Write("route: cancelled before F7");
            return events;
        }
        _recording = true;
        Log.Write("route: F7 seen, recording");
        double? t0 = null; // the clock starts at your first step
        var downAt = new Dictionary<string, double>();
        while (!_cancel.IsCancellationRequested && !isDown("f7"))
        {
            var now = Clock.Mono;
            foreach (var k in keys)
            {
                var pressed = isDown(k);
                if (pressed && !downAt.ContainsKey(k))
                {
                    t0 ??= now;
                    downAt[k] = now - t0.Value;
                }
                else if (!pressed && downAt.Remove(k, out var d)) events.Add(new KeyPress(k, Math.Round(d, 3), Math.Round(now - t0!.Value, 3)));
            }
            Precise.Sleep(0.002);
        }
        if (_cancel.IsCancellationRequested) return [];
        var end = Clock.Mono - (t0 ?? 0);
        foreach (var (k, d) in downAt) events.Add(new KeyPress(k, Math.Round(d, 3), Math.Round(end, 3)));
        events.Sort((a, b) => a.Down.CompareTo(b.Down));
        Log.Write($"route: stopped, {events.Count} key presses: {string.Join(" ", events.Select(e => $"{e.Key}:{e.Down}-{e.Up}"))}");
        return events;
    }
}
