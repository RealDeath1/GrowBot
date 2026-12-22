using SkiaSharp;

namespace GrowBot.Core;

/// <summary>
/// A plain picture: 3 bytes per pixel for colour or 1 for grey. Resizing follows Pillow step for step, because the
/// colour limits for reading the game's screen were measured with it.
/// </summary>
public sealed class Picture(int width, int height, int channels)
{
    public int Width { get; } = width;
    public int Height { get; } = height;
    public int Channels { get; } = channels;
    public byte[] Data { get; } = new byte[width * height * channels];

    public (int R, int G, int B) At(int x, int y)
    {
        var i = (y * Width + x) * Channels;
        return Channels == 1 ? (Data[i], Data[i], Data[i]) : (Data[i], Data[i + 1], Data[i + 2]);
    }

    /// <summary>Cuts out a part. Anything outside the picture is black.</summary>
    public Picture Crop(int x1, int y1, int x2, int y2)
    {
        var o = new Picture(Math.Max(0, x2 - x1), Math.Max(0, y2 - y1), Channels);
        var from = Math.Max(0, -x1);
        var to = Math.Min(o.Width, Width - x1);
        if (to <= from) return o;
        for (var y = Math.Max(0, -y1); y < Math.Min(o.Height, Height - y1); y++)
            Array.Copy(Data, ((y + y1) * Width + x1 + from) * Channels, o.Data, (y * o.Width + from) * Channels, (to - from) * Channels);
        return o;
    }

    public Picture Grey()
    {
        if (Channels == 1) return this;
        var o = new Picture(Width, Height, 1);
        for (int i = 0, j = 0; i < o.Data.Length; i++, j += 3)
            o.Data[i] = (byte)((Data[j] * 19595 + Data[j + 1] * 38470 + Data[j + 2] * 7471 + 0x8000) >> 16);
        return o;
    }

    public Picture Map(Func<byte, byte> f)
    {
        var o = new Picture(Width, Height, Channels);
        for (var i = 0; i < Data.Length; i++) o.Data[i] = f(Data[i]);
        return o;
    }

    public Picture Border(int size, byte fill)
    {
        var o = new Picture(Width + 2 * size, Height + 2 * size, Channels);
        Array.Fill(o.Data, fill);
        for (var y = 0; y < Height; y++)
            Array.Copy(Data, y * Width * Channels, o.Data, ((y + size) * o.Width + size) * Channels, Width * Channels);
        return o;
    }

    public (int R, int G, int B) Average() => Resize(1, 1, Triangle, 1).At(0, 0);

    public Picture Resize(int w, int h) => Resize(w, h, Cubic, 2);

    static double Triangle(double x) => Math.Max(0, 1 - Math.Abs(x));

    static double Cubic(double x)
    {
        const double a = -0.5;
        x = Math.Abs(x);
        return x < 1 ? ((a + 2) * x - (a + 3)) * x * x + 1 : x < 2 ? (((x - 5) * x + 8) * x - 4) * a : 0;
    }

    Picture Resize(int w, int h, Func<double, double> filter, double support)
    {
        if (Width == 0 || Height == 0) return new Picture(w, h, Channels);
        var across = w == Width ? this : Pass(w, Height, Weights(Width, w, filter, support), vertical: false);
        return h == Height ? across : across.Pass(w, h, Weights(Height, h, filter, support), vertical: true);
    }

    const int Bits = 22;

    static (int First, int[] K)[] Weights(int from, int to, Func<double, double> filter, double support)
    {
        var scale = (double)from / to;
        var stretch = Math.Max(1, scale);
        var reach = support * stretch;
        var all = new (int, int[])[to];
        for (var i = 0; i < to; i++)
        {
            var centre = (i + 0.5) * scale;
            var first = Math.Max(0, (int)(centre - reach + 0.5));
            var last = Math.Min(from, (int)(centre + reach + 0.5));
            var k = new double[last - first];
            for (var x = 0; x < k.Length; x++) k[x] = filter((x + first - centre + 0.5) / stretch);
            var sum = k.Sum();
            all[i] = (first, Array.ConvertAll(k, v => (int)(v / sum * (1 << Bits) + (v < 0 ? -0.5 : 0.5))));
        }
        return all;
    }

    Picture Pass(int w, int h, (int First, int[] K)[] weights, bool vertical)
    {
        var o = new Picture(w, h, Channels);
        var step = vertical ? Width * Channels : Channels;
        for (var y = 0; y < h; y++)
            for (var x = 0; x < w; x++)
            {
                var (first, k) = weights[vertical ? y : x];
                var start = vertical ? (first * Width + x) * Channels : (y * Width + first) * Channels;
                for (var c = 0; c < Channels; c++)
                {
                    var sum = 1 << (Bits - 1);
                    for (int j = 0, at = start + c; j < k.Length; j++, at += step) sum += Data[at] * k[j];
                    o.Data[(y * w + x) * Channels + c] = (byte)Math.Clamp(sum >> Bits, 0, 255);
                }
            }
        return o;
    }

    /// <summary>The pixels as red, green, blue, 255.</summary>
    public byte[] Rgba()
    {
        var o = new byte[Width * Height * 4];
        for (int i = 0, j = 0; j < o.Length; i += Channels, j += 4)
        {
            o[j] = Data[i];
            o[j + 1] = Data[Channels == 1 ? i : i + 1];
            o[j + 2] = Data[Channels == 1 ? i : i + 2];
            o[j + 3] = 255;
        }
        return o;
    }

    public static Picture FromPixels(ReadOnlySpan<byte> four, int w, int h, bool blueFirst)
    {
        var o = new Picture(w, h, 3);
        var (r, b) = blueFirst ? (2, 0) : (0, 2);
        for (int i = 0, j = 0; i < o.Data.Length; i += 3, j += 4)
        {
            o.Data[i] = four[j + r];
            o.Data[i + 1] = four[j + 1];
            o.Data[i + 2] = four[j + b];
        }
        return o;
    }

    public SKBitmap ToBitmap()
    {
        var bmp = new SKBitmap(new SKImageInfo(Width, Height, SKColorType.Rgba8888, SKAlphaType.Opaque));
        Rgba().CopyTo(bmp.GetPixelSpan());
        return bmp;
    }

    public void SavePng(string path)
    {
        using var bmp = ToBitmap();
        using var file = File.Create(path);
        bmp.Encode(file, SKEncodedImageFormat.Png, 100);
    }
}
