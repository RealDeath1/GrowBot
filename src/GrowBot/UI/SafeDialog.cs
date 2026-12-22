using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using GrowBot.Core;

namespace GrowBot.UI;

/// <summary>The safe as GrowBot last saw it: every slot, what's in it and what it's worth.</summary>
internal sealed class SafeDialog : Dialog
{
    static readonly Lazy<Dictionary<string, Bitmap>> Bags =
        new(() => Game.Rarities.ToDictionary(r => r, r => Ui.Asset($"bag_{r.ToLowerInvariant()}.webp")));

    readonly TextBlock _name = Ui.Label(size: 16, bold: true), _sub = Ui.Label(size: 12, color: C.Muted), _value = Ui.Label(size: 22, bold: true);
    readonly Image _picture = new() { Width = 110, Height = 110 };

    public SafeDialog(Farm farm, Action openSettings) : base("Large safe")
    {
        var p = farm.Current!;
        var slots = p.SafeSlots;
        var filled = slots.OfType<SafeSlot>().ToList();
        var worth = filled.Sum(s => s.Worth);

        var grid = new SlotGrid(slots);
        grid.Picked += i => Pick(i, slots);
        var store = Ui.Card(Ui.Rows("Auto,*", Ui.Label("Storage", 12, C.Muted, bold: true).Margin(2, 0, 0, 8),
            new ScrollViewer { Content = grid.Margin(0, 0, 14), Height = 556 }), new Thickness(12), "panel");
        store.Background = C.Bg;

        static Grid Fact(Control name, string value, IBrush? color = null) => Ui.Sides(name, Ui.Label(value, 13, color, bold: true));
        var facts = Ui.Column(10, Ui.Label("Safe overview", 18, bold: true),
            Fact(Ui.Label("Filled slots", 13, C.Muted), $"{filled.Count} / {Game.SafeSlots}"),
            new ProgressBar { Maximum = Game.SafeSlots, Value = filled.Count },
            Fact(Ui.Label("Free slots", 13, C.Muted), $"{Game.SafeSlots - filled.Count}"),
            Fact(Ui.Label("Bags in the safe", 13, C.Muted), $"{filled.Sum(s => s.Count ?? 0):#,0}"),
            Fact(Ui.Label("Bags are worth about", 13, C.Muted), Fmt.Money(worth), C.Leaf),
            Ui.Label("Contents by bag", 12, C.Muted, bold: true).Margin(0, 6));
        foreach (var kind in (string[])[.. Game.Rarities, Game.Item])
        {
            var n = filled.Where(s => s.Kind == kind).Sum(s => s.Count ?? 0);
            if (kind != Game.Item || n > 0) facts.Children.Add(Fact(Ui.Label($"●  {Game.KindName(kind)}", 13, C.Rarity(kind)), $"{n:#,0}"));
        }
        facts.Children.Add(Ui.Wrapped(slots.Count > 0
            ? $"GrowBot sees the {slots.Count} slots that show on screen when the safe opens. The dark ones further down can't be seen."
            : "Open the safe in Rob Run with GrowBot running to fill this in.", 11, C.Faint, 340));

        var picked = Ui.Column(8, Ui.Label("Selected slot", 18, bold: true), Ui.Row(14,
            new Border { Background = C.Raised, CornerRadius = new CornerRadius(8), Width = 120, Height = 120, Child = _picture },
            Ui.Column(4, _name, _sub, _value)));

        var when = p.SafeSeen > 0 ? $"As GrowBot saw it on {Clock.Local(p.SafeSeen):d MMMM} at {Clock.Local(p.SafeSeen):HH:mm}"
            : "GrowBot hasn't looked inside yet. Open the safe in Rob Run with GrowBot running.";
        var buttons = Buttons();
        if (File.Exists(GameScreen.SafePicturePath(p))) buttons.Children.Add(Ui.Button("Screenshot", () => new SafePicture(GameScreen.SafePicturePath(p)).ShowDialog(this), "quiet"));
        buttons.Children.Add(Ui.Button("Safe settings", () =>
        {
            Close();
            openSettings();
        }, "quiet"));
        buttons.Children.Add(Ui.Button("Close", Close, "go"));

        Fill("Large safe", when,
            Ui.Row(16, store, Ui.Column(14, Ui.Card(facts, new Thickness(18, 14)), Ui.Card(picked, new Thickness(18, 14)))),
            Ui.Sides(Ui.Label("Read from the screen only. GrowBot never clicks in the safe unless it is farming.", 11, C.Faint), buttons),
            Ui.Label(p.SafeMoney > 0 ? Fmt.Money(p.SafeMoney) : "$ -", 30, C.Leaf, bold: true));
        grid.Pick(Math.Max(0, slots.FindIndex(s => s is not null)));
    }

