using System.Text.RegularExpressions;

namespace GrowBot.Core;

/// <summary>
/// Reads Rob Run's screen: the safe, the bag, the "+4 Harvest Bag" notes, your name and the FAIL! screen.
/// Spots were measured on a 1439 x 1079 screenshot. The game's menus sit in the middle and scale with the
/// window's height, so every spot is placed from the middle (or from the edge it's pinned to).
/// </summary>
public sealed partial class GameScreen(IMachine machine)
{
    const double RefW = 1439, RefH = 1079;
    const int Columns = 6, Rows = 9;
    const double StepX = 62.2, StepY = 62.0;

    static readonly (int X1, int Y1, int X2, int Y2)
        MoneyBox = (560, 220, 754, 244),     // "$360.000" at the top right of LARGE SAFE; wide on the left for millions
        PanelBox = (352, 208, 772, 878),     // all of the LARGE SAFE panel
        PopupBox = (1150, 580, 1335, 830),   // "+4 Harvest Bag", pinned to the right edge
        NameBox = (48, 986, 240, 1012),      // your name, pinned to the bottom left
        DownedStrip = (538, 0, 902, 1079),   // the black strip on the FAIL! screen
        DownedText = (676, 424, 764, 474);   // the red FAIL! on it

    static readonly (double X, double Y) BagFirst = (812, 286), SafeFirst = (398, 285);

    // spots on the grey frame around the safe and the bag; all of them match only when the safe is open
    static readonly (int X, int Y)[] FrameSpots =
    [
        .. Enumerable.Range(0, 10).Select(i => (470 + i * 20, 232)),
        .. Enumerable.Range(0, 14).Select(i => (358, 280 + i * 40)),
        .. Enumerable.Range(0, 8).Select(i => (900 + i * 25, 232)),
    ];
    static readonly (int R, int G, int B) FrameColour = (57, 57, 54);

    /// <summary>Your name as last read from the game, for the alerts.</summary>
    public string PlayerName { get; private set; } = "";

    static int Round(double v) => (int)Math.Round(v);

    internal static (int X, int Y) Middle(double x, double y, Area a)
    {
        var k = a.H / RefH;
        return (Round(a.X + a.W / 2.0 + (x - RefW / 2) * k), Round(a.Y + a.H / 2.0 + (y - RefH / 2) * k));
    }

    static (int X, int Y) PinnedRight(double x, double y, Area a)
    {
        var k = a.H / RefH;
        return (Round(a.X + a.W - (RefW - x) * k), Round(a.Y + a.H / 2.0 + (y - RefH / 2) * k));
    }

    static (int X, int Y) PinnedBottomLeft(double x, double y, Area a)
    {
        var k = a.H / RefH;
        return (Round(a.X + x * k), Round(a.Y + a.H - (RefH - y) * k));
    }

    static Area Between((int X, int Y) a, (int X, int Y) b) => new(a.X, a.Y, b.X - a.X, b.Y - a.Y);

    static Area MiddleBox((int X1, int Y1, int X2, int Y2) b, Area a) => Between(Middle(b.X1, b.Y1, a), Middle(b.X2, b.Y2, a));

    public Picture? Shot(Area a) => machine.Grab(a);

    string? TextIn(Area box, int zoom, string? saveAs = null)
    {
        if (machine.Grab(box) is not { } img) return null;
        var big = img.Grey().Resize(img.Width * zoom, img.Height * zoom);
        if (saveAs is not null) TrySave(big, AppInfo.PathOf(saveAs));
        return machine.Read(big)?.Text;
    }

    static bool TrySave(Picture p, string path)
    {
        try { p.SavePng(path); return true; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Log.Error($"couldn't save {Path.GetFileName(path)}", e);
            return false;
        }
    }

    // -- being downed ------------------------------------------------------------

    public bool IsDowned(Area a)
    {
        var strip = MiddleBox(DownedStrip, a) with { Y = a.Y, H = a.H };
        return machine.Grab(strip) is { } img && ShowsFail(img, a.H / RefH);
    }

