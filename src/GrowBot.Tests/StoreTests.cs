using System.Text.Json.Nodes;
using GrowBot.Core;

namespace GrowBot.Tests;

/// <summary>Files from GrowBot 1.0 have to load with nothing lost. The fixture was written by 1.0's own code.</summary>
public class StoreTests
{
    static string Old => File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Fixtures", "profiles-1.0.json"));

    static Store LoadText(string text)
    {
        Setup.NewFolder();
        File.WriteAllText(AppInfo.PathOf(Store.FileName), text);
        return Store.Load();
    }

    [Fact]
    public void Loads_a_1_0_file()
    {
        var store = LoadText(Old);
        var p = Assert.Single(store.Profiles);
        Assert.Equal("Søren's room", p.Name);
        Assert.Equal((2, 4), (p.Tables[0].Count(Game.Uncommon), p.Tables[0].Count(Game.Epic)));
        Assert.True(p.Tables[0].Has(Game.Fan) && p.Tables[0].Has(Game.Uv));
        Assert.Equal((500_000, 738_000, 2, 61_500), (p.MoneyGoal, p.SafeMoney, p.TotalHarvests, p.TotalMoney));
        Assert.Equal([("Epic", 10), (null, null), ("Uncommon", null)], p.SafeSlots.Select(s => (s?.Kind, s?.Count)));
        Assert.Equal(new KeyPress("e", 1.5, 7), p.Paths["route"][1]);
        Assert.Equal((12, 30_000), (p.History[0].Bags[Game.Epic], p.History[0].Money));
        Assert.Equal(2, Assert.Single(p.Sessions).Harvests);
        Assert.Equal([20, 300], store.Settings.OverlayCorner!);
        Assert.Equal(Old, File.ReadAllText(AppInfo.PathOf("growbot_profiles.1.0-backup.json")));
    }

    [Fact]
    public void Saving_keeps_every_value_1_0_wrote()
    {
        LoadText(Old).Save();
        var (was, now) = (JsonNode.Parse(Old)!, JsonNode.Parse(File.ReadAllText(AppInfo.PathOf(Store.FileName)))!);
        // timers in the past or future may be shortened to a full grow; everything else has to be the same
        var lost = new List<string>();
        Compare(was, now, "", lost);
        Assert.Empty(lost);
    }

    static void Compare(JsonNode? was, JsonNode? now, string path, List<string> lost)
    {
        if (path.EndsWith("ready_at")) return;
        switch (was)
        {
            case JsonObject o:
                foreach (var (k, v) in o) Compare(v, (now as JsonObject)?[k], $"{path}/{k}", lost);
                break;
            case JsonArray a:
                if ((now as JsonArray)?.Count != a.Count) lost.Add($"{path}: {a.Count} items became {(now as JsonArray)?.Count}");
                else for (var i = 0; i < a.Count; i++) Compare(a[i], now![i], $"{path}/{i}", lost);
                break;
            case JsonValue v when double.TryParse(v.ToString(), out var d):
                if (!double.TryParse(now?.ToString(), out var e) || Math.Abs(d - e) > 1e-6) lost.Add($"{path}: {v} became {now}");
                break;
            default:
                if (was?.ToString() != now?.ToString()) lost.Add($"{path}: {was} became {now}");
                break;
        }
    }

    [Fact]
    public void Second_load_leaves_the_backup_alone()
    {
        var store = LoadText(Old);
        store.Profiles[0].Name = "Changed";
        store.Save();
        Assert.Equal("Changed", Store.Load().Profiles[0].Name);
        Assert.Equal(Old, File.ReadAllText(AppInfo.PathOf("growbot_profiles.1.0-backup.json")));
    }

    [Fact]
    public void A_bad_setting_or_profile_doesnt_take_the_rest_with_it()
    {
        var root = JsonNode.Parse(Old)!;
        root["settings"]!["overlay_width"] = "wide";
        root["settings"]!["game_title"] = "My game";
        root["profiles"]!.AsArray().Insert(0, JsonNode.Parse("""{"name": "Broken", "history": "oops"}"""));
        var store = LoadText(root.ToJsonString());
        Assert.Equal((400, "My game"), (store.Settings.OverlayWidth, store.Settings.GameTitle));
        Assert.Equal("Søren's room", Assert.Single(store.Profiles).Name);
        Assert.Single(Directory.GetFiles(AppInfo.Dir, "*damaged*"));
    }

    [Fact]
    public void Half_a_file_is_kept_as_a_copy()
    {
        Assert.Empty(LoadText(Old[..400]).Profiles);
        Assert.Equal(400, File.ReadAllText(Directory.GetFiles(AppInfo.Dir, "*damaged*").Single()).Length);
    }

    [Fact]
    public void Very_old_profiles_said_only_how_many_tables() =>
        Assert.Equal(2, Store.ReadProfile(JsonNode.Parse("""{"name": "Old", "tables": 2}""")!.AsObject()).Tables.Count(t => t.Owned));
}
