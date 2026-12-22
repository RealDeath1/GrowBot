using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using GrowBot.Core;

namespace GrowBot.UI;

/// <summary>All settings, on four pages. Nothing changes until Save.</summary>
internal sealed class SettingsDialog : Dialog
{
    static readonly string[] Levels = ["Off", "Light", "Full"];

    readonly Farm _farm;
    readonly TextBlock _error = Ui.Label(size: 12, color: C.Stop);
    readonly Dictionary<string, Control> _pages = [];
    readonly Panel _shown = new();
    readonly List<Func<string?>> _checks = [];  // each reads its boxes; the text is what's wrong
    readonly List<Action> _saves = [];

    Settings S => _farm.Settings;
    static string Digits(string? s) => string.Concat((s ?? "").Where(char.IsAsciiDigit));

    public SettingsDialog(Farm farm, Action<TextBlock> checkUpdates, Action overlayChanged) : base("Settings")
    {
        _farm = farm;
        _pages["Game"] = GamePage(checkUpdates);
        if (farm.Current is { } p) _pages["Goals"] = GoalsPage(p);
        _pages["Alerts"] = AlertsPage();
        _pages["Overlay"] = OverlayPage(overlayChanged);
        foreach (var page in _pages.Values) _shown.Children.Add(page); // all stay in place, so the window keeps one size
        ShowPage("Game");
        Fill("Settings", null, Ui.Column(12, _shown, Ui.Rule()),
            Ui.Sides(_error, Ui.Row(8, Ui.Button("Cancel", Close, "quiet"), Ui.Button("Save", SaveAll, "go"))),
            Ui.Segments([.. _pages.Keys], "Game", ShowPage));
    }

    void ShowPage(string name)
    {
        foreach (var (key, page) in _pages) (page.Opacity, page.IsHitTestVisible, page.IsEnabled) = key == name ? (1, true, true) : (0, false, false);
    }

    void SaveAll()
    {
        if (_checks.Select(c => c()).FirstOrDefault(e => e is not null) is { } wrong)
        {
            _error.Show(wrong);
            return;
        }
        foreach (var save in _saves) save();
        _farm.Save();
        _farm.Refresh();
        Log.Write($"settings saved: live {S.Live}, window '{S.GameTitle}', key {S.InteractKey}, harvest {S.HarvestSeconds}s, safe {S.UseSafe}, lock mouse {S.LockMouse}, move '{S.MoveKey}', humanize {S.Humanize}");
        Close();
    }

    /// <summary>Counts down while you click into the game.</summary>
    static async Task CountDown(TextBlock note, string text)
    {
        for (var n = 3; n > 0; n--)
        {
            note.Show($"{text} {n}", C.Amber);
            await Task.Delay(1000);
        }
    }

    // -- Game ----------------------------------------------------------------------

