using Avalonia;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using GrowBot.Core;
using SkiaSharp;

namespace GrowBot.UI;

/// <summary>
/// Paints the grow room picture: the empty room, then every table with its upgrades and plants. Tables you don't own are
/// grey, and tables that are still growing are a little dimmer than ready ones.
/// </summary>
internal static class RoomArt
{
    public const int Width = 1670, Height = 942;

    /// <summary>The room itself, without the empty edge around it.</summary>
    public static readonly PixelRect View = new(8, 6, 1653, 930);

    public static readonly Rect[] Tables =
        [.. from top in (double[])[207, 417, 627] from left in (double[])[350, 965] select new Rect(left, top, 360, 209)];
    public static readonly Rect Safe = new(385, 53, 165, 174), Board = new(617, 44, 430, 148);

    // Each table picture is 543 x 362. These are the middles of its holes, for every mix of upgrades (1 fan, 2 pump, 4 UV).
    static readonly (int[] X, int[] Y)[] Holes =
    [
        ([165, 276, 390], [145, 226]), ([170, 277, 385], [145, 226]), ([163, 275, 389], [143, 225]), ([182, 284, 390], [124, 206]),
        ([161, 267, 377], [143, 225]), ([171, 276, 385], [124, 206]), ([164, 276, 386], [131, 213]), ([173, 279, 391], [131, 213]),
    ];

    // The outline of the fan, which is drawn again over the plants so leaves never cover it.
    static readonly Dictionary<int, int[]> FanOutline = new()
    {
        [1] = [38, 149, 43, 137, 49, 109, 57, 96, 68, 86, 80, 78, 94, 74, 103, 75, 115, 80, 125, 88, 133, 99, 138, 112, 141, 126, 141, 139, 137, 153, 130, 167, 121, 179, 108, 189, 96, 195, 85, 200, 76, 203, 65, 198, 57, 190, 51, 179, 47, 166, 40, 161],
        [3] = [44, 127, 50, 113, 58, 92, 65, 78, 77, 65, 89, 55, 102, 51, 116, 52, 127, 57, 138, 65, 146, 76, 151, 89, 154, 103, 153, 117, 149, 131, 142, 145, 132, 157, 121, 166, 107, 173, 95, 177, 84, 179, 73, 175, 64, 166, 59, 155, 56, 143, 47, 142],
        [5] = [35, 128, 41, 114, 47, 91, 55, 77, 67, 66, 79, 59, 92, 54, 102, 55, 114, 60, 124, 68, 132, 79, 137, 91, 140, 105, 139, 119, 135, 133, 128, 147, 119, 159, 106, 169, 95, 175, 84, 180, 74, 181, 64, 177, 55, 169, 49, 158, 45, 145, 38, 141],
        [7] = [37, 132, 43, 119, 49, 97, 58, 83, 70, 74, 80, 67, 92, 63, 104, 64, 116, 69, 125, 77, 133, 88, 138, 100, 140, 114, 139, 128, 135, 142, 129, 155, 119, 166, 106, 176, 94, 181, 83, 186, 73, 187, 64, 183, 55, 175, 49, 164, 46, 151, 39, 146],
    };

    static readonly (int X, int Y)[] Anchors = [(530, 298), (1145, 298), (530, 508), (1145, 508), (530, 718), (1145, 718)];
    const float TableScale = 0.70f;
    static readonly SKSamplingOptions Smooth = new(SKFilterMode.Linear, SKMipmapMode.Linear);

    static readonly Dictionary<string, SKImage> Images = [];

    static SKImage Image(string name)
    {
        lock (Images)
        {
            if (Images.TryGetValue(name, out var img)) return img;
            using var file = AssetLoader.Open(new Uri($"avares://GrowBot/Assets/{name.ToLowerInvariant()}.webp"));
            using var data = SKData.Create(file);
            return Images[name] = SKImage.FromEncodedData(data).ToRasterImage(true);
        }
    }

    /// <summary>What a table looks like. Two rooms with the same looks share one picture.</summary>
    public readonly record struct TableLook(bool Owned, bool Ready, int Upgrades, string Plants);

    public static TableLook Look(Table t, double now) => !t.Active ? default : new TableLook(true, t.IsReady(now),
        (t.Has(Game.Fan) ? 1 : 0) | (t.Has(Game.Pump) ? 2 : 0) | (t.Has(Game.Uv) ? 4 : 0),
        string.Concat(t.Plants().Select(p => p[0])));

