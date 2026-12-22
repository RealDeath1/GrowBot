using System.Security.Cryptography;
using System.Text.Json.Nodes;
using GrowBot.Core;
using SkiaSharp;

namespace GrowBot.Tests;

/// <summary>
/// Compares screen reading with GrowBot 1.0 on real screenshots. Those are private, so this only runs where
/// GROWBOT_COMPARE names a folder with pictures and 1.0's answers (ref.json).
/// </summary>
public class CompareTests
{
    sealed class Recorder(Picture shot) : IMachine
    {
        public readonly List<string> Seen = [];
        public bool CanPlay => true;
        public bool IsAdmin => true;
        public bool KeyDown(string key) => false;
        public string FrontTitle() => "Rob Run";
        public Area? FrontArea() => new Area(0, 0, shot.Width, shot.Height);
        public Picture? Grab(Area a) => shot.Crop(a.X, a.Y, a.X + a.W, a.Y + a.H);
        public IInput LiveInput(Settings settings) => new DryInput();
        public ReadText? Read(Picture p)
        {
            Seen.Add($"{p.Width}x{p.Height} {Convert.ToHexString(SHA256.HashData(p.Data)).ToLowerInvariant()}");
            return new("", []);
        }
    }

    static Picture Load(string path)
    {
        using var file = SKBitmap.Decode(path);
        using var rgba = file.Copy(SKColorType.Rgba8888);
        return Picture.FromPixels(rgba.GetPixelSpan(), rgba.Width, rgba.Height, blueFirst: false);
    }

    [Fact]
    public void Sees_the_same_as_1_0()
    {
        var folder = Environment.GetEnvironmentVariable("GROWBOT_COMPARE");
        Assert.SkipWhen(folder is null, "no screenshots here");
        var wrong = new List<string>();
        foreach (var (name, want) in JsonNode.Parse(File.ReadAllText(Path.Combine(folder!, "ref.json")))!.AsObject())
        {
            var shot = Load(Path.Combine(folder!, name + ".png"));
            var all = new Area(0, 0, shot.Width, shot.Height);
            var pc = new Recorder(shot);
            var screen = new GameScreen(pc);
            void Check(string what, string was, string now) { if (was != now) wrong.Add($"{name} {what}: 1.0 {was} | now {now}"); }

            Check("safe open", $"{want!["open"]!.GetValue<bool>()}", $"{GameScreen.ShowsSafe(shot)}");
            Check("downed", $"{want["downed"]!.GetValue<bool>()}", $"{screen.IsDowned(all)}");
            Check("bag", string.Join(" ", want["bags"]!.AsArray().Select(b => $"{b![0]},{b[1]}")),
                string.Join(" ", GameScreen.FilledBagSlots(shot, all).Select(b => $"{b.X},{b.Y}")));
            Check("safe", string.Join(" ", want["slots"]!.AsArray().Select(s => s?.ToString() ?? "-")),
                string.Join(" ", screen.ReadSafeSlots(shot).Select(s => s?.Kind ?? "-")));
            // the same picture with the overlay on top, left out of the look
            var under = new Picture(shot.Width, shot.Height, 3);
            shot.Data.CopyTo(under.Data, 0);
            for (var y = 280; y < 579; y++) Array.Fill(under.Data, (byte)20, (y * shot.Width + 12) * 3, 1200);
            Check("safe open under the overlay", $"{want["open"]!.GetValue<bool>()}", $"{GameScreen.ShowsSafe(under, new Area(12, 280, 400, 299))}");
            screen.ReadMoney(all);
            screen.ReadHarvestBags(all);
            screen.ReadPlayerName(all);
            var given = want["ocr"]!.AsArray().Select(o => $"{o![0]}x{o[1]} {o[2]}").ToList();
            Check("text pictures", $"{given.Count}", $"{pc.Seen.Count}");
            for (var i = 0; i < Math.Min(given.Count, pc.Seen.Count); i++) Check($"text picture {i}", given[i], pc.Seen[i]);
        }
        Assert.True(wrong.Count == 0, $"{wrong.Count} differences\n" + string.Join("\n", wrong.Take(25)));
    }
}