    StackPanel GamePage(Action<TextBlock> checkUpdates)
    {
        var can = _farm.Machine.CanPlay;
        var form = new Form();
        var live = Ui.Switch(S.Live && can);
        live.IsEnabled = can;
        form.Add("Send real keys", live, can ? "Off is test mode: everything runs, but no keys are pressed." : "Live keys only work on Windows.");

        var title = Ui.Box(S.GameTitle, 180);
        TextBlock titleNote = null!;
        var findTitle = Ui.Button("Detect", async () =>
        {
            await CountDown(titleNote, "Click into Rob Run now...");
            var found = _farm.Machine.FrontTitle();
            if (found != "") title.Text = found[..Math.Min(40, found.Length)];
            titleNote.Show(found != "" ? $"Found: {title.Text}" : "Couldn't read a window title. Type it instead.", found != "" ? C.Leaf : C.Stop);
        });
        findTitle.IsEnabled = can;
        titleNote = form.Add("Game window", Ui.Row(8, title, findTitle), "Part of the game's window title. Keys are only sent while it's in front.");

        var key = Ui.Box(S.InteractKey, 70);
        form.Add("Harvest key", key, "The key you hold at a table to harvest.");
        var seconds = Ui.Box($"{S.HarvestSeconds:0.##}", 70);
        form.Add("Harvest time", seconds, "Seconds the harvest bar takes. GrowBot holds a little longer.");
        var safe = Ui.Switch(S.UseSafe);
        form.Add("Use the safe", safe, "After each harvest round, put the bags in the safe, then go back to the board.");
        var mouse = Ui.Switch(S.LockMouse);
        form.Add("Lock mouse", mouse, "While farming, a bumped mouse can't turn the camera. F8 or Alt+Tab gives it back.");
        var level = Levels.FirstOrDefault(l => l.Equals(S.Humanize, StringComparison.OrdinalIgnoreCase)) ?? "Light";
        form.Add("Humanize", Ui.Segments(Levels, level, l => level = l),
            "Off: exact. Light: random pauses and jumps in place. Full: also side steps, overshoots and camera looks.");

        TextBlock safeNote = null!;
        var check = Ui.Button("Check", async () =>
        {
            await CountDown(safeNote, "Click into Rob Run with the safe open...");
            var p = _farm.Current;
            var (ok, message, money, look) = await Task.Run(() => _farm.Screen.CheckSafe(_farm.Machine.FrontArea(), p));
            if (p is not null && money is { } m) p.SafeMoney = m;
            if (p is not null) look?.SaveTo(p);
            _farm.Save();
            safeNote.Show(message, ok ? C.Leaf : C.Stop);
        }).Left();
        check.IsEnabled = can;
        safeNote = form.Add("Safe screen", check, "Open the safe in game, then press Check. Nothing is clicked.");

        var move = new ComboBox { ItemsSource = MoveKeys.Choices, IsEditable = true, Text = S.MoveKey, Width = 230 };
        TextBlock moveNote = null!;
        var findMove = Ui.Button("Detect", async () =>
        {
            moveNote.Show("Press the key or mouse button you use to move items...", C.Amber);
            var before = Keys.AllDown(); // whatever is down right now doesn't count
            for (var i = 0; i < 200; i++)
            {
                await Task.Delay(40);
                var down = Keys.AllDown();
                before.IntersectWith(down);
                if (down.Except(before).Order().Cast<int?>().FirstOrDefault() is not { } vk) continue;
                move.Text = Keys.Label(vk);
                moveNote.Show($"Set to {move.Text}. Press Save to keep it.", C.Leaf);
                return;
            }
            moveNote.Show("Nothing pressed. Press Detect to try again.", C.Stop);
        });
        findMove.IsEnabled = can;
        moveNote = form.Add("Move items key", Ui.Row(8, move, findMove), "The button you hold while hovering items to move them. Press Detect to set it.");

        var auto = Ui.Switch(S.AutoUpdate);
        var updateNote = Ui.Label(size: 11.5, color: C.Faint);
        var update = Ui.Card(Ui.Columns("Auto,Auto,Auto,*,Auto", Ui.Label($"GrowBot {AppInfo.Version}", bold: true).Margin(0, 0, 16), auto.Margin(0, 0, 8),
            Ui.Label("Check for updates", 12, C.Muted), updateNote.Right().Margin(12, 0, 12), Ui.Button("Check now", () => checkUpdates(updateNote))), new Thickness(14, 8));

        double? harvest = null;
        _checks.Add(() =>
        {
            harvest = Fmt.Number(seconds.Text);
            var k = key.Text?.Trim() ?? "";
            if (k.Length != 1 || char.IsControl(k[0])) return "Harvest key: type one key, like e.";
            if (harvest is not (>= 0.5 and <= 60)) return "Harvest time: type the seconds, from 0.5 to 60.";
            if (string.IsNullOrWhiteSpace(title.Text)) return "Game window: type part of the title, like Rob Run.";
            return Keys.ValidMoveKey(move.Text?.Trim() ?? "") ? null : "Move items key: pick one from the list, or type one key like shift or f.";
        });
        _saves.Add(() =>
        {
            (S.Live, S.GameTitle, S.InteractKey, S.HarvestSeconds) = (live.On() && can, title.Text!.Trim(), key.Text!.Trim().ToLowerInvariant(), harvest!.Value);
            (S.UseSafe, S.LockMouse, S.Humanize, S.MoveKey, S.AutoUpdate) = (safe.On(), mouse.On(), level.ToLowerInvariant(), move.Text!.Trim(), auto.On());
        });
        return Ui.Column(12, Ui.Label("Keys, timing and how GrowBot reads the game.", 12, C.Muted), form, update);
    }

