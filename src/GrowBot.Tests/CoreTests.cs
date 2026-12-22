using GrowBot.Core;

namespace GrowBot.Tests;

public class CoreTests
{
    [Theory]
    [InlineData("$738.000", 738_000L)]
    [InlineData("9738.000", 738_000L)] // the "$" read as a 9
    [InlineData("$1.360.000", 1_360_000L)]
    [InlineData("$1.36M", 1_360_000L)]
    [InlineData("$250K", 250_000L)]
    [InlineData("$ 12.500", 12_500L)]
    [InlineData("$7.OOO", 7_000L)]
    [InlineData("$725.000.", 725_000L)]
    [InlineData("$0", 0L)]
    [InlineData("abc", null)]
    [InlineData("", null)]
    public void Money(string text, long? want) => Assert.Equal(want, GameScreen.ParseMoney(text));

    [Theory]
    [InlineData("10", 10)]
    [InlineData("l", 1)]
    [InlineData("S", 5)]
    [InlineData("0", null)]
    [InlineData("", null)]
    public void Stack_counts(string text, int? want) => Assert.Equal(want, GameScreen.ParseCount(text));

    [Fact]
    public void The_safe_is_seen_with_the_overlay_on_top()
    {
        var shot = new Picture(1439, 1079, 3);
        Array.Fill(shot.Data, (byte)56);
        var overlay = new Area(12, 280, 400, 299); // where it is by default, over the safe's left edge
        for (var y = overlay.Y; y < overlay.Y + overlay.H; y++) Array.Fill(shot.Data, (byte)20, (y * 1439 + overlay.X) * 3, overlay.W * 3);
        Assert.False(GameScreen.ShowsSafe(shot));
        Assert.True(GameScreen.ShowsSafe(shot, overlay));
        Assert.False(GameScreen.ShowsSafe(shot, new Area(0, 0, 1439, 1079)));
    }

    [Fact]
    public void Harvest_notes_add_up() => Assert.Equal(9, GameScreen.CountBags("+4 Harvest Bag\n+ 5 Harvest Bag"));

    [Fact]
    public void One_unread_stack_is_worked_out_from_the_worth()
    {
        List<SafeSlot?> slots = [new(Game.Epic, 10), null, new(Game.Uncommon, null)];
        GameScreen.FillMissingCount(slots, 10L * Game.BagPrice[Game.Epic] + 3L * Game.BagPrice[Game.Uncommon]);
        Assert.Equal(3, slots[2]!.Count);
    }

    [Theory]
    [InlineData(null, null)]
    [InlineData(100L, null)]
    [InlineData(9_000L, 9_000L)]
    [InlineData(900_000L, null)]
    public void Money_far_from_the_estimate_isnt_believed(long? gained, long? want) => Assert.Equal(want, Engine.Believable(gained, 10_000));

    [Fact]
    public void Bags_are_shared_over_the_bushes()
    {
        var t = new Table { Bushes = new() { [Game.Uncommon] = 1, [Game.Epic] = 2, [Game.Legendary] = 3 } };
        for (var n = 1; n < 40; n++)
        {
            var share = Engine.Share(n, t);
            Assert.Equal(n, share.Values.Sum());
            Assert.All(share.Values, v => Assert.True(v >= 0));
        }
    }

    [Fact]
    public void A_route_is_cut_at_each_harvest()
    {
        List<KeyPress> route = [new("w", 0, 2), new("e", 1.5, 3), new("d", 2.5, 4), new("e", 5, 6), new("s", 6.5, 7)];
        var (walks, stops) = Routes.Split(route, "e");
        Assert.Equal(2, stops);
        Assert.Equal([new("w", 0, 1.5)], walks[0]);
        Assert.Equal([new("d", 0, 1)], walks[1]);
        Assert.Equal([new("s", 0.5, 1)], walks[2]);
    }

    [Theory]
    [InlineData("v1.10.0", "1.9.0", true)]
    [InlineData("v2.0.0", "2.0.0-test1", true)]
    [InlineData("v2.0.0-test1", "2.0.0", false)]
    [InlineData("v1.0.3", "2.0.0-test1", false)]
    [InlineData("v2.0.0", "2.0.0", false)]
    public void Newer_versions(string tag, string current, bool want) => Assert.Equal(want, Updater.IsNewer(tag, current));

    [Fact]
    public async Task A_damaged_download_is_refused()
    {
        var file = AppInfo.PathOf("x.exe");
        var good = "MZ and the rest"u8.ToArray();
        var sha = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(good));
        var v = new NewVersion("9", "", "", good.Length, sha);
        await File.WriteAllBytesAsync(file, good);
        await Updater.Verify(file, v);
        await Assert.ThrowsAsync<InvalidDataException>(() => Updater.Verify(file, v with { Size = 99 }));
        await Assert.ThrowsAsync<InvalidDataException>(() => Updater.Verify(file, v with { Sha256 = new string('0', 64) }));
    }

    [Fact]
    public void Upgrades_speed_up_the_slowest_bush()
    {
        var t = new Table { Upgrades = [Game.Fan, Game.Pump, Game.Uv] };
        Assert.Equal(40, t.GrowMinutes(new Profile().GrowMin), 3);
        t.GrowOverride = 35;
        Assert.Equal(35, t.GrowMinutes(new Profile().GrowMin));
    }
}
