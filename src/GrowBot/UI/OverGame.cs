using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using GrowBot.Core;

namespace GrowBot.UI;

/// <summary>A window that floats over the game. Clicks go through it and it never takes the keyboard away from the game.</summary>
internal class OverGame : Window
{
    protected OverGame()
    {
        (WindowDecorations, Topmost, ShowInTaskbar, ShowActivated, CanResize, Focusable) = (WindowDecorations.None, true, false, false, false, false);
        (Background, Icon) = (Brushes.Transparent, Ui.AppIcon);
        TransparencyLevelHint = [WindowTransparencyLevel.Transparent];
        WindowStartupLocation = WindowStartupLocation.Manual;
        Opened += (_, _) => LetClicksThrough();
    }

    void LetClicksThrough()
    {
        if (!OperatingSystem.IsWindows() || TryGetPlatformHandle() is not { } handle) return;
        const int extendedStyle = -20;
        const nint layered = 0x80000, transparent = 0x20, noActivate = 0x08000000, toolWindow = 0x80;
        var style = Win32.GetWindowLongPtrW(handle.Handle, extendedStyle);
        Win32.SetWindowLongPtrW(handle.Handle, extendedStyle, style | layered | transparent | noActivate | toolWindow);
        Win32.SetLayeredWindowAttributes(handle.Handle, 0, 255, 2);
    }
}

/// <summary>The overlay (F6): the grow room, the four numbers and what the bot is doing, in a corner of the game.</summary>
internal sealed class Overlay : OverGame
{
    readonly Farm _farm;
    readonly TextBlock[] _numbers;
    readonly TextBlock _status = Ui.Label(size: 12);
    readonly RoomMap _map;
    readonly Border _face;
    Area _area;

    public Overlay(Farm farm)
    {
        _farm = farm;
        Title = "GrowBot overlay";
        _map = new RoomMap(farm.Room, compact: true);
        _numbers = [.. Enumerable.Range(0, 4).Select(i => Ui.Label(size: 14, color: i == 0 ? C.Leaf : C.Text, bold: true))];
        string[] names = ["Next harvest", "Made", "Harvests", "Running"];
        var row = Ui.Columns("*,*,*,*", [.. names.Zip(_numbers).Select(x => Ui.Column(1, Ui.Label(x.First, 10, C.Muted), x.Second))]);
        _status.TextTrimming = TextTrimming.CharacterEllipsis;
        Content = _face = new Border
        {
            Background = C.Surface, BorderBrush = C.Line, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(10), ClipToBounds = true,
            Child = Ui.Rows("*,Auto,Auto", _map, row.Margin(10, 6, 10), _status.Margin(10, 6, 10, 8)),
        };
        farm.RoomChanged += _map.InvalidateVisual;
        farm.Changed += Refresh;
        Closed += (_, _) =>
        {
            farm.RoomChanged -= _map.InvalidateVisual;
            farm.Changed -= Refresh;
            farm.OverlayArea = null;
        };
        Opened += (_, _) => Place();
        Place();
        Refresh();
    }

    /// <summary>Size, place and see-through as set in Settings.</summary>
    public void Place()
    {
        var s = _farm.Settings;
        _face.Opacity = Math.Clamp(s.OverlayOpacity, 20, 100) / 100.0;
        var screen = Screens.Primary ?? Screens.All.FirstOrDefault();
        var (area, scale) = screen is null ? (new PixelRect(0, 0, 1920, 1080), 1) : (screen.Bounds, screen.Scaling);
        var w = Math.Clamp(s.OverlayWidth, 240, Math.Max(240, area.Width / 2));
        var h = (int)(w * (double)RoomArt.View.Height / RoomArt.View.Width + 74 * scale);
        (Width, Height) = (w / scale, h / scale);
        var (x, y) = s.OverlayCorner is { Length: 2 } c ? (c[0], c[1]) : (12, area.Height * 0.26); // below the game's minimap
        Position = new PixelPoint((int)Math.Clamp(x, 0, Math.Max(0, area.Width - w)), (int)Math.Clamp(y, 0, Math.Max(0, area.Height - h)));
        _area = new Area(Position.X, Position.Y, w, h);
        Refresh();
    }

    public void Refresh()
    {
        _face.IsVisible = !_farm.SafeOnScreen;
        _farm.OverlayArea = _face.IsVisible ? _area : null;
        if (_farm.Current is not { } p) return;
        var n = _farm.Numbers(p);
        foreach (var (label, now) in _numbers.Zip([n.Ready, n.Money, n.Harvests, n.Time])) label.Show(now.Value);
        _status.Show(_farm.StatusText);
        _map.InvalidateVisual();
    }
}

/// <summary>A small note at the top of the game that goes away by itself. A new one takes the place of the last, so they never reach down to the safe.</summary>
internal sealed class Toast : OverGame
{
    static Toast? _showing;

    Toast(string text, string mood, Area? game)
    {
        Title = "GrowBot note";
        SizeToContent = SizeToContent.WidthAndHeight;
        var label = Ui.Label((mood == Mood.Good ? "✓  " : "●  ") + text, 13, bold: true);
        (label.MaxWidth, label.TextTrimming) = (420, TextTrimming.CharacterEllipsis);
        Content = new Border
        {
            Background = C.Surface, BorderBrush = C.OfMood(mood), BorderThickness = new Thickness(1.5), CornerRadius = new CornerRadius(8),
            Padding = new Thickness(14, 8), Child = label, Opacity = 0.95,
        };
        Opened += (_, _) =>
        {
            var screen = Screens.Primary?.Bounds ?? new PixelRect(0, 0, 1920, 1080);
            var over = game ?? new Area(screen.X, screen.Y, screen.Width, screen.Height);
            var width = (int)(Bounds.Width * RenderScaling);
            Position = new PixelPoint(over.X + (over.W - width) / 2, over.Y + (game is null ? 40 : (int)(over.H * 0.12)));
        };
    }

    public static void Pop(string text, string mood, Area? game)
    {
        var toast = new Toast(text, mood, game);
        CloseAll();
        _showing = toast;
        toast.Show();
        DispatcherTimer.RunOnce(toast.Close, TimeSpan.FromSeconds(2));
    }

    public static void CloseAll()
    {
        _showing?.Close();
        _showing = null;
    }
}
