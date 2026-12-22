using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using GrowBot.Core;

namespace GrowBot.UI;

/// <summary>GrowBot's colours. The same ones are in App.axaml for the styles.</summary>
internal static class C
{
    static IBrush B(string hex) => new Avalonia.Media.Immutable.ImmutableSolidColorBrush(Color.Parse(hex));

    public static readonly IBrush Nav = B("#101721"), Bg = B("#0b1017"), Card = B("#172230"), Surface = B("#121b26"),
        Raised = B("#1c2a3a"), Line = B("#263545"), Text = B("#f4f7fb"), Muted = B("#97a6b8"), Faint = B("#65768a"),
        Grow = B("#6aa7ff"), GrowHover = B("#8bbcff"), Leaf = B("#5ee0ae"), LeafDark = B("#153d32"), Amber = B("#f2bc62"),
        Stop = B("#f58b91"), None = Brushes.Transparent;

    static readonly IBrush Green = B("#62d48b"), Purple = B("#c86bf0"), Yellow = B("#f2c45a");
    static readonly IBrush GreenTint = B("#1f3a2a"), PurpleTint = B("#3a2742"), YellowTint = B("#3d3420"), OtherTint = B("#26303c");

    public static IBrush Rarity(string kind) => kind switch
    {
        Game.Uncommon => Green, Game.Epic => Purple, Game.Legendary => Yellow, _ => Muted,
    };

    public static IBrush Tint(string kind) => kind switch
    {
        Game.Uncommon => GreenTint, Game.Epic => PurpleTint, Game.Legendary => YellowTint, _ => OtherTint,
    };

    public static IBrush State(BotState s) => s switch
    {
        BotState.Running => Leaf, BotState.Growing => Grow, BotState.Paused => Amber, _ => Faint,
    };

    public static IBrush OfMood(string mood) => mood switch { Mood.Good => Leaf, Mood.Warn => Amber, Mood.Stop => Stop, _ => Grow };
}

/// <summary>Short ways to build the same few controls everywhere.</summary>
internal static class Ui
{
    static readonly FontFeatureCollection EvenDigits = [FontFeature.Parse("tnum")];

    public static Bitmap Asset(string name) => new(AssetLoader.Open(new Uri($"avares://GrowBot/Assets/{name}")));

    public static readonly WindowIcon AppIcon = new(AssetLoader.Open(new Uri("avares://GrowBot/Assets/growbot.ico")));

    /// <summary>All digits are equally wide, so running clocks don't wobble.</summary>
    public static TextBlock Label(string text = "", double size = 13, IBrush? color = null, bool bold = false) => new()
    {
        Text = text, FontSize = size, Foreground = color ?? C.Text, FontWeight = bold ? FontWeight.SemiBold : FontWeight.Normal,
        FontFeatures = EvenDigits, VerticalAlignment = VerticalAlignment.Center,
    };

    public static TextBlock Wrapped(string text, double size = 12, IBrush? color = null, double width = double.PositiveInfinity)
    {
        var l = Label(text, size, color ?? C.Muted);
        (l.TextWrapping, l.MaxWidth, l.HorizontalAlignment, l.LineHeight) = (TextWrapping.Wrap, width, HorizontalAlignment.Left, size * 1.45);
        return l;
    }

    public static Button Button(object content, Action click, string look = "", double width = double.NaN, double height = double.NaN)
    {
        var b = new Button { Content = content, Width = width, Height = height };
        if (!double.IsNaN(height)) b.MinHeight = height;
        b.Classes.Add("gb");
        foreach (var c in look.Split(' ', StringSplitOptions.RemoveEmptyEntries)) b.Classes.Add(c);
        b.Click += (_, _) => click();
        return b;
    }

    /// <summary>Button text with an icon in front. The icon takes the text's colour.</summary>
    public static StackPanel WithIcon(string icon, string text, double size = 16, double gap = 8) =>
        Row(gap, new Icon(icon, size), new TextBlock { Text = text, VerticalAlignment = VerticalAlignment.Center });

