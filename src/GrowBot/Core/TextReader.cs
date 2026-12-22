#if WINDOWS
using System.Runtime.InteropServices.WindowsRuntime;
using Windows.Globalization;
using Windows.Graphics.Imaging;
using Windows.Media.Ocr;
#endif

namespace GrowBot.Core;

/// <summary>Windows' own text reader (the one behind Snipping Tool's text button). It works offline.</summary>
internal static class TextReader
{
#if WINDOWS
    static readonly Lazy<OcrEngine?> Engine = new(() =>
    {
        var engine = ((string[])["en", "en-US", "en-GB"])
            .Select(l => new Language(l))
            .Where(OcrEngine.IsLanguageSupported)
            .Select(OcrEngine.TryCreateFromLanguage)
            .FirstOrDefault(e => e is not null) ?? OcrEngine.TryCreateFromUserProfileLanguages();
        Log.Write(engine is null ? "screen: Windows has no text reader installed" : $"screen: text reader ready ({engine.RecognizerLanguage.LanguageTag})");
        return engine;
    });

    public static ReadText? Read(Picture picture)
    {
        try
        {
            // on a worker thread, because waiting for Windows on a window's thread can lock up
            return Task.Run(async () =>
            {
                if (Engine.Value is not { } engine) return null;
                using var bmp = SoftwareBitmap.CreateCopyFromBuffer(picture.Rgba().AsBuffer(), BitmapPixelFormat.Rgba8, picture.Width, picture.Height);
                var result = await engine.RecognizeAsync(bmp);
                return new ReadText(result.Text, [.. result.Lines.SelectMany(l => l.Words)
                    .Select(w => new Word(w.Text, w.BoundingRect.X, w.BoundingRect.Y, w.BoundingRect.Width, w.BoundingRect.Height))]);
            }).GetAwaiter().GetResult();
        }
        catch (Exception e)
        {
            Log.Error("text reading", e);
            return null;
        }
    }
#else
    public static ReadText? Read(Picture picture) => null;
#endif
}
