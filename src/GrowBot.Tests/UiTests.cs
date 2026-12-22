using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Avalonia.VisualTree;
using GrowBot.Core;
using GrowBot.UI;

namespace GrowBot.Tests;

/// <summary>Opens every window. With GROWBOT_SHOTS set to a folder, also saves a picture of each.</summary>
public class UiTests
{
    static Store Sample()
    {
        Setup.NewFolder();
        var now = Clock.Now;
        var store = Store.Load();
        var p = Profile.Fresh("Main grow room");
        (double? Ready, string[] Ups, int[] Bushes)[] tables =
            [(null, [Game.Fan, Game.Pump, Game.Uv], [0, 0, 6]), (now + 754, [Game.Fan, Game.Uv], [2, 4, 0]), (now + 1530, [Game.Pump], [6, 0, 0]), (now + 3100, [], [3, 2, 1])];
        for (var i = 0; i < tables.Length; i++)
        {
            var t = tables[i];
            p.Tables[i] = new Table { ReadyAt = t.Ready, Upgrades = [.. t.Ups], Bushes = new() { [Game.Uncommon] = t.Bushes[0], [Game.Epic] = t.Bushes[1], [Game.Legendary] = t.Bushes[2] } };
        }
        for (var i = 40; i >= 0; i--)
            p.History.Add(new Harvest { Time = now - i * 21_000, Table = i % 4, Bags = new() { [Game.Uncommon] = 4 + i % 5, [Game.Epic] = 6, [Game.Legendary] = i % 3 }, Money = 9_000 + i % 7 * 2_100 });
        (p.TotalHarvests, p.TotalMoney, p.TotalSeconds, p.MoneyGoal) = (p.History.Count, p.History.Sum(h => h.Money), 41 * 1_300, 250_000);
        for (var i = 5; i > 0; i--) p.Sessions.Add(new Run { Start = now - i * 90_000, End = now - i * 90_000 + 9_000, Harvests = 8, Money = 96_000 });
        p.SafeSlots = [new(Game.Epic, 10), new(Game.Epic, 10), new(Game.Uncommon, 10), new(Game.Legendary, 3), new(Game.Uncommon, null), null];
        (p.SafeStacks, p.SafeMoney, p.SafeSeen) = (5, 738_000, now - 600);
        p.Paths[Profile.RouteKey] = [new("w", 0, 1.2), new("e", 1.5, 1.6), new("a", 2, 3), new("e", 3.2, 3.3), new("a", 4, 5), new("e", 5.2, 5.3),
            new("s", 6, 7), new("e", 7.2, 7.3), new("d", 8, 9), new("e", 9.2, 9.3), new("s", 10, 11)];
        store.Profiles.Add(p);
        store.Profiles.Add(Profile.Fresh("Second room"));
        store.Save();
        return store;
    }

    static MainWindow Open(double w = 1440, double h = 900)
    {
        var win = new MainWindow(Sample(), new NoMachine()) { Width = w, Height = h };
        win.Show();
        Settle();
        return win;
    }

    static void Settle()
    {
        for (var i = 0; i < 12; i++)
        {
            Dispatcher.UIThread.RunJobs();
            AvaloniaHeadlessPlatform.ForceRenderTimerTick();
            Thread.Sleep(15); // the room picture is painted on another thread
        }
    }

    static void Shot(Window w, string name)
    {
        Settle();
        var frame = w.CaptureRenderedFrame();
        Assert.NotNull(frame);
        if (Environment.GetEnvironmentVariable("GROWBOT_SHOTS") is { } folder) frame.Save(Path.Combine(folder, name + ".png"), new PngBitmapEncoderOptions());
    }

    static void Click(Window w, string text)
    {
        var label = w.GetVisualDescendants().OfType<TextBlock>().First(t => t.Text == text && t.IsEffectivelyVisible);
        var at = label.TranslatePoint(new(label.Bounds.Width / 2, label.Bounds.Height / 2), w)!.Value;
        w.MouseDown(at, MouseButton.Left);
        w.MouseUp(at, MouseButton.Left);
        Settle();
    }

    static Dialog TheDialog(Window w) => Assert.IsAssignableFrom<Dialog>(Assert.Single(w.OwnedWindows));