    // -- Goals -----------------------------------------------------------------------

    StackPanel GoalsPage(Profile p)
    {
        var form = new Form();
        var hours = Ui.Box(p.StopAfterHours > 0 ? $"{p.StopAfterHours:0.##}" : "", 120, "No limit");
        var goal = Ui.Box(p.MoneyGoal > 0 ? $"{p.MoneyGoal:#,0}" : "", 120, "Off");
        var bags = Ui.Box(p.BagSpace > 0 ? $"{p.BagSpace}" : "", 120, "Off");
        form.Add("Stop after", hours, "Hours. Leave empty to run forever.");
        form.Add("Money goal", goal, "Stops once a run has made this much, like 500k. Empty is off.");
        form.Add("Bag space", bags, "Waits for you when you carry this many bags. Empty is off.");
        double?[] values = [];
        _checks.Add(() =>
        {
            values = [string.IsNullOrWhiteSpace(hours.Text) ? 0 : Fmt.Number(hours.Text), Fmt.Amount(goal.Text), Fmt.Amount(bags.Text)];
            return values.Any(v => v is null or < 0) ? "Goals must be numbers, like 6, 500k or 40. Leave empty for no limit." : null;
        });
        _saves.Add(() => (p.StopAfterHours, p.MoneyGoal, p.BagSpace) = (Math.Round(values[0]!.Value, 2), (long)values[1]!.Value, (int)Math.Min(100_000, values[2]!.Value)));
        return Ui.Column(12, Ui.Label($"When the {p.Name} profile should stop or wait for you.", 12, C.Muted), form);
    }

    // -- Alerts ----------------------------------------------------------------------

    StackPanel AlertsPage()
    {
        var form = new Form();
        var url = Ui.Box(S.Webhook, 290, "https://discord.com/api/webhooks/...");
        var who = Ui.Box(S.AlertName, 200, _farm.Alerts.Who);
        var user = Ui.Box(S.PingUser, 200, "User ID");
        var role = Ui.Box(S.PingRole, 200, "Role ID");
        form.Add("Webhook link", url, "Discord: Server settings, Integrations, Webhooks, New webhook, Copy URL.");
        form.Add("Your name", who, "Read from the bar at the bottom left of Rob Run. Used only if that fails.");
        form.Add("Your user ID", user, "Pinged when your plants are ready. Discord: Developer Mode on, right-click your name, Copy User ID.");
        form.Add("Role to ping", role, "Pinged when you're downed or your bags are full.");

        var result = Ui.Label(size: 12, color: C.Muted);
        var test = Ui.Button("Send test", async () =>
        {
            result.Show("Sending...", C.Muted);
            var error = await _farm.Alerts.Post(url.Text ?? "", "GrowBot test", "Alerts are working. You'll get messages like this while farming.", Mood.Info);
            result.Show(error ?? "Sent. Check your phone.", error is null ? C.Leaf : C.Stop);
        });

        var kinds = new Grid { ColumnDefinitions = new ColumnDefinitions("200,90,90"), HorizontalAlignment = HorizontalAlignment.Left };
        void Cell(Control c, int row, int col)
        {
            while (kinds.RowDefinitions.Count <= row) kinds.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
            Grid.SetRow(c, row);
            Grid.SetColumn(c, col);
            if (col > 0) c.HorizontalAlignment = HorizontalAlignment.Center;
            kinds.Children.Add(c);
        }
        Cell(Ui.Label("Notify me when", bold: true), 0, 0);
        Cell(Ui.Label("Discord", 12, C.Muted), 0, 1);
        Cell(Ui.Label("In GrowBot", 12, C.Muted), 0, 2);
        for (var i = 0; i < Alerts.Kinds.Length; i++)
        {
            var (kind, text) = Alerts.Kinds[i];
            Cell(Ui.Label(text, 12.5), i + 1, 0);
            if (kind != AlertKind.Safe)
            {
                var discord = Ui.Switch(_farm.Alerts.OnDiscord(kind));
                Cell(discord, i + 1, 1);
                _saves.Add(() => _farm.Alerts.SetDiscord(kind, discord.On()));
            }
            var inApp = Ui.Switch(_farm.Alerts.InApp(kind));
            Cell(inApp, i + 1, 2);
            _saves.Add(() => S.NoteKinds[Alerts.Key(kind)] = inApp.On());
        }

        _checks.Add(() => string.IsNullOrWhiteSpace(url.Text) || Alerts.ValidWebhook(url.Text) ? null : "That doesn't look like a Discord webhook link.");
        _saves.Add(() => (S.Webhook, S.AlertName, S.PingUser, S.PingRole) =
            (url.Text?.Trim() ?? "", who.Text?.Trim() ?? "", Digits(user.Text), Digits(role.Text)));
        return Ui.Column(12,
            Ui.Wrapped("GrowBot posts to a Discord channel, and the Discord app on your phone notifies you. Use a private server so only you see it."),
            form, Ui.Row(12, test, result), kinds);
    }

