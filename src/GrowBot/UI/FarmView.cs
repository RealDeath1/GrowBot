using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Shapes;
using Avalonia.Layout;
using Avalonia.Media;
using GrowBot.Core;

namespace GrowBot.UI;

/// <summary>The farming page: four numbers, the room, and a list of the tables.</summary>
internal sealed class FarmView : UserControl
{
    sealed record TableRow(Button Button, TextBlock Badge, TextBlock Name, TextBlock Status, Rectangle[] Dots, (string Name, Border Box, TextBlock Text)[] Upgrades);

    readonly Farm _farm;
    readonly (TextBlock Value, TextBlock Below)[] _numbers = new (TextBlock, TextBlock)[4];
    readonly TableRow[] _rows;
    readonly TextBlock _ready = Ui.Label(size: 12), _owned = Ui.Label(size: 12, color: C.Muted), _status = Ui.Label(), _event = Ui.Label(size: 11.5, color: C.Faint);
    readonly Ellipse _dot = new() { Width = 9, Height = 9, VerticalAlignment = VerticalAlignment.Center };
    readonly Button _start, _timers, _route;
    string _startLook = "";

    public RoomMap Map { get; }

    public FarmView(Farm farm, Action<int> open, Action startStop, Action timers, Action route, Action overlay)
    {
        _farm = farm;
        Map = new RoomMap(farm.Room);
        Map.Opened += open;

        var cards = Ui.Columns("*,12,*,12,*,12,*",
            NumberCard(0, "Next harvest", "clock", C.Leaf), new Panel(), NumberCard(1, "Times harvested", "harvest"), new Panel(),
            NumberCard(2, "Money made", "dollar"), new Panel(), NumberCard(3, "Time running", "stopwatch"));

        _route = Ui.Button(Ui.WithIcon("route", "Route", 15), route, height: 34);
        var head = Ui.Columns("*,Auto",
            Ui.Column(3, Ui.Label("Grow room", 19, bold: true), Hint("Double-click a table to set it up, the safe to look inside, the board for settings")),
            Ui.Row(8, _ready.Margin(12, 0, 8), Ui.Button(Ui.WithIcon("layers", "Overlay", 15), overlay, "outline", height: 34), _route));
        _status.TextTrimming = TextTrimming.CharacterEllipsis;
        var foot = Ui.Column(6, Ui.Columns("Auto,*", _dot.Margin(2, 0, 10), _status), _event.Margin(21));
        var room = Ui.Card(Ui.Rows("Auto,*,Auto", head.Margin(18, 14, 18), Map.Margin(10, 8, 10, 4), foot.Margin(18, 4, 18, 12)), default, "panel");

        _rows = [.. Enumerable.Range(0, Game.MaxTables).Select(i => Row(i, open))];
        var list = Ui.Column(6);
        list.Children.AddRange(_rows.Select(r => r.Button));
        _timers = Ui.Button(Ui.WithIcon("clock", "Set timers", 15), timers, height: 42);
        _start = Ui.Button("", startStop, "go", height: 50);
        (_timers.HorizontalAlignment, _start.HorizontalAlignment, _start.FontSize) = (HorizontalAlignment.Stretch, HorizontalAlignment.Stretch, 14);
        _timers.HorizontalContentAlignment = HorizontalAlignment.Left;
        var tables = Ui.Card(Ui.Rows("Auto,*,Auto", Ui.Sides(Ui.Label("Tables", 19, bold: true), _owned),
            new ScrollViewer { Content = list }.Margin(0, 12, 0, 8), Ui.Column(8, _timers, _start)), new Thickness(16), "panel");
        tables.Width = 300;

        Content = Ui.Rows("Auto,*,Auto", cards, Ui.Columns("*,14,Auto", room, new Panel(), tables).Margin(0, 14),
            Ui.Label("F6 Overlay     F7 Record route     F8 Start / Stop", 11, C.Faint).Right().Margin(0, 10));
    }

    static TextBlock Hint(string text)
    {
        var hint = Ui.Label(text, 12, C.Muted);
        hint.TextTrimming = TextTrimming.CharacterEllipsis;
        return hint;
    }

    Border NumberCard(int i, string title, string icon, IBrush? color = null)
    {
        _numbers[i] = (Ui.Label("", 30, color, bold: true), Ui.Label("", 11.5, C.Faint));
        var tile = new Border { Background = C.Raised, CornerRadius = new CornerRadius(6), Padding = new Thickness(7), Child = new Icon(icon, 16, color ?? C.Muted) };
        return Ui.Card(Ui.Column(4, Ui.Sides(Ui.Label(title, 13, C.Muted), tile), _numbers[i].Value, _numbers[i].Below), new Thickness(16, 12, 12, 12));
    }