    /// <summary>A pure black strip with red text at the FAIL! spot.</summary>
    internal static bool ShowsFail(Picture strip, double k)
    {
        foreach (var fy in (double[])[0.08, 0.2, 0.75, 0.9])
            foreach (var fx in (double[])[0.08, 0.3, 0.7, 0.92])
            {
                var (r, g, b) = strip.At(Math.Min(strip.Width - 1, (int)(strip.Width * fx)), Math.Min(strip.Height - 1, (int)(strip.Height * fy)));
                if (Math.Max(r, Math.Max(g, b)) > 18) return false;
            }
        var text = strip.Crop(Round((DownedText.X1 - DownedStrip.X1) * k), Round(DownedText.Y1 * k),
            Round((DownedText.X2 - DownedStrip.X1) * k), Round(DownedText.Y2 * k));
        var red = 0;
        for (var i = 0; i < text.Data.Length; i += 3)
            if (text.Data[i] > 170 && text.Data[i + 1] < 110 && text.Data[i + 2] < 110) red++;
        return red > text.Width * text.Height * 0.04;
    }

    // -- text --------------------------------------------------------------------

    public void ReadPlayerName(Area a)
    {
        var text = TextIn(Between(PinnedBottomLeft(NameBox.X1, NameBox.Y1, a), PinnedBottomLeft(NameBox.X2, NameBox.Y2, a)), 3)?.Trim();
        if (string.IsNullOrEmpty(text)) return;
        var name = NotInNames().Replace(text.Split('\n')[0], "").Trim(' ', '.', '-');
        Log.Write($"screen: player name text '{text}' -> '{name}'");
        if (name.Length is >= 2 and <= 32) PlayerName = name;
    }

    /// <summary>Adds up the "+4 Harvest Bag" notes that show after a harvest.</summary>
    public int? ReadHarvestBags(Area a)
    {
        var text = TextIn(Between(PinnedRight(PopupBox.X1, PopupBox.Y1, a), PinnedRight(PopupBox.X2, PopupBox.Y2, a)), 3);
        if (text is null) return null;
        var bags = CountBags(text);
        Log.Write($"screen: harvest text '{text}' -> {bags}");
        return bags;
    }

    internal static int? CountBags(string text)
    {
        var sum = HarvestNote().Matches(text).Sum(m => int.Parse(m.Groups[1].Value));
        return sum > 0 ? sum : null;
    }

    public long? ReadMoney(Area a, string? saveAs = null)
    {
        var text = TextIn(MiddleBox(MoneyBox, a), 4, saveAs);
        if (text is null) return null;
        var money = ParseMoney(text);
        Log.Write($"screen: safe money text '{text}' -> {money?.ToString() ?? "nothing"}");
        return money;
    }

    /// <summary>"$1.360.000" is 1360000. Short forms like "$1.36M" work too.</summary>
    internal static long? ParseMoney(string text)
    {
        var t = text.Replace(" ", "").Replace('O', '0').Replace('o', '0');
        var m = MoneyText().Match(t);
        if (!m.Success) return null;
        var number = m.Groups[1].Value.TrimEnd('.', ',');
        var groups = number.Split('.', ',');
        // The game writes $725.000. A "$" misread as 9, 5 or 8 puts an extra digit in front: drop it.
        if (groups.Length > 1 && groups[0].Length > 3 && groups.Skip(1).All(g => g.Length == 3))
        {
            groups[0] = groups[0][^3..];
            number = string.Join('.', groups);
        }
        var unit = m.Index + m.Length < t.Length ? char.ToUpperInvariant(t[m.Index + m.Length]) : ' ';
        var times = unit switch { 'K' => 1e3, 'M' => 1e6, 'B' => 1e9, _ => 0 };
        if (times > 0 && Fmt.Number(number) is { } v) return (long)Math.Round(v * times);
        return long.TryParse(string.Concat(groups), out var whole) ? whole : null;
    }

    // -- the safe ----------------------------------------------------------------

    /// <summary>Whether the safe screen is up. Spots under GrowBot's own overlay are left out.</summary>
    public bool SafeIsOpen(Area a, Area? overlay = null) =>
        machine.Grab(a) is { } shot && ShowsSafe(shot, overlay is { } o ? o with { X = o.X - a.X, Y = o.Y - a.Y } : null);

    internal static bool ShowsSafe(Picture shot, Area? overlay = null)
    {
        var a = new Area(0, 0, shot.Width, shot.Height);
        var spots = FrameSpots.Select(s => Middle(s.X, s.Y, a))
            .Where(s => overlay is not { } o || s.X < o.X || s.Y < o.Y || s.X >= o.X + o.W || s.Y >= o.Y + o.H).ToList();
        if (spots.Count < 12) return false; // too few left to be sure
        var match = spots.Count(s =>
        {
            var (x, y) = s;
            var (r, g, b) = shot.At(Math.Clamp(x, 0, shot.Width - 1), Math.Clamp(y, 0, shot.Height - 1));
            return Math.Abs(r - FrameColour.R) <= 8 && Math.Abs(g - FrameColour.G) <= 8 && Math.Abs(b - FrameColour.B) <= 8;
        });
        return match >= spots.Count * 0.8;
    }

