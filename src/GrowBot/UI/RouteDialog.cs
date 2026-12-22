using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using GrowBot.Core;

namespace GrowBot.UI;

/// <summary>Records the walk around the grow room, and tests it.</summary>
internal sealed class RouteDialog : Dialog
{
    readonly Farm _farm;
    readonly Profile _profile;
    readonly TextBlock _status = Ui.Wrapped("", 13, width: 380), _below = Ui.Label(size: 11.5, color: C.Faint);
    RouteRecorder? _recorder;
    Engine? _test;

    Settings Settings => _farm.Settings;
    string KeyName => Settings.InteractKey.ToUpperInvariant();

    public RouteDialog(Farm farm) : base("Route")
    {
        (_farm, _profile) = (farm, farm.Current!);
        var stops = _profile.Stops(Settings.UseSafe).Select(s => char.ToUpper(Game.StopName(s)[0]) + Game.StopName(s)[1..]);
        var tables = Fmt.Plural(_profile.ActiveTables.Count, "table");
        var steps = "Walk the whole round once and GrowBot copies it. Your route for this profile:\n"
            + $"Structure Plan board  ›  {string.Join("  ›  ", stops)}  ›  board\n\n"
            + "1.  In Rob Run, stand at the Structure Plan board so it shows Modification [E].\n"
            + "2.  Press Record route below, click into the game and press F7.\n"
            + $"3.  Walk to each stop in that order with W A S D. At each one, tap {KeyName} once.\n"
            + "4.  Walk back to the board and press F7.\n\n"
            + $"You don't need to wait at the tables: GrowBot holds {KeyName} for the harvest time itself.\n"
            + "Don't touch the mouse while recording, so the camera stays the same.";

        var record = Ui.Button("Record route", Record);
        var test = Ui.Button("Test", Test, "quiet");
        record.IsEnabled = test.IsEnabled = farm.Machine.CanPlay;
        var body = Ui.Column(12,
            Ui.Card(Ui.Columns("*,Auto", _status, Ui.Row(6, record, test)), new Thickness(16, 14)),
            Ui.Row(6, Ui.Button($"Save as default for {tables}", SaveDefault, "quiet"), Ui.Button("Use the default instead", ForgetOwn, "quiet"), _below));
        Fill("Route", steps, body, Buttons(Ui.Button("Done", Close, "go")));
        MinWidth = 640;
        Closed += (_, _) =>
        {
            _recorder?.Cancel();
            _test?.Stop();
        };
        Describe();
        if (!farm.Machine.CanPlay) _below.Show("Recording a route only works on Windows.", C.Amber);
    }

    void Say(string text, IBrush color)
    {
        _status.Show(text, color);
        Log.Write($"route window: {text}");
    }

    void Describe()
    {
        var (route, from) = Routes.For(_profile, Settings);
        if (route.Count == 0)
        {
            Say("Not recorded yet.", C.Amber);
            return;
        }
        var need = _profile.Stops(Settings.UseSafe).Count;
        var (walks, stops) = Routes.Split(route, Settings.InteractKey);
        if (stops != need) Say($"Recorded {Fmt.Plural(stops, "stop")}, but this route needs {need}. Record it again.", C.Stop);
        else Say($"{(from == Routes.Source.Own ? "Recorded" : "Using your saved default route")}: {Fmt.Plural(need, "stop")}, {walks.Sum(Routes.Length):0} s of walking.", C.Leaf);
    }

    async void Record()
    {
        if (_recorder is not null || _test is { Running: true }) return;
        Say("Ready. Click into Rob Run, stand at the board and press F7 to start recording.", C.Grow);
        _recorder = new RouteRecorder(["w", "a", "s", "d", Settings.InteractKey], _farm.Machine.KeyDown);
        var recording = _recorder.Start();
        while (!recording.IsCompleted)
        {
            await Task.WhenAny(recording, Task.Delay(100));
            if (_recorder.Recording && !recording.IsCompleted)
                _status.Show($"Recording. Walk the route, tap {KeyName} at each stop, and press F7 again back at the board.", C.Leaf);
        }
        var events = await recording;
        _recorder = null;
        if (!IsVisible) return;
        if (events.Count == 0)
        {
            Say("Nothing recorded. Try again.", C.Stop);
            return;
        }
        _profile.Paths[Profile.RouteKey] = events;
        _farm.Save();
        Describe();
    }

    void Test()
    {
        if (_recorder is not null || _test is { Running: true }) return;
        if (!Routes.Works(_profile, Settings)) Say("Record a working route first.", C.Amber);
        else if (!_farm.Live) Say("Turn on Send real keys in Settings to test.", C.Amber);
        else
        {
            Say("Click into Rob Run. Walking the route in 3 s, without harvesting.", C.Grow);
            _test = new Engine(_profile, Settings, _farm.Machine, _farm.Screen, _farm.Machine.LiveInput(Settings), new Quiet());
            _test.StartRouteTest(ok => Avalonia.Threading.Dispatcher.UIThread.Post(() =>
                Say(ok ? "Test done. Are you back at the board?" : "Test stopped.", ok ? C.Leaf : C.Stop)));
        }
    }

    void SaveDefault()
    {
        var (route, from) = Routes.For(_profile, Settings);
        if (from != Routes.Source.Own || !Routes.Works(_profile, Settings))
        {
            _below.Show("Record a working route first.", C.Stop);
            return;
        }
        Settings.RoutePresets[Routes.PresetKey(_profile, Settings)] = [.. route];
        _farm.Save();
        _below.Show("Saved for every profile without its own route.", C.Leaf);
    }

    void ForgetOwn()
    {
        _profile.Paths.Remove(Profile.RouteKey);
        _farm.Save();
        Describe();
    }

    /// <summary>A route test shows nothing on the map.</summary>
    sealed class Quiet : IBotWatcher
    {
        public void State(string text, BotState state) { }
        public void Walking(int from, int to, double done) { }
        public void Arrived(int stop) { }
        public void Harvesting(int table, bool on) { }
        public void SafeBusy(bool on) { }
        public void WaitingForGame() { }
        public void Harvested(int table, long money, Dictionary<string, int> bags) { }
        public void Deposited(long? total, long? gained, SafeLook? look, IReadOnlyList<(int Table, long Money)> trip) { }
        public void TripDone(IReadOnlyList<(int Table, long Money)> trip) { }
        public void BagsFull() { }
        public void Finished(EndReason reason, bool atBoard) { }
    }
}