    static TableRow Row(int i, Action<int> open)
    {
        TextBlock badge = Ui.Label($"T{i + 1}", 12, bold: true), name = Ui.Label($"Table {i + 1}", 13, bold: true), status = Ui.Label(size: 11.5);
        badge.HorizontalAlignment = HorizontalAlignment.Center;
        var dots = Enumerable.Range(0, Game.BushesPerTable).Select(_ => new Rectangle { Width = 8, Height = 8, RadiusX = 1.5, RadiusY = 1.5 }).ToArray();
        var ups = new[] { (Game.Fan, "F"), (Game.Pump, "P"), (Game.Uv, "UV") }.Select(u =>
        {
            var text = Ui.Label(u.Item2, 9.5, bold: true);
            text.HorizontalAlignment = HorizontalAlignment.Center;
            return (u.Item1, new Border { Width = 23, Height = 16, CornerRadius = new CornerRadius(3), Child = text }, text);
        }).ToArray();
        var content = Ui.Columns("Auto,*",
            new Border { Width = 34, Height = 34, CornerRadius = new CornerRadius(6), Background = C.Bg, Child = badge }.Margin(10, 0, 10),
            Ui.Column(5, Ui.Sides(name, status), Ui.Sides(Ui.Row(4, dots), Ui.Row(2, [.. ups.Select(u => u.Item2)]))).Margin(0, 8, 10, 8));
        return new TableRow(Ui.Button(content, () => open(i), "row", height: 56), badge, name, status, dots, ups);
    }

    /// <summary>Shows the latest numbers. Cheap: text that didn't change isn't touched.</summary>
    public void Refresh()
    {
        if (_farm.Current is not { } p) return;
        var n = _farm.Numbers(p);
        foreach (var (label, now) in _numbers.Zip([n.Ready, n.Harvests, n.Money, n.Time]))
        {
            label.Value.Show(now.Value);
            label.Below.Show(now.Below);
        }
        var time = Clock.Now;
        var active = p.ActiveTables;
        var ready = active.Count(i => p.Tables[i].IsReady(time));
        _ready.Show(active.Count > 0 ? $"●  {ready} of {active.Count} ready" : "", ready > 0 ? C.Leaf : C.Muted);
        _owned.Show($"{p.Tables.Count(t => t.Owned)} / {Game.MaxTables} owned");
        for (var i = 0; i < _rows.Length; i++) RefreshRow(_rows[i], p.Tables[i], _farm.Room.Harvesting.Contains(i), time);

        _status.Show(_farm.StatusText);
        _dot.Fill = C.State(_farm.Status);
        _event.Show(_farm.LastEvent);
        _timers.IsEnabled = _route.IsEnabled = !_farm.Running;
        var (look, icon, text) = _farm.Paused ? ("resume", "play", "Continue  F8") : _farm.Running ? ("halt", "stop", "Stop  F8") : ("go", "play", "Start  F8");
        if (look == _startLook) return;
        _startLook = look;
        _start.Content = Ui.WithIcon(icon, text, 14, 10);
        foreach (var c in (string[])["go", "halt", "resume"]) _start.Look(c, c == look);
    }

    static void RefreshRow(TableRow row, Table t, bool harvesting, double now)
    {
        var (text, color) = !t.Owned ? ("Not owned", C.Faint) : !t.Active ? ("Empty", C.Faint) : harvesting ? ("Harvesting", C.Amber)
            : t.IsReady(now) ? ("Ready", C.Leaf) : (Fmt.Duration(t.SecondsLeft(now)), C.Grow);
        row.Status.Show(text, color);
        row.Name.Foreground = row.Badge.Foreground = t.Owned ? C.Text : C.Faint;
        var plants = t.Owned ? t.Plants().ToList() : [];
        for (var j = 0; j < row.Dots.Length; j++) row.Dots[j].Fill = j < plants.Count ? C.Rarity(plants[j]) : C.Line;
        foreach (var (name, box, label) in row.Upgrades)
        {
            var on = t.Owned && t.Has(name);
            (box.Background, label.Foreground) = on ? (C.LeafDark, C.Leaf) : (C.None, C.Line);
        }
    }
}