    // -- Overlay ---------------------------------------------------------------------

    StackPanel OverlayPage(Action changed)
    {
        static (Slider, Control) Bar(double low, double high, double now, double step, string unit)
        {
            var value = Ui.Label(bold: true);
            var slider = new Slider { Minimum = low, Maximum = high, Width = 200, TickFrequency = step, IsSnapToTickEnabled = true };
            slider.ValueChanged += (_, e) => value.Show($"{e.NewValue:0}{unit}");
            slider.Value = now;
            value.Show($"{now:0}{unit}");
            value.Width = 60;
            return (slider, Ui.Row(12, slider, value));
        }
        var form = new Form();
        var (solid, solidRow) = Bar(20, 100, Math.Clamp(S.OverlayOpacity, 20, 100), 5, "%");
        var (width, widthRow) = Bar(240, 1000, Math.Clamp(S.OverlayWidth, 240, 1000), 20, " px");
        var x = Ui.Box(S.OverlayCorner is { Length: 2 } c ? $"{c[0]:0}" : "", 80, "Auto");
        var y = Ui.Box(S.OverlayCorner is { Length: 2 } d ? $"{d[1]:0}" : "", 80, "Auto");
        form.Add("How solid", solidRow, "Lower lets more of the game show through.");
        form.Add("Width", widthRow, "How big the overlay is.");
        form.Add("Position", Ui.Row(8, x, Ui.Label("across", 12, C.Muted), y, Ui.Label("down", 12, C.Muted)),
            "Pixels from the top left of the screen. Empty puts it below the game's minimap.");
        double[]? corner = null;
        _checks.Add(() =>
        {
            if (string.IsNullOrWhiteSpace(x.Text) && string.IsNullOrWhiteSpace(y.Text))
            {
                corner = null;
                return null;
            }
            if (Fmt.Number(x.Text) is not { } px || Fmt.Number(y.Text) is not { } py) return "Overlay position: type two numbers, or leave both empty.";
            corner = [px, py];
            return null;
        });
        _saves.Add(() =>
        {
            (S.OverlayOpacity, S.OverlayWidth, S.OverlayCorner) = ((int)solid.Value, (int)width.Value, corner);
            changed();
        });
        return Ui.Column(12, Ui.Label("The small grow room over the game. F6 turns it on and off.", 12, C.Muted), form);
    }
}
