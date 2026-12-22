using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using GrowBot.Core;

namespace GrowBot.UI;

/// <summary>Sets up one table like it is in the game.</summary>
internal sealed class TableDialog : Dialog
{
    public TableDialog(Farm farm, int index) : base($"Table {index + 1}")
    {
        var p = farm.Current!;
        var t = p.Tables[index];
        var work = new Table
        {
            Owned = true, // opening a table means you have it; switch it off to remove it
            Bushes = t.BushCount == 0 ? Table.FreshBushes() : new(t.Bushes), Upgrades = [.. t.Upgrades], GrowOverride = t.GrowOverride,
        };
        var info = Ui.Label(color: C.Muted, size: 12);
        var update = () => { };

        var bushes = Ui.Column(4);
        foreach (var r in Game.Rarities)
        {
            var count = Ui.Label(size: 15, bold: true);
            (count.Width, count.TextAlignment) = (34, TextAlignment.Center);
            void Bump(int d)
            {
                work.Bump(r, d);
                update();
            }
            var minus = Ui.Button("−", () => Bump(-1), "step");
            var plus = Ui.Button("+", () => Bump(1), "step");
            var dot = new Avalonia.Controls.Shapes.Ellipse { Width = 9, Height = 9, Fill = C.Rarity(r), VerticalAlignment = VerticalAlignment.Center };
            bushes.Children.Add(Ui.Sides(Ui.Row(8, dot, Ui.Label(r)), Ui.Row(0, minus, count, plus)));
            update += () =>
            {
                count.Show($"{work.Count(r)}");
                (minus.IsEnabled, plus.IsEnabled) = (work.Count(r) > 0, work.BushCount < Game.BushesPerTable);
            };
        }

        var upgrades = Ui.Row(6);
        foreach (var (name, bonus) in Game.Upgrades)
        {
            var chip = Ui.Button($"{name}  +{bonus * 100:0}%", () =>
            {
                work.Toggle(name);
                update();
            }, "chip");
            update += () => chip.Look("on", work.Has(name));
            upgrades.Children.Add(chip);
        }

        var minutes = Ui.Box(work.GrowOverride > 0 ? $"{work.GrowOverride:0.##}" : "", 70);
        minutes.TextChanged += (_, _) =>
        {
            work.GrowOverride = string.IsNullOrWhiteSpace(minutes.Text) ? 0 : Math.Max(0, Fmt.Number(minutes.Text) ?? 0);
            update();
        };
        update += () =>
        {
            minutes.PlaceholderText = $"{work.WorkedOutMinutes(p.GrowMin):0}";
            info.Show(!work.Active ? "No bushes: this table is skipped."
                : $"{Fmt.Plural(work.BushCount, "bush").Replace("bushs", "bushes")}, ready every {work.GrowMinutes(p.GrowMin):0} min, about {Fmt.Money(work.Value())} a harvest.");
        };
        update();

        var owned = Ui.Switch(true);
        var body = Ui.Column(12,
            Ui.Row(10, owned, Ui.Label("I own this table"), Ui.Label(t.Owned ? "" : "New table: it starts with 6 Uncommon bushes.", 11.5, C.Faint)),
            Ui.Card(Ui.Column(10, Ui.Label("Bushes", bold: true), bushes, Ui.Label("Upgrades", bold: true).Margin(0, 6), upgrades,
                Ui.Row(8, Ui.Label("Grows in"), minutes, Ui.Label("min. Leave empty to work it out from the upgrades.", 11.5, C.Faint)).Margin(0, 6)),
                new Thickness(16, 14)),
            info);

        Fill($"Table {index + 1}", "Set it up like it is in game.", body, Buttons(Ui.Button("Cancel", Close, "quiet"), Ui.Button("Save", () =>
        {
            if (owned.On() != t.Owned) t.ReadyAt = null;
            (t.Owned, t.Bushes, t.Upgrades, t.GrowOverride) = (owned.On(), work.Bushes, work.Upgrades, work.GrowOverride);
            if (!t.Active) t.ReadyAt = null;
            farm.SetupChanged();
            Close();
        }, "go")));
        MinWidth = 460;
    }
}

/// <summary>Copies the timers from the game.</summary>
internal sealed class TimersDialog : Dialog
{
    public TimersDialog(Farm farm) : base("Table timers")
    {
        var p = farm.Current!;
        var now = Clock.Now;
        var form = new Form();
        var boxes = new List<(int Table, double Was, TextBox Box)>();
        foreach (var i in p.ActiveTables)
        {
            var left = Math.Round(p.Tables[i].SecondsLeft(now) / 60);
            var box = Ui.Box($"{left:0}", 80);
            boxes.Add((i, left, box));
            form.Add($"Table {i + 1}", box, $"min   (full grow {p.Tables[i].GrowMinutes(p.GrowMin):0} min)");
        }
        var error = Ui.Label(color: C.Stop, size: 12);

        void Apply(bool allReady)
        {
            var typed = boxes.Select(b => (b.Table, b.Was, Minutes: allReady ? 0 : Fmt.Number(b.Box.Text))).ToList();
            if (typed.FirstOrDefault(x => x.Minutes is null or < 0) is { Minutes: null or < 0 } bad)
            {
                error.Show($"Table {bad.Table + 1}: minutes must be a number.");
                return;
            }
            foreach (var (table, was, minutes) in typed)
                if (allReady || minutes != was) // one you didn't touch keeps its seconds
                    p.Tables[table].ReadyAt = minutes == 0 ? null : Clock.Now + minutes * 60;
            farm.SetupChanged();
            Close();
        }

        Fill("Table timers", "Type the minutes left that the game shows on each table.\n0 means it's ready now.", Ui.Column(8, form, error),
            Buttons(Ui.Button("All ready now", () => Apply(true)), Ui.Button("Save timers", () => Apply(false), "go")));
    }
}
