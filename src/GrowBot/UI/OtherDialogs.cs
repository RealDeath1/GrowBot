using Avalonia;
using Avalonia.Controls;
using Avalonia.Input.Platform;
using Avalonia.Media;
using Avalonia.Threading;
using GrowBot.Core;

namespace GrowBot.UI;

/// <summary>Shows where to stand before a live start, because the route only works from that spot.</summary>
internal sealed class StartGuide : Dialog
{
    public StartGuide(Farm farm) : base("Before you start")
    {
        var again = new CheckBox { Content = "Show this every time", IsChecked = true, Foreground = C.Muted };
        Fill("Stand here before you start",
            "The route only works from this exact spot, so check these before every start:\n"
            + "1.  Stand at the Structure Plan board, close enough that it shows Modification [E].\n"
            + "2.  Face north and aim the dot in the middle of the screen at the box corner (red circle).\n"
            + "3.  The board is on your right and the boxes are in front of you, like in the picture.\n"
            + "4.  Your bag has room for the harvest.",
            new Border { CornerRadius = new CornerRadius(8), ClipToBounds = true, Child = new Image { Source = Ui.Asset("start_spot.webp"), Width = 560 } },
            Ui.Sides(again, Ui.Row(8, Ui.Button("Cancel", () => Close(false), "quiet"), Ui.Button("I'm in position, start", () =>
            {
                if (!again.On())
                {
                    farm.Settings.StartGuide = false;
                    farm.Save();
                }
                Close(true);
            }, "go"))));
    }
}

/// <summary>The debug log, live.</summary>
internal sealed class DebugDialog : Dialog
{
    public DebugDialog() : base("Debug")
    {
        var box = new TextBox
        {
            IsReadOnly = true, AcceptsReturn = true, Width = 800, Height = 440, FontSize = 12, FontFamily = new FontFamily("Consolas, DejaVu Sans Mono, monospace"),
        };
        var note = Ui.Label(size: 12, color: C.Leaf);
        long shown = -1;
        void Refresh()
        {
            if (shown == Log.Count || box.SelectionStart != box.SelectionEnd) return; // don't disturb a selection
            shown = Log.Count;
            box.Text = Log.All();
            box.CaretIndex = box.Text.Length;
        }
        var timer = new DispatcherTimer(TimeSpan.FromMilliseconds(400), DispatcherPriority.Background, (_, _) => Refresh());
        Opened += (_, _) =>
        {
            Refresh();
            timer.Start();
        };
        Closed += (_, _) => timer.Stop();
        Fill("Debug", $"Everything GrowBot does, live. It's also saved to {AppInfo.PathOf("growbot_debug.log")}.\nSomething wrong? Press Copy all and paste it to me.", box,
            Ui.Sides(note, Ui.Row(8, Ui.Button("Close", Close, "quiet"), Ui.Button("Copy all", async () =>
            {
                if (Clipboard is not { } clip) return;
                await clip.SetTextAsync(Log.All());
                note.Show("Copied. Paste it in the chat.");
            }, "go"))));
    }
}

/// <summary>The list behind the bell.</summary>
internal sealed class NotesDialog : Dialog
{
    public NotesDialog(Farm farm) : base("Notifications")
    {
        var list = Ui.Column(8);
        void Render()
        {
            list.Children.Clear();
            if (farm.Notes.Items.Count == 0)
                list.Children.Add(Ui.Label("Nothing yet. Harvests, alerts and safe saves show up here.", 13, C.Faint).Margin(12, 30, 12, 30));
            foreach (var n in farm.Notes.Items.AsEnumerable().Reverse().Take(100)) list.Children.Add(Card(n));
        }
        void Update(Action change)
        {
            change();
            farm.Refresh();
            Render();
        }
        Render();
        var popups = new CheckBox { Content = "Show pop-up notes over the game", IsChecked = farm.Settings.Popups };
        popups.IsCheckedChanged += (_, _) =>
        {
            farm.Settings.Popups = popups.On();
            farm.Save();
        };
        var frame = Ui.Card(new ScrollViewer { Content = list.Margin(8, 8, 14, 8), Height = 420 }, default, "panel");
        frame.Background = C.Bg;
        Fill("Notifications", $"{farm.Notes.Unread} unread   Harvests, alerts and safe saves from GrowBot",
            Ui.Column(12, Ui.Sides(popups, Ui.Button("Mark all read", () => Update(farm.Notes.MarkRead))), frame),
            Ui.Sides(Ui.Button("Clear history", () => Update(farm.Notes.Clear), "quiet"), Ui.Button("Done", () =>
            {
                Update(farm.Notes.MarkRead);
                Close();
            }, "go")));
        Width = 600;
    }

    static Border Card(Note n)
    {
        var color = C.OfMood(n.Kind);
        var text = Ui.Column(4, Ui.Sides(Ui.Label(n.Title, 14, color, bold: true), Ui.Label($"{Clock.Local(n.Time):dd MMM HH:mm:ss}", 11, C.Faint)));
        if (n.Body != "") text.Children.Add(Ui.Wrapped(n.Body, 12));
        var card = Ui.Card(Ui.Columns("3,*", new Border { Background = color, CornerRadius = new CornerRadius(2) }, text.Margin(12, 2)), new Thickness(8));
        card.Background = n.Read ? C.Surface : C.Card;
        return card;
    }
}

/// <summary>Offers a new version, downloads it and restarts into it.</summary>
internal sealed class UpdateDialog : Dialog
{
    public UpdateDialog(Farm farm, NewVersion v, Action restart) : base("Update GrowBot")
    {
        var status = Ui.Label(size: 12, color: C.Faint);
        var bar = new ProgressBar { Maximum = 1, IsVisible = false };
        var body = Ui.Column(12);
        if (v.Notes != "")
            body.Children.Add(Ui.Card(new ScrollViewer { MaxHeight = 200, Content = Ui.Wrapped(v.Notes) }, new Thickness(14)));
        body.Children.Add(status);
        body.Children.Add(bar);
        var later = Ui.Button("Later", Close, "quiet");
        Button go = null!;
        go = Ui.Button("Update and restart", async () =>
        {
            if (farm.Running)
            {
                status.Show("Stop farming first (F8), then press Update.", C.Amber);
                return;
            }
            go.IsEnabled = later.IsEnabled = false;
            bar.IsVisible = true;
            status.Show("Downloading...", C.Muted);
            try
            {
                await Updater.Download(v, x => Dispatcher.UIThread.Post(() => bar.Value = x));
                status.Show("Restarting GrowBot...", C.Leaf);
                farm.Save();
                Updater.Install();
                restart();
            }
            catch (Exception e)
            {
                Log.Error("update", e);
                status.Show($"The update didn't work: {e.Message}", C.Stop);
                go.IsEnabled = later.IsEnabled = true;
            }
        }, "go");
        Fill($"GrowBot {v.Version} is out", $"You have {AppInfo.Version}. Your profiles, stats and settings stay as they are.", body, Buttons(later, go));
        Width = 520;
    }
}