    public static StackPanel Row(double gap, params Control[] items) => Stack(Orientation.Horizontal, gap, items);
    public static StackPanel Column(double gap, params Control[] items) => Stack(Orientation.Vertical, gap, items);

    static StackPanel Stack(Orientation way, double gap, Control[] items)
    {
        var p = new StackPanel { Orientation = way, Spacing = gap };
        p.Children.AddRange(items);
        return p;
    }

    /// <summary>One thing on the left and one on the right.</summary>
    public static Grid Sides(Control left, Control right)
    {
        var g = Columns("*,Auto", left, right);
        left.HorizontalAlignment = HorizontalAlignment.Left;
        return g;
    }

    public static Grid Columns(string widths, params Control[] items)
    {
        var g = new Grid { ColumnDefinitions = new ColumnDefinitions(widths) };
        for (var i = 0; i < items.Length; i++)
        {
            Grid.SetColumn(items[i], i);
            g.Children.Add(items[i]);
        }
        return g;
    }

    public static Grid Rows(string heights, params Control[] items)
    {
        var g = new Grid { RowDefinitions = new RowDefinitions(heights) };
        for (var i = 0; i < items.Length; i++)
        {
            Grid.SetRow(items[i], i);
            g.Children.Add(items[i]);
        }
        return g;
    }

    public static Border Card(Control child, Thickness padding, string look = "card")
    {
        var b = new Border { Child = child, Padding = padding };
        b.Classes.Add(look);
        return b;
    }

    public static Border Rule() => new() { Height = 1, Background = C.Line };

    public static T Margin<T>(this T c, double left, double top = 0, double right = 0, double bottom = 0) where T : Control
    {
        c.Margin = new Thickness(left, top, right, bottom);
        return c;
    }

    public static T Right<T>(this T c) where T : Control
    {
        c.HorizontalAlignment = HorizontalAlignment.Right;
        return c;
    }

    public static T Left<T>(this T c) where T : Control
    {
        c.HorizontalAlignment = HorizontalAlignment.Left;
        return c;
    }

    public static TextBox Box(string text = "", double width = double.NaN, string hint = "") => new()
    {
        Text = text, Width = width, PlaceholderText = hint, HorizontalAlignment = double.IsNaN(width) ? HorizontalAlignment.Stretch : HorizontalAlignment.Left,
        VerticalContentAlignment = VerticalAlignment.Center,
    };

    public static ToggleSwitch Switch(bool on) => new() { IsChecked = on, VerticalAlignment = VerticalAlignment.Center };

    public static bool On(this Avalonia.Controls.Primitives.ToggleButton t) => t.IsChecked == true;

    public static void Show(this TextBlock l, string text, IBrush? color = null)
    {
        if (l.Text != text) l.Text = text;
        if (color is not null && !ReferenceEquals(l.Foreground, color)) l.Foreground = color;
    }

    public static void Look(this Button b, string look, bool on) => b.Classes.Set(look, on);

    /// <summary>A few choices next to each other with one picked.</summary>
    public static Border Segments(IReadOnlyList<string> names, string picked, Action<string> pick)
    {
        var row = Row(2);
        foreach (var n in names)
        {
            var b = Button(n, () => { }, "quiet", height: 28);
            b.FontSize = 12;
            b.Padding = new Thickness(12, 0);
            void Mark(string now) => (b.Background, b.Foreground) = now == n ? (C.Leaf, C.Bg) : (C.None, C.Muted);
            Mark(picked);
            b.Click += (_, _) =>
            {
                foreach (var other in row.Children.OfType<Button>()) (other.Background, other.Foreground) = (C.None, C.Muted);
                Mark(n);
                pick(n);
            };
            row.Children.Add(b);
        }
        return new Border { Child = row, Background = C.Raised, CornerRadius = new CornerRadius(8), Padding = new Thickness(2), HorizontalAlignment = HorizontalAlignment.Left };
    }
}