    static IEnumerable<(int X, int Y)> Grid((double X, double Y) first, Area a) =>
        from r in Enumerable.Range(0, Rows)
        from c in Enumerable.Range(0, Columns)
        select Middle(first.X + c * StepX, first.Y + r * StepY, a);

    /// <summary>Your bag's slots that have something in them, in screen pixels.</summary>
    public List<(int X, int Y)>? FilledBagSlots(Area a) => machine.Grab(a) is { } shot ? FilledBagSlots(shot, a) : null;

    internal static List<(int X, int Y)> FilledBagSlots(Picture shot, Area a) =>
        [.. Grid(BagFirst, a).Where(p => Filled(shot, p.X - a.X, p.Y - a.Y))];

    /// <summary>A slot with bags in it is bright or purple. Empty and locked slots are flat dark grey.</summary>
    static bool Filled(Picture shot, int x, int y)
    {
        var r = Math.Max(4, Round(22 * shot.Height / RefH));
        var (red, green, blue) = shot.Crop(x - r, y - r, x + r, y + r).Average();
        return (red + green + blue) / 3.0 > 62 || blue - green > 15;
    }

    /// <summary>The colour behind the bag says which kind it is.</summary>
    static string KindAt(Picture shot, int x, int y)
    {
        var k = shot.Height / RefH;
        int d = Round(24 * k), r = Math.Max(2, Round(4 * k));
        var (red, green, blue) = shot.Crop(x - d - r, y + d - 3 * r, x - d + r, y + d - r).Average();
        if (blue > green + 18 && red > green + 12) return Game.Epic;
        if (green > red + 8 && green > blue + 8) return Game.Uncommon;
        if (red > blue + 25 && green > blue + 15) return Game.Legendary;
        return Game.Item;
    }

    /// <summary>Every slot on screen: null when empty.</summary>
    internal List<SafeSlot?> ReadSafeSlots(Picture shot)
    {
        var a = new Area(0, 0, shot.Width, shot.Height);
        var k = shot.Height / RefH;
        var cells = Grid(SafeFirst, a).ToList();
        var slots = cells.Select(c => Filled(shot, c.X, c.Y) ? new SafeSlot(KindAt(shot, c.X, c.Y), null) : null).ToList();
        if (slots.All(s => s is null)) return slots;

        // one reading of the whole grid; each number goes to the slot it sits in
        var box = MiddleBox(PanelBox, a);
        var grid = shot.Crop(box.X, box.Y, box.X + box.W, box.Y + box.H).Grey().Resize(box.W * 2, box.H * 2);
        foreach (var w in machine.Read(grid)?.Words ?? [])
        {
            var digits = string.Concat(w.Text.Where(char.IsAsciiDigit));
            if (!int.TryParse(digits, out var n) || n is < 1 or > 999) continue;
            double cx = box.X + (w.X + w.W / 2) / 2, cy = box.Y + (w.Y + w.H / 2) / 2;
            var i = cells.FindIndex(c => Math.Abs(cx - c.X) < 31 * k && Math.Abs(cy - c.Y) < 31 * k);
            if (i >= 0 && slots[i] is { Count: null } s) s.Count = n;
        }

        // The reader often misses single digits in a big picture, so those slots get read on their own: dark on white, zoomed in.
        for (var i = 0; i < cells.Count; i++)
        {
            if (slots[i] is not { Count: null } s) continue;
            var (x, y) = cells[i];
            var corner = shot.Crop(Round(x + 4 * k), Round(y + 6 * k), Round(x + 30 * k), Round(y + 30 * k)).Grey().Map(v => (byte)(v > 170 ? 255 : 0));
            var text = machine.Read(corner.Resize(corner.Width * 6, corner.Height * 6).Map(v => (byte)(255 - v)).Border(30, 255))?.Text ?? "";
            s.Count = ParseCount(text);
            Log.Write($"safe slots: slot {i + 1} read on its own: '{text}' -> {s.Count?.ToString() ?? "?"}");
        }
        Log.Write($"safe slots: {slots.Count(s => s is not null)} filled, {slots.Count(s => s?.Count is not null)} counted");
        return slots;
    }

    internal static int? ParseCount(string text)
    {
        var digits = string.Concat(text.Where(char.IsAsciiDigit));
        if (digits == "")
            digits = string.Concat(text.Trim().Select(c => c switch
            {
                'l' or 'I' or '|' => "1", 'O' or 'o' => "0", 'S' or 's' => "5", 'B' => "8", 'Z' or 'z' => "2", _ => "",
            }));
        return int.TryParse(digits, out var n) && n is >= 1 and <= 999 ? n : null;
    }

