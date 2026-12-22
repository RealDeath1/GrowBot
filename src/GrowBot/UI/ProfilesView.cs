using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using GrowBot.Core;

namespace GrowBot.UI;

/// <summary>Pick, name and delete grow rooms, and see each one's stats.</summary>
internal sealed class ProfilesView : UserControl
{
    readonly Farm _farm;
    readonly StackPanel _list = Ui.Column(8);
    readonly TextBox _name = new() { FontSize = 22, FontWeight = FontWeight.SemiBold, BorderThickness = new Thickness(1), Background = C.None };
    readonly TextBlock _summary = Ui.Label(size: 12, color: C.Muted);
    readonly ScrollViewer _stats = new();
    readonly Func<string, string, string, Task<bool>> _ask;

    public Profile? Picked { get; private set; }

    public ProfilesView(Farm farm, Action<Profile> open, Func<string, string, string, Task<bool>> ask)
    {
        (_farm, _ask) = (farm, ask);
        var fresh = Ui.Button("New profile", () =>
        {
            Pick(farm.NewProfile());
            _name.Focus();
            _name.SelectAll();
        });
        fresh.HorizontalAlignment = HorizontalAlignment.Stretch;
        var left = Ui.Card(Ui.Rows("Auto,*,Auto", Ui.Column(4, Ui.Label("Profiles", 18, bold: true), Ui.Label("Pick the grow room you're farming.", 12, C.Muted)),
            new ScrollViewer { Content = _list }.Margin(0, 14, 0, 14), fresh), new Thickness(16), "panel");
        left.Width = 290;

        _name.LostFocus += (_, _) => Rename();
        _name.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter) Rename();
        };
        var top = Ui.Column(4, _name.Margin(-8), _summary.Margin(4),
            Ui.Label("To change tables, upgrades or goals, open the profile and double-click a table or the board.", 11.5, C.Faint).Margin(4));
        var bar = Ui.Sides(Ui.Button("Delete profile", Delete, "quiet", height: 44), Ui.Button("Open this grow room", () =>
        {
            Rename();
            if (Picked is { } p) open(p);
        }, "go", 220, 44));
        var right = Ui.Card(Ui.Rows("Auto,*,Auto", top, _stats.Margin(0, 14, 0, 14), bar), new Thickness(20, 14), "panel");
        Content = Ui.Columns("Auto,16,*", left, new Panel(), right);
    }

    /// <summary>Shows a profile. The first time there is none, it makes one.</summary>
    public void Pick(Profile? p)
    {
        Picked = p is not null && _farm.Store.Profiles.Contains(p) ? p : _farm.Store.Profiles.FirstOrDefault() ?? _farm.NewProfile();
        _name.Text = Picked.Name;
        ShowSummary();
        ShowList();
        _stats.Content = new StatsView(_farm, Picked, Reset).Margin(0, 0, 14);
    }

    void ShowSummary()
    {
        var p = Picked!;
        var times = p.ActiveTables.Select(i => Math.Round(p.Tables[i].GrowMinutes(p.GrowMin))).ToList();
        _summary.Show(times.Count == 0 ? "No tables with bushes yet. Open it and double-click a table to set it up."
            : $"{p.Summary()}. Tables ready every {(times.Min() == times.Max() ? $"{times.Min()}" : $"{times.Min()} to {times.Max()}")} min. "
              + $"About {Fmt.Money(Math.Round(p.PerHour() / 1000) * 1000)} an hour.");
    }

    void ShowList()
    {
        _list.Children.Clear();
        foreach (var p in _farm.Store.Profiles)
        {
            var name = Ui.Label(p.Name, 14, bold: true);
            name.TextTrimming = TextTrimming.CharacterEllipsis;
            var card = Ui.Button(Ui.Column(4, name, Ui.Label(p.Summary(), 11.5, C.Muted),
                Ui.Label($"{Fmt.Money(p.TotalMoney)} made in {Fmt.Plural(p.TotalHarvests, "harvest")}", 11.5, C.Faint)).Margin(14, 10, 14, 10), () => Pick(p), "row");
            card.Look("on", p == Picked);
            _list.Children.Add(card);
        }
    }

    void Rename()
    {
        if (Picked is not { } p) return;
        var name = _name.Text?.Trim() ?? "";
        if (name == "") _name.Text = p.Name;
        if (name == "" || name == p.Name) return;
        p.Name = name;
        _farm.Save();
        _farm.Refresh();
        ShowList();
    }

    async void Delete()
    {
        if (Picked is not { } p || !await _ask("Delete profile", $"Delete \"{p.Name}\" with its stats and route? This can't be undone.", "Delete")) return;
        _farm.Delete(p);
        Pick(null);
        _farm.Refresh();
    }

    async void Reset()
    {
        if (Picked is not { } p || !await _ask("Reset stats", $"Clear all stats for \"{p.Name}\"? Timers are kept.", "Reset")) return;
        p.History.Clear();
        p.Sessions.Clear();
        (p.TotalHarvests, p.TotalMoney, p.TotalSeconds) = (0, 0, 0);
        _farm.Save();
        Pick(p);
    }
}

