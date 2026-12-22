using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Shapes;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using GrowBot.Core;

namespace GrowBot.UI;

/// <summary>GrowBot's window: the side menu, the header, and the Profiles or Grow room page.</summary>
internal sealed class MainWindow : Window
{
    /// <summary>A second GrowBot finds the open one by this.</summary>
    public const string WindowTitle = "GrowBot";

    readonly Farm _farm;
    readonly ProfilesView _profiles;
    readonly FarmView _room;
    readonly Dictionary<string, Button> _nav = [];
    readonly ContentControl _page = new();
    readonly TextBlock _title = Ui.Label(size: 28, bold: true), _sub = Ui.Label(size: 13, color: C.Muted), _clock = Ui.Label(size: 26, bold: true),
        _date = Ui.Label(size: 12, color: C.Muted), _active = Ui.Label("None yet", 13, bold: true), _session = Ui.Label(size: 13, bold: true),
        _mode = Ui.Label(size: 11.5), _unread = Ui.Label(size: 13, bold: true), _navUnread = Ui.Label(size: 11.5, color: C.Leaf, bold: true);
    readonly Ellipse _dot = new() { Width = 9, Height = 9, VerticalAlignment = VerticalAlignment.Center };
    readonly Button _bell;
    readonly DispatcherTimer _tick;
    Overlay? _overlay;
    Dialog? _dialog;
    string? _offered;
    double _nextUpdateCheck;
    bool _closed;

    internal Farm Farm => _farm;
    internal FarmView FarmPage => _room;

    public MainWindow(Store store, IMachine machine)
    {
        _farm = new Farm(store, machine);
        (Title, Icon, Width, Height, MinWidth, MinHeight) = (WindowTitle, Ui.AppIcon, 1440, 900, 1120, 700);
        WindowStartupLocation = WindowStartupLocation.CenterScreen;

        _bell = Ui.Button(Ui.Row(6, new Icon("bell", 18), _unread), () => Open(new NotesDialog(_farm)), height: 40);
        (_bell.Background, _bell.BorderBrush) = (C.Surface, C.Line);
        _profiles = new ProfilesView(_farm, OpenRoom, (heading, text, yes) => Dialog.Ask(this, heading, text, yes, danger: true));
        _room = new FarmView(_farm, OpenStop, StartStop, OpenTimers, OpenRoute, ToggleOverlay);

        var header = Ui.Columns("*,Auto,Auto", Ui.Column(4, _title, _sub), _bell.Margin(0, 0, 24), Ui.Column(2, _clock.Right(), _date.Right()));
        Content = Ui.Columns("214,*", SideMenu(), Ui.Rows("Auto,*", header, _page.Margin(0, 18)).Margin(28, 24, 28, 18));

        _farm.Changed += Refresh;
        _farm.RoomChanged += _room.Map.InvalidateVisual;
        _farm.Popup += (text, mood) => Toast.Pop(text, mood, _farm.Machine.GameArea(_farm.Settings));
        ShowProfiles();

        _tick = new DispatcherTimer(TimeSpan.FromMilliseconds(250), DispatcherPriority.Normal, (_, _) => Tick());
        _nextUpdateCheck = Clock.Mono + 6;
        Opened += (_, _) =>
        {
            FitScreen();
            _tick.Start();
            _farm.WatchSafe();
            WatchHotkeys();
        };
        Closing += (_, _) =>
        {
            _closed = true;
            _tick.Stop();
            _farm.Close();
            _overlay?.Close();
            Toast.CloseAll();
        };
    }

    /// <summary>Smaller than usual on a small or scaled screen, so nothing hangs off the edge.</summary>
    void FitScreen()
    {
        if ((Screens.ScreenFromWindow(this) ?? Screens.Primary) is not { } s) return;
        double w = s.WorkingArea.Width / s.Scaling, h = s.WorkingArea.Height / s.Scaling - 34;
        if (Width <= w && Height <= h) return;
        (MinWidth, MinHeight) = (Math.Min(MinWidth, w), Math.Min(MinHeight, h));
        (Width, Height) = (Math.Min(Width, w), Math.Min(Height, h));
        Position = new PixelPoint(s.WorkingArea.X + (int)((w - Width) * s.Scaling / 2), s.WorkingArea.Y);
    }

    // -- building ------------------------------------------------------------------