    /// <summary>If exactly one stack couldn't be read, works it out from what the safe says it's worth.</summary>
    internal static void FillMissingCount(IReadOnlyList<SafeSlot?> slots, long? worth)
    {
        if (worth is not > 0 || slots.Any(s => s is not null && !Game.BagPrice.ContainsKey(s.Kind))) return;
        var unread = slots.Where(s => s is { Count: null }).ToList();
        if (unread.Count != 1) return;
        var price = Game.BagPrice[unread[0]!.Kind];
        var rest = worth.Value - slots.Sum(s => s?.Worth ?? 0);
        if (rest <= 0 || rest % price != 0 || rest / price > 999) return;
        unread[0]!.Count = (int)(rest / price);
        Log.Write($"safe slots: worked out the unread stack from the safe's worth: {unread[0]!.Count}");
    }

    public static string SafePicturePath(Profile p) => AppInfo.PathOf($"safe_{p.Id}.png");

    /// <summary>What's in the open safe. Also keeps a picture of it for the safe window.</summary>
    public SafeLook? LookInSafe(Area a, Profile p, long? worth)
    {
        if (machine.Grab(a) is not { } shot) return null;
        var box = MiddleBox(PanelBox, new Area(0, 0, shot.Width, shot.Height));
        if (!TrySave(shot.Crop(box.X, box.Y, box.X + box.W, box.Y + box.H), SafePicturePath(p))) return null;
        var slots = ReadSafeSlots(shot);
        FillMissingCount(slots, worth);
        return new SafeLook(slots, Clock.Now);
    }

    /// <summary>For Check in Settings: looks at the open safe once and saves a picture of what GrowBot sees.</summary>
    public (bool Ok, string Message, long? Money, SafeLook? Look) CheckSafe(Area? area, Profile? p)
    {
        if (area is not { } a || machine.Grab(a) is not { } shot) return (false, "Couldn't find the game window.", null, null);
        var money = ReadMoney(a, "safe_check_money.png");
        var look = p is null ? null : LookInSafe(a, p, money);
        var filled = FilledBagSlots(shot, a);
        using var bmp = shot.ToBitmap();
        using (var canvas = new SkiaSharp.SKCanvas(bmp))
        {
            using var pen = new SkiaSharp.SKPaint { Style = SkiaSharp.SKPaintStyle.Stroke, StrokeWidth = 2, Color = new(255, 60, 60), IsAntialias = true };
            var m = MiddleBox(MoneyBox, new Area(0, 0, a.W, a.H));
            canvas.DrawRect(m.X, m.Y, m.W, m.H, pen);
            foreach (var s in Grid(BagFirst, a))
            {
                pen.Color = filled.Contains(s) ? new(80, 230, 120) : new(90, 150, 255);
                canvas.DrawCircle(s.X - a.X, s.Y - a.Y, 6, pen);
            }
        }
        TrySave(Picture.FromPixels(bmp.GetPixelSpan(), bmp.Width, bmp.Height, blueFirst: false), AppInfo.PathOf("safe_check.png"));
        var bags = $"{Fmt.Plural(filled.Count, "bag slot")} with bags. Picture saved as safe_check.png.";
        return money is { } v ? (true, $"Read {Fmt.Money(v)}, {bags}", money, look)
            : (false, $"Couldn't read the money. Is the safe open? {bags}", null, look);
    }

    [GeneratedRegex(@"[^\w\[\]\-. ]")] private static partial Regex NotInNames();
    [GeneratedRegex(@"(\d{1,2})\s*[Hh]arv")] private static partial Regex HarvestNote();
    [GeneratedRegex(@"\$?(\d[\d.,]*)")] private static partial Regex MoneyText();
}

/// <summary>One look inside the safe.</summary>
public sealed record SafeLook(List<SafeSlot?> Slots, double Time)
{
    public int Stacks => Slots.Count(s => s is not null);

    /// <summary>What the bags are worth, when every stack could be counted.</summary>
    public long? Worth => Stacks > 0 && Slots.All(s => s is null || (s.Count is not null && Game.BagPrice.ContainsKey(s.Kind)))
        ? Slots.Sum(s => s?.Worth ?? 0) : null;

    public void SaveTo(Profile p) => (p.SafeSlots, p.SafeStacks, p.SafeSeen) = (Slots, Stacks, Time);
}