/// <summary>What a profile has made: totals, money per day, by table, by bush and the last runs.</summary>
internal sealed class StatsView : UserControl
{
    public StatsView(Farm farm, Profile p, Action reset)
    {
        var bags = p.History.Sum(h => h.BagCount);
        var days = DayTotals(p);
        var best = days.Max(d => d.Money);
        var hourly = p.TotalSeconds >= 60 ? p.TotalMoney / (p.TotalSeconds / 3600) : 0;
        var tiles = Ui.Columns("*,8,*,8,*,8,*,8,*",
            Tile("Money made", Fmt.Money(p.TotalMoney), best > 0 ? $"Best day {Fmt.Money(best)}" : "No harvests yet"), new Panel(),
            Tile("Times harvested", $"{p.TotalHarvests:#,0}", Fmt.Plural(p.Sessions.Count, "run")), new Panel(),
            Tile("Bags collected", $"{bags:#,0}", p.TotalHarvests > 0 ? $"{(double)bags / p.TotalHarvests:0.0} per harvest" : "-"), new Panel(),
            Tile("Time farmed", Fmt.Duration(p.TotalSeconds), "All runs together"), new Panel(),
            Tile("Average per hour", hourly > 0 ? Fmt.Money(Math.Round(hourly / 100) * 100) : "-", $"Planned {Fmt.Money(Math.Round(p.PerHour() / 1000) * 1000)}"));
        Content = Ui.Column(12, tiles, Card("Money per day, last 14 days", new DayChart(days)),
            Ui.Columns("*,12,*", Card("By table", ByTable(p)), new Panel(), Card("By bush rarity", ByRarity(p))),
            Card("Recent runs", Runs(p)),
            Ui.Sides(Ui.Label("Money is what the safe showed, or an estimate of 2 to 4 bags per bush when it couldn't be read.", 11, C.Faint),
                Ui.Button("Reset stats", reset, "quiet", height: 30)));
    }

    static Border Flat(Control child, Thickness padding) => new() { Background = C.Raised, CornerRadius = new CornerRadius(8), Padding = padding, Child = child };
    static Border Tile(string title, string value, string below) =>
        Flat(Ui.Column(3, Ui.Label(title, 11.5, C.Muted), Ui.Label(value, 19, bold: true), Ui.Label(below, 11, C.Faint)), new Thickness(14, 10));
    static Border Card(string title, Control body) => Flat(Ui.Column(10, Ui.Label(title, 14, bold: true), body), new Thickness(20, 14));

    internal static List<(DateTime Day, long Money, int Harvests)> DayTotals(Profile p)
    {
        var from = DateTime.Today.AddDays(-13);
        var by = p.History.Select(h => (Day: Clock.Local(h.Time).Date, h.Money)).Where(h => h.Day >= from).ToLookup(h => h.Day, h => h.Money);
        return [.. Enumerable.Range(0, 14).Select(i => from.AddDays(i)).Select(d => (d, by[d].Sum(), by[d].Count()))];
    }

    static Control ByTable(Profile p)
    {
        var totals = p.History.GroupBy(h => h.Table).ToDictionary(g => g.Key, g => (Times: g.Count(), Bags: g.Sum(h => h.BagCount), Money: g.Sum(h => h.Money)));
        var best = totals.Count > 1 ? totals.MaxBy(t => t.Value.Money).Key : -1;
        var grid = Ui.Column(5, Line("Table", "Harvests", "Bags", "Money", C.Faint, C.Faint));
        for (var i = 0; i < p.Tables.Count; i++)
        {
            if (!p.Tables[i].Owned && !totals.ContainsKey(i)) continue;
            var t = totals.GetValueOrDefault(i);
            grid.Children.Add(Line($"Table {i + 1}{(i == best ? "  best" : "")}", $"{t.Times}", $"{t.Bags:#,0}", Fmt.Money(t.Money), i == best ? C.Leaf : C.Text, C.Text));
        }
        return grid;

        static Grid Line(string a, string b, string c, string d, IBrush first, IBrush rest) => Ui.Columns("*,64,64,100", Ui.Label(a, 12, first),
            Ui.Label(b, 12, rest).Right(), Ui.Label(c, 12, rest).Right(), Ui.Label(d, 12, rest).Right());
    }

    static Control ByRarity(Profile p)
    {
        var bags = Game.Rarities.ToDictionary(r => r, r => p.History.Sum(h => h.Bags.GetValueOrDefault(r)));
        var most = Math.Max(1, Game.Rarities.Max(r => (double)bags[r] * Game.BagPrice[r]));
        var col = Ui.Column(6);
        foreach (var r in Game.Rarities)
        {
            col.Children.Add(Ui.Sides(Ui.Label(r, 13, bold: true), Ui.Label($"{bags[r]:#,0} bags   {Fmt.Money((double)bags[r] * Game.BagPrice[r])}", 12, C.Muted)));
            col.Children.Add(new ProgressBar { Maximum = most, Value = (double)bags[r] * Game.BagPrice[r], Foreground = C.Rarity(r), Height = 8 }.Margin(0, 0, 0, 4));
        }
        if (bags.Values.Sum() == 0) col.Children.Add(Ui.Label("Filled in after your first harvest.", 12, C.Muted));
        return col;
    }