    void Pick(int i, List<SafeSlot?> slots)
    {
        var slot = i < slots.Count ? slots[i] : null;
        _picture.Source = slot is null ? null : Bags.Value.GetValueOrDefault(slot.Kind);
        _name.Show(slot is not null ? Game.KindName(slot.Kind) : i < slots.Count ? "Empty" : "Not seen yet", slot is null ? C.Muted : C.Rarity(slot.Kind));
        _sub.Show($"Slot {i + 1}" + (slot is null ? "" : $"   Stack of {slot.Count?.ToString() ?? "?"}"));
        _value.Show(slot is not null && Game.BagPrice.ContainsKey(slot.Kind) ? Fmt.Money(slot.Worth) : "");
    }

    /// <summary>All 162 slots, drawn in one go.</summary>
    sealed class SlotGrid : Control
    {
        const double Cell = 74, Gap = 6, Step = Cell + Gap;
        static readonly Typeface Face = new("fonts:Inter#Inter"), Bold = new("fonts:Inter#Inter", weight: FontWeight.SemiBold);
        readonly IReadOnlyList<SafeSlot?> _slots;
        int _picked;

        public event Action<int>? Picked;

        public SlotGrid(IReadOnlyList<SafeSlot?> slots)
        {
            _slots = slots;
            (Width, Height) = (Game.SafeColumns * Step - Gap, Game.SafeSlots / Game.SafeColumns * Step - Gap);
            Cursor = new Cursor(StandardCursorType.Hand);
            PointerPressed += (_, e) =>
            {
                var at = e.GetPosition(this);
                var i = (int)(at.Y / Step) * Game.SafeColumns + Math.Min(Game.SafeColumns - 1, (int)(at.X / Step));
                if (i is >= 0 and < Game.SafeSlots) Pick(i);
            };
        }

        public void Pick(int i)
        {
            _picked = i;
            InvalidateVisual();
            Picked?.Invoke(i);
        }

        static FormattedText T(string text, double size, IBrush color, bool bold = false) =>
            new(text, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, bold ? Bold : Face, size, color);

        public override void Render(DrawingContext g)
        {
            for (var i = 0; i < Game.SafeSlots; i++)
            {
                var r = new Rect(i % Game.SafeColumns * Step, i / Game.SafeColumns * Step, Cell, Cell);
                var seen = i < _slots.Count;
                var slot = seen ? _slots[i] : null;
                g.DrawRectangle(slot is not null ? C.Tint(slot.Kind) : seen ? C.Surface : C.Bg,
                    i == _picked ? new Pen(C.Leaf, 2) : new Pen(slot is not null ? C.Rarity(slot.Kind) : seen ? C.Line : C.Surface), r.Deflate(0.5), 5, 5);
                if (slot is not null && Bags.Value.TryGetValue(slot.Kind, out var bag))
                    using (g.PushRenderOptions(new RenderOptions { BitmapInterpolationMode = BitmapInterpolationMode.HighQuality }))
                        g.DrawImage(bag, new Rect(r.X + 10, r.Y + 8, 54, 54));
                g.DrawText(T($"{i + 1}", 10, slot is not null ? C.Muted : seen ? C.Faint : C.Line), new Point(r.X + 6, r.Y + 5));
                if (slot is null) continue;
                var count = T(slot.Count?.ToString() ?? "?", 13, C.Text, bold: true);
                var tag = new Rect(r.Right - count.Width - 13, r.Bottom - 23, count.Width + 10, 20);
                g.DrawRectangle(C.Bg, null, tag, 4, 4);
                g.DrawText(count, new Point(tag.X + 5, tag.Center.Y - count.Height / 2));
            }
        }
    }

    sealed class SafePicture : Dialog
    {
        public SafePicture(string file) : base("Safe screenshot")
        {
            Control picture;
            try { picture = new Image { Source = new Bitmap(file), MaxWidth = 420, MaxHeight = 640 }; }
            catch (Exception e)
            {
                Log.Error("safe picture", e);
                picture = Ui.Label("The picture couldn't be opened.", color: C.Muted);
            }
            Fill("Safe screenshot", null, picture, Buttons(Ui.Button("Close", Close, "go")));
        }
    }
}