    /// <summary>The whole room at the asked width, in screen pixels. Safe to call from any thread.</summary>
    public static Bitmap Paint(IReadOnlyList<TableLook> looks, int width)
    {
        var height = Math.Max(1, (int)Math.Round((double)width * View.Height / View.Width));
        using var bmp = new SKBitmap(new SKImageInfo(width, height, SKColorType.Bgra8888, SKAlphaType.Premul));
        using (var g = new SKCanvas(bmp))
        {
            g.Clear(SKColors.Transparent);
            g.Scale((float)width / View.Width, (float)height / View.Height);
            g.Translate(-View.X, -View.Y);
            g.DrawImage(Image("room"), SKRect.Create(Width, Height), Smooth);
            for (var i = 0; i < looks.Count; i++) DrawTable(g, looks[i], Anchors[i]);
            for (var i = 0; i < looks.Count; i++)
                if (looks[i] is { Owned: true, Ready: false }) Dim(g, looks, i);
        }
        return new Bitmap(PixelFormat.Bgra8888, AlphaFormat.Premul, bmp.GetPixels(), new PixelSize(width, height), new Vector(96, 96), bmp.RowBytes);
    }

    static void DrawTable(SKCanvas g, TableLook look, (int X, int Y) anchor)
    {
        var (xs, ys) = Holes[look.Upgrades];
        g.Save();
        g.Translate(anchor.X, anchor.Y);
        g.Scale(TableScale);
        g.Translate(-xs[1], -ys[0]);
        var table = Image($"table{look.Upgrades}");
        using var grey = look.Owned ? null : new SKPaint { ColorFilter = Colours(0, 0.47f) };
        g.DrawImage(table, SKRect.Create(table.Width, table.Height), Smooth, grey);
        for (var i = 0; i < (look.Plants?.Length ?? 0); i++)
        {
            var plant = Image(look.Plants![i] switch { 'U' => Game.Uncommon, 'E' => Game.Epic, _ => Game.Legendary });
            g.DrawImage(plant, SKRect.Create(xs[i % 3] - plant.Width / 2f, ys[i / 3] - plant.Height * 0.78f, plant.Width, plant.Height), Smooth);
        }
        if (FanOutline.TryGetValue(look.Upgrades, out var points))
        {
            using var fan = new SKPath();
            fan.AddPoly([.. points.Chunk(2).Select(p => new SKPoint(p[0], p[1]))]);
            g.ClipPath(fan, antialias: true);
            g.DrawImage(table, SKRect.Create(table.Width, table.Height), Smooth);
        }
        g.Restore();
    }

    /// <summary>Paints a table and the floor around it again, dimmer, with soft edges.</summary>
    static void Dim(SKCanvas g, IReadOnlyList<TableLook> looks, int i)
    {
        var r = Tables[i];
        var spot = SKRect.Create((float)r.X - 16, (float)r.Y - 40, (float)r.Width + 32, (float)r.Height + 58);
        using var fade = new SKPaint { ColorFilter = Colours(0.7f, 0.72f) };
        var whole = SKRect.Inflate(spot, 24, 24);
        g.SaveLayer(whole, null);
        g.SaveLayer(whole, fade);
        g.DrawImage(Image("room"), SKRect.Create(Width, Height), Smooth);
        for (var j = 0; j < looks.Count; j++)
            if (Math.Abs(j - i) <= 2 && j % 2 == i % 2) DrawTable(g, looks[j], Anchors[j]);
        g.Restore();
        using var blur = SKMaskFilter.CreateBlur(SKBlurStyle.Normal, 8);
        using var mask = new SKPaint { BlendMode = SKBlendMode.DstIn };
        g.SaveLayer(whole, mask);
        using (var shape = new SKPaint { Color = SKColors.White, MaskFilter = blur, IsAntialias = true }) g.DrawRoundRect(spot, 14, 14, shape);
        g.Restore();
        g.Restore();
    }

    /// <summary>Less colour (0 is grey) and less light.</summary>
    static SKColorFilter Colours(float colour, float light)
    {
        const float r = 0.299f, green = 0.587f, b = 0.114f;
        float s = colour, n = 1 - colour, l = light;
        return SKColorFilter.CreateColorMatrix(
        [
            l * (n * r + s), l * n * green, l * n * b, 0, 0,
            l * n * r, l * (n * green + s), l * n * b, 0, 0,
            l * n * r, l * n * green, l * (n * b + s), 0, 0,
            0, 0, 0, 1, 0,
        ]);
    }
}