    Border SideMenu()
    {
        var brand = Ui.Row(10, new Image { Source = Ui.Asset("logo.png"), Width = 40, Height = 40 },
            Ui.Column(1, Ui.Label("GrowBot", 20, bold: true), Ui.Label("Rob Run grow room", 10.5, C.Faint)));
        _active.TextTrimming = TextTrimming.CharacterEllipsis;
        var profile = Ui.Card(Ui.Column(4, Ui.Label("Active profile", 10.5, C.Faint), _active), new Thickness(12, 9), "panel");

        var menu = Ui.Column(2,
            Nav("farm", "grid", "Grow room", () => OpenRoom(_profiles.Picked)), Nav("profiles", "user", "Profiles", BackToProfiles),
            Nav("route", "route", "Route", OpenRoute), Nav("timers", "clock", "Set timers", OpenTimers), Ui.Rule().Margin(8, 12, 8, 12),
            Nav("settings", "gear", "Settings", OpenSettings), Nav("debug", "terminal", "Debug", () => Open(new DebugDialog())),
            Nav("overlay", "layers", "Overlay  F6", ToggleOverlay), Nav("notes", "bell", "Notifications", () => Open(new NotesDialog(_farm)), _navUnread));
        var session = Ui.Card(Ui.Column(5, Ui.Label("Session", 10.5, C.Faint), Ui.Row(8, _dot, _session), _mode), new Thickness(12, 9), "panel");
        return new Border
        {
            Background = C.Nav,
            Child = Ui.Rows("Auto,Auto,*,Auto", brand.Margin(20, 26, 12, 22), profile.Margin(16, 0, 16), menu.Margin(10, 20, 10), session.Margin(16, 0, 16, 20)),
        };
    }

    Button Nav(string key, string icon, string text, Action click, Control? extra = null)
    {
        var label = Ui.WithIcon(icon, text, 18, 12);
        if (extra is not null) label.Children.Add(extra);
        return _nav[key] = Ui.Button(label, click, "nav");
    }

    // -- pages ---------------------------------------------------------------------

    bool OnFarmPage => _page.Content == _room;

    void Show(Control page, string key)
    {
        _page.Content = page;
        foreach (var (k, b) in _nav)
        {
            b.Look("on", k == key);
            if (b.Content is StackPanel { Children: [Icon icon, ..] })
                icon.SetValue(Avalonia.Controls.Documents.TextElement.ForegroundProperty, k == key ? C.Leaf : C.Muted);
        }
        Refresh();
    }

    void ShowProfiles()
    {
        _profiles.Pick(_farm.Current ?? _profiles.Picked);
        Show(_profiles, "profiles");
    }

    internal void OpenRoom(Profile? p)
    {
        if (p is null || (OnFarmPage && _farm.Current == p)) return;
        _farm.Open(p);
        Show(_room, "farm");
    }

    async void BackToProfiles()
    {
        if (!OnFarmPage) return;
        if (_farm.Running)
        {
            if (!await Dialog.Ask(this, "Stop farming?", "Farming is running. Stop it and go back to profiles?", "Stop and go back", danger: true)) return;
            _farm.Stop();
        }
        if (_overlay is not null) ToggleOverlay();
        ShowProfiles();
    }

    // -- dialogs -------------------------------------------------------------------

    async void Open(Dialog dialog)
    {
        if (_dialog is not null) return;
        _dialog = dialog;
        try { await dialog.ShowDialog(this); }
        finally { _dialog = null; }
    }

    void OpenSettings() => Open(new SettingsDialog(_farm, note => CheckUpdates(note), () => _overlay?.Place()));

    void OpenRoute()
    {
        if (OnFarmPage && !_farm.Running) Open(new RouteDialog(_farm));
    }

    void OpenTimers()
    {
        if (OnFarmPage && !_farm.Running) Open(new TimersDialog(_farm));
    }

    async void OpenStop(int stop)
    {
        if (stop == Game.Safe) Open(new SafeDialog(_farm, () => Dispatcher.UIThread.Post(OpenSettings))); // fine while farming
        else if (_farm.Running) await Dialog.Tell(this, "Farming is running", "Stop farming first (F8) to change the setup.");
        else if (stop == Game.Board) OpenSettings();
        else Open(new TableDialog(_farm, stop));
    }

    // -- running -------------------------------------------------------------------

    /// <summary>F8 and the big button: start, stop, or carry on after the bags were full.</summary>
    internal async void StartStop()
    {
        if (_farm.Paused) _farm.CarryOn();
        else if (_farm.Running) _farm.Stop();
        else if (OnFarmPage && _dialog is null)
        {
            if (_farm.WhyNotStart() is { } why)
            {
                BringBack();
                await Dialog.Tell(this, "Can't start yet", why);
                return;
            }
            if (_farm.Live && _farm.Settings.StartGuide)
            {
                BringBack();
                var guide = new StartGuide(_farm);
                _dialog = guide;
                try
                {
                    if (await guide.ShowDialog<bool?>(this) != true) return;
                }
                finally { _dialog = null; }
            }
            _farm.Start();
        }
    }