    [AvaloniaFact]
    public void Main_pages()
    {
        var w = Open();
        Shot(w, "profiles");
        Click(w, "Open this grow room");
        Shot(w, "farm");
        w.Close();
    }

    [AvaloniaFact]
    public void Fits_a_small_screen()
    {
        var w = Open(1120, 700);
        Shot(w, "profiles-small");
        Click(w, "Grow room");
        Shot(w, "farm-small");
        w.Close();
    }

    [AvaloniaFact]
    public void Every_dialog()
    {
        var w = Open();
        Click(w, "Grow room");
        foreach (var (button, name) in (ReadOnlySpan<(string, string)>)[("Settings", "settings"), ("Route", "route"), ("Set timers", "timers"), ("Debug", "debug"), ("Notifications", "notes")])
        {
            Click(w, button);
            var d = TheDialog(w);
            Shot(d, name);
            if (name == "settings")
                foreach (var page in (string[])["Goals", "Alerts", "Overlay"])
                {
                    Click(d, page);
                    Shot(d, $"settings-{page.ToLowerInvariant()}");
                }
            d.Close();
            Settle();
            Assert.Empty(w.OwnedWindows);
        }
        foreach (var (d, name) in new (Dialog, string)[] { (new TableDialog(w.Farm, 0), "table"), (new SafeDialog(w.Farm, () => { }), "safe"), (new StartGuide(w.Farm), "guide"),
            (new UpdateDialog(w.Farm, new NewVersion("9.9.9", "", "Faster and smoother.", 1, null), () => { }), "update") })
        {
            _ = d.ShowDialog(w);
            Shot(d, name);
            d.Close();
        }
        w.Close();
    }

    [AvaloniaFact]
    public void Overlay_over_the_game()
    {
        var w = Open();
        Click(w, "Grow room");
        var o = new Overlay(w.Farm);
        o.Show();
        Shot(o, "overlay");
        Assert.NotNull(w.Farm.OverlayArea);
        IBotWatcher bot = w.Farm;
        bot.SafeBusy(true); // the safe is open: nothing may lie over it
        Shot(o, "overlay-hidden");
        Assert.False(((Control)o.Content!).IsVisible);
        Assert.Null(w.Farm.OverlayArea);
        bot.SafeBusy(false);
        Settle();
        Assert.True(((Control)o.Content!).IsVisible);
        o.Close();
        w.Close();
    }

    [AvaloniaFact]
    public void Notes_are_short_and_one_at_a_time()
    {
        var w = Open();
        Click(w, "Grow room");
        var shown = new List<string>();
        w.Farm.Popup += (text, _) => shown.Add(text);
        IBotWatcher bot = w.Farm;
        bot.Harvested(0, 24_000, new() { [Game.Epic] = 4 });
        bot.TripDone([(0, 24_000)]);
        bot.BagsFull();
        foreach (var why in Enum.GetValues<EndReason>()) bot.Finished(why, true);
        Settle();
        Assert.All(shown, s => Assert.InRange(s.Length, 5, 60));
        Assert.Equal(2 + Enum.GetValues<EndReason>().Length, shown.Count(s => !s.Contains("ready to harvest")));
        Toast.CloseAll();
        w.Close();
    }

    [AvaloniaFact]
    public void A_test_run_starts_harvests_and_stops()
    {
        var w = Open();
        Click(w, "Grow room");
        var p = w.Farm.Current!;
        foreach (var t in p.Tables) t.ReadyAt = null;
        w.Farm.Settings.HarvestSeconds = 0.1;
        var before = p.TotalHarvests;
        w.StartStop();
        Assert.True(w.Farm.Running);
        for (var i = 0; i < 200 && p.TotalHarvests == before; i++) Settle();
        Assert.True(p.TotalHarvests > before);
        Shot(w, "running");
        w.StartStop();
        for (var i = 0; i < 40 && w.Farm.Running; i++) Settle();
        Settle();
        Assert.False(w.Farm.Running);
        Assert.Equal(p.TotalHarvests, Store.Load().Profiles[0].TotalHarvests); // saved
        w.Close();
    }
}