    static Control Runs(Profile p)
    {
        if (p.Sessions.Count == 0) return Ui.Label("No finished runs yet.", 12, C.Muted);
        var col = Ui.Column(6);
        foreach (var run in p.Sessions.TakeLast(7).Reverse())
            col.Children.Add(Ui.Columns("*,Auto,110", Ui.Label($"{Clock.Local(run.Start):ddd dd MMM, HH:mm}", 12),
                Ui.Label($"{Fmt.Duration(run.End - run.Start)}   {Fmt.Plural(run.Harvests, "harvest")}", 11.5, C.Faint), Ui.Label(Fmt.Money(run.Money), 12, bold: true).Right()));
        return col;
    }

    /// <summary>One bar per day. Point at a bar for its details.</summary>
    sealed class DayChart : Control
    {
        static readonly Typeface Face = new("fonts:Inter#Inter");
        const double Left = 56, Top = 12, Bottom = 26;
        readonly List<(DateTime Day, long Money, int Harvests)> _days;
        int _over = -1;

        public DayChart(List<(DateTime, long, int)> days)
        {
            (_days, Height) = (days, 180);
            PointerMoved += (_, e) => Point((int)Math.Floor((e.GetPosition(this).X - Left) / Slot));
            PointerExited += (_, _) => Point(-1);
        }

        double Slot => Math.Max(1, (Bounds.Width - Left - 8) / _days.Count);

        void Point(int i)
        {
            if (i == _over) return;
            _over = i;
            InvalidateVisual();
        }

        static FormattedText T(string text, IBrush color, double size = 11) =>
            new(text, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, Face, size, color);

        static string Short(double v) => v >= 1e6 ? $"${v / 1e6:0.##}M" : v >= 1e3 ? $"${v / 1e3:0.##}k" : $"${v:0}";

        public override void Render(DrawingContext g)
        {
            g.FillRectangle(Brushes.Transparent, new Rect(Bounds.Size));
            var top = _days.Max(d => d.Money);
            if (top <= 0)
            {
                var none = T("No harvests in the last 14 days yet. Start farming to fill this in.", C.Muted, 12);
                g.DrawText(none, new Point((Bounds.Width - none.Width) / 2, (Bounds.Height - none.Height) / 2));
                return;
            }
            var unit = Math.Pow(10, Math.Floor(Math.Log10(top)));
            var max = ((double[])[1, 2, 4, 5, 8, 10]).Select(m => m * unit).First(m => m >= top);
            double height = Bounds.Height - Top - Bottom, foot = Top + height;
            for (var k = 0; k <= 4; k++)
            {
                var y = Math.Round(foot - height * k / 4) + 0.5;
                g.DrawLine(new Pen(k == 0 ? C.Faint : C.Line), new Point(Left, y), new Point(Bounds.Width - 8, y));
                var label = T(Short(max * k / 4), C.Muted);
                g.DrawText(label, new Point(Left - 8 - label.Width, y - label.Height / 2));
            }
            var wide = Math.Min(36, Slot * 0.6);
            for (var i = 0; i < _days.Count; i++)
            {
                var x = Left + Slot * (i + 0.5);
                if (i % 2 == 1)
                {
                    var label = T(i == _days.Count - 1 ? "Today" : $"{_days[i].Day:dd MMM}", C.Muted);
                    g.DrawText(label, new Point(x - label.Width / 2, foot + 8));
                }
                if (_days[i].Money <= 0) continue;
                var tall = Math.Max(2, height * _days[i].Money / max);
                var r = Math.Min(4, tall / 2);
                g.DrawRectangle(i == _over ? C.GrowHover : C.Grow, null, new RoundedRect(new Rect(x - wide / 2, foot - tall, wide, tall), r, r, 0, 0));
            }
            if (_over < 0 || _over >= _days.Count) return;
            var day = _days[_over];
            var tip = T($"{day.Day:dddd d MMMM}\n{Fmt.Money(day.Money)} from {Fmt.Plural(day.Harvests, "harvest")}", C.Text, 12);
            var box = new Rect(Math.Clamp(Left + Slot * (_over + 0.5) - tip.Width / 2 - 10, 4, Math.Max(4, Bounds.Width - tip.Width - 24)), 4, tip.Width + 20, tip.Height + 14);
            g.DrawRectangle(C.Surface, new Pen(C.Line), box, 6, 6);
            g.DrawText(tip, new Point(box.X + 10, box.Y + 7));
        }
    }
}