    void BringBack()
    {
        if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
        Activate();
    }

    internal void ToggleOverlay()
    {
        if (_overlay is not null)
        {
            _overlay.Close();
            _overlay = null;
            BringBack();
        }
        else if (OnFarmPage && _dialog is null)
        {
            _overlay = new Overlay(_farm);
            _overlay.Show();
            WindowState = WindowState.Minimized;
        }
    }

    /// <summary>F6 and F8 work while Rob Run is in front, so they're watched instead of received as key presses.</summary>
    void WatchHotkeys()
    {
        if (!_farm.Machine.CanPlay)
        {
            KeyDown += (_, e) => Hotkey(e.Key == Key.F6, e.Key == Key.F8);
            return;
        }
        new Thread(() =>
        {
            bool f6 = false, f8 = false;
            while (!_closed)
            {
                bool now6 = _farm.Machine.KeyDown("f6"), now8 = _farm.Machine.KeyDown("f8");
                bool press6 = now6 && !f6, press8 = now8 && !f8;
                (f6, f8) = (now6, now8);
                if (press6 || press8) Dispatcher.UIThread.Post(() => Hotkey(press6, press8));
                Precise.Sleep(0.02);
            }
        }) { IsBackground = true, Name = "hotkeys" }.Start();
    }

    void Hotkey(bool f6, bool f8)
    {
        if (f6) ToggleOverlay();
        if (f8) StartStop();
    }

    // -- keeping it current ----------------------------------------------------------

    void Tick()
    {
        var now = DateTime.Now;
        _clock.Show($"{now:HH:mm:ss}");
        _date.Show($"{now:dddd d MMMM}");
        _farm.CheckReady();
        if (OnFarmPage && WindowState != WindowState.Minimized)
        {
            _room.Refresh();
            _room.Map.InvalidateVisual();
        }
        _overlay?.Refresh();
        if (Clock.Mono < _nextUpdateCheck) return;
        _nextUpdateCheck = Clock.Mono + 6 * 3600;
        if (_farm.Settings.AutoUpdate) CheckUpdates(null);
    }

    internal void Refresh()
    {
        var p = _farm.Current ?? _profiles.Picked;
        _active.Show(p?.Name ?? "None yet");
        _title.Show(OnFarmPage ? p?.Name ?? "" : "Profiles");
        _sub.Show(OnFarmPage ? p?.Summary() ?? "" : "Pick the grow room you're farming, or set up a new one.");
        _room.Refresh();

        foreach (var k in (string[])["route", "timers"]) _nav[k].IsEnabled = OnFarmPage && !_farm.Running;
        _nav["overlay"].IsEnabled = OnFarmPage;
        _session.Show(!_farm.Running ? "Standby" : _farm.Status switch
        {
            BotState.Growing => "Waiting to harvest", BotState.Paused => "Paused", _ => "Farming",
        });
        _dot.Fill = C.State(_farm.Running ? _farm.Status : BotState.Idle);
        _mode.Show(_farm.Live ? "Live keys in Rob Run" : "Test mode, no keys sent", _farm.Live ? C.Leaf : C.Faint);
        var n = _farm.Notes.Unread;
        _unread.Show(n > 0 ? $"{n}" : "");
        _unread.IsVisible = n > 0;
        _navUnread.Show(n > 0 ? $"{n}" : "");
        _bell.BorderBrush = n > 0 ? C.Leaf : C.Line;
    }

    /// <summary>Looks for a new version. Without a note to write in, it only speaks up when there is one.</summary>
    async void CheckUpdates(TextBlock? note)
    {
        note?.Show("Checking...", C.Faint);
        try
        {
            if (await Updater.Check(_farm.Settings) is not { } v)
            {
                note?.Show($"You have the newest version ({AppInfo.Version}).", C.Leaf);
                return;
            }
            note?.Show($"Version {v.Version} is out.", C.Amber);
            if (note is null && _offered == v.Version) return;
            _offered = v.Version;
            if (note is null) _farm.Notify("Update ready", $"GrowBot {v.Version} is out. You have {AppInfo.Version}.", Mood.Info);
            var offer = new UpdateDialog(_farm, v, Close);
            if (_dialog is not null) await offer.ShowDialog(_dialog);
            else Open(offer);
        }
        catch (Exception e)
        {
            Log.Write($"update check failed: {e.Message}");
            note?.Show("Couldn't reach the update page. Try again later.", C.Stop);
        }
    }
}
