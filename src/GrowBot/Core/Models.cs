using System.Text.Json;
using System.Text.Json.Serialization;

namespace GrowBot.Core;

/// <summary>One grow table: its bushes, upgrades and timer.</summary>
public sealed class Table
{
    public bool Owned { get; set; } = true;
    public Dictionary<string, int> Bushes { get; set; } = FreshBushes();
    public List<string> Upgrades { get; set; } = [];

    /// <summary>When it's ready, in seconds since 1970. Null means ready now.</summary>
    public double? ReadyAt { get; set; }

    /// <summary>Minutes the game shows for this table. 0 means work it out from the upgrades.</summary>
    public double GrowOverride { get; set; }

    public static Dictionary<string, int> FreshBushes() =>
        new() { [Game.Uncommon] = Game.BushesPerTable, [Game.Epic] = 0, [Game.Legendary] = 0 };

    public int Count(string rarity) => Bushes.GetValueOrDefault(rarity);
    [JsonIgnore] public int BushCount => Game.Rarities.Sum(Count);
    [JsonIgnore] public bool Active => Owned && BushCount > 0;

    public bool Has(string upgrade) => Upgrades.Contains(upgrade);

    /// <summary>Every bush on the table in order, one entry each.</summary>
    public IEnumerable<string> Plants() => Game.Rarities.SelectMany(r => Enumerable.Repeat(r, Count(r))).Take(Game.BushesPerTable);

    /// <summary>The slowest bush, sped up by the upgrades.</summary>
    public double WorkedOutMinutes(IReadOnlyDictionary<string, double> baseMinutes)
    {
        var planted = Game.Rarities.Where(r => Count(r) > 0).ToList();
        if (planted.Count == 0) return 0;
        var slowest = planted.Max(r => baseMinutes.GetValueOrDefault(r, Game.DefaultGrowMinutes));
        return slowest / (1 + Game.Upgrades.Where(u => Has(u.Name)).Sum(u => u.Bonus));
    }

    public double GrowMinutes(IReadOnlyDictionary<string, double> baseMinutes) =>
        GrowOverride > 0 ? GrowOverride : WorkedOutMinutes(baseMinutes);

    public bool IsReady(double now) => Active && !(ReadyAt > now);

    public double SecondsLeft(double now) => ReadyAt is { } at ? Math.Max(0, at - now) : 0;

    /// <summary>About what one harvest is worth.</summary>
    public double Value(double bagsPerBush = 3) => Game.Rarities.Sum(r => Count(r) * bagsPerBush * Game.BagPrice[r]);

    public void Bump(string rarity, int delta) =>
        Bushes[rarity] = Math.Clamp(Count(rarity) + delta, 0, Game.BushesPerTable - (BushCount - Count(rarity)));

    public void Toggle(string upgrade)
    {
        if (!Upgrades.Remove(upgrade)) Upgrades.Add(upgrade);
    }

    public bool SameSetup(Table o) =>
        Game.Rarities.All(r => Count(r) == o.Count(r)) && Upgrades.ToHashSet().SetEquals(o.Upgrades);
}

/// <summary>One key press in a recorded route: which key, and when it went down and up, in seconds.</summary>
[JsonConverter(typeof(KeyPressConverter))]
public readonly record struct KeyPress(string Key, double Down, double Up);

/// <summary>One harvest, for the stats: when, which table, bags by rarity, and money.</summary>
[JsonConverter(typeof(HarvestConverter))]
public sealed class Harvest
{
    public double Time { get; init; }
    public int Table { get; init; }
    public Dictionary<string, int> Bags { get; init; } = [];
    public long Money { get; set; }
    public int BagCount => Bags.Values.Sum();
}

/// <summary>What's in one slot of the safe. Count is null when the number couldn't be read.</summary>
[JsonConverter(typeof(SafeSlotConverter))]
public sealed class SafeSlot(string kind, int? count)
{
    public string Kind { get; } = kind;
    public int? Count { get; set; } = count;
    public long Worth => (Count ?? 0) * (long)Game.BagPrice.GetValueOrDefault(Kind);
}

/// <summary>One finished run of the bot.</summary>
public sealed class Run
{
    public double Start { get; set; }
    public double End { get; set; }
    public int Harvests { get; set; }
    public long Money { get; set; }
}

/// <summary>A grow room: its tables, goals, recorded route and stats.</summary>
public sealed class Profile
{
    public const string RouteKey = "route";

    public string Name { get; set; } = "My grow room";
    public List<Table> Tables { get; set; } = [];
    public Dictionary<string, double> GrowMin { get; set; } = [];
    public int BagSpace { get; set; }                 // 0 = don't track
    public double StopAfterHours { get; set; } = 4;   // 0 = no limit
    public long MoneyGoal { get; set; }               // 0 = off
    public long SafeMoney { get; set; }               // in the safe after the last deposit
    public int SafeStacks { get; set; }
    public List<SafeSlot?> SafeSlots { get; set; } = [];
    public double SafeSeen { get; set; }
    public double ReadyAlerted { get; set; }          // the harvest a "ready" alert already went out for
    public Dictionary<string, List<KeyPress>> Paths { get; set; } = [];
    public string Id { get; set; } = Guid.NewGuid().ToString("N")[..8];
    public int TotalHarvests { get; set; }
    public long TotalMoney { get; set; }
    public double TotalSeconds { get; set; }
    public List<Harvest> History { get; set; } = [];
    public List<Run> Sessions { get; set; } = [];

    public Profile() => Tidy();

    /// <summary>Fills in anything missing, so the rest of the app can rely on it.</summary>
    public Profile Tidy()
    {
        if (Tables.Count > Game.MaxTables) Tables.RemoveRange(Game.MaxTables, Tables.Count - Game.MaxTables);
        while (Tables.Count < Game.MaxTables) Tables.Add(new Table { Owned = false });
        // guesses from a very old version; the real time is 60 minutes
        if (GrowMin.GetValueOrDefault(Game.Uncommon) == 90 && GrowMin.GetValueOrDefault(Game.Epic) == 120
            && GrowMin.GetValueOrDefault(Game.Legendary) == 150) GrowMin.Clear();
        foreach (var r in Game.Rarities) GrowMin.TryAdd(r, Game.DefaultGrowMinutes);
        ClampTimers();
        return this;
    }

    /// <summary>A new profile starts with one table.</summary>
    public static Profile Fresh(string name)
    {
        var p = new Profile { Name = name };
        p.Tables[0].Owned = true;
        return p;
    }

    [JsonIgnore] public List<int> ActiveTables => Enumerable.Range(0, Tables.Count).Where(i => Tables[i].Active).ToList();

    public string Summary() =>
        $"{Fmt.Plural(ActiveTables.Count, "table")}, {Tables.Where(t => t.Owned).Sum(t => t.BushCount)} bushes, "
        + Fmt.Plural(Tables.Where(t => t.Owned).Sum(t => t.Upgrades.Count), "upgrade");

    public double PerHour() => Tables.Where(t => t.Active).Sum(t => t.Value() * 60 / Math.Max(1, t.GrowMinutes(GrowMin) + 1.5));

    /// <summary>A timer can never have more left than a full grow, so timers from a longer setup shrink to fit.</summary>
    public void ClampTimers()
    {
        var now = Clock.Now;
        foreach (var t in Tables)
            if (t is { ReadyAt: { } at, Active: true })
                t.ReadyAt = Math.Min(at, now + t.GrowMinutes(GrowMin) * 60);
    }

    /// <summary>The places a round stops at, in order: every table, then the safe.</summary>
    public List<int> Stops(bool useSafe) => useSafe ? [.. ActiveTables, Game.Safe] : ActiveTables;
}

/// <summary>App-wide settings, saved next to the profiles. Names in the file match GrowBot 1.0, so its files load as they are.</summary>
public sealed class Settings
{
    public bool AutoUpdate { get; set; } = true;
    public string UpdateRepo { get; set; } = "";
    public string Webhook { get; set; } = "";
    public string AlertName { get; set; } = "";
    public bool AlertStart { get; set; } = true;
    public bool AlertHarvest { get; set; } = true;
    public bool AlertBags { get; set; } = true;
    public bool AlertStop { get; set; } = true;
    public bool AlertDowned { get; set; } = true;
    public bool AlertReady { get; set; } = true;
    public Dictionary<string, bool> NoteKinds { get; set; } = [];
    public bool Popups { get; set; } = true;
    public string PingUser { get; set; } = "";
    public string PingRole { get; set; } = "";
    public bool Live { get; set; }
    public string GameTitle { get; set; } = "Rob Run";
    public string InteractKey { get; set; } = "e";
    public double HarvestSeconds { get; set; } = 5.5;
    public string MoveKey { get; set; } = MoveKeys.Forward;
    public Dictionary<string, List<KeyPress>> RoutePresets { get; set; } = [];
    public bool StartGuide { get; set; } = true;
    public bool UseSafe { get; set; } = true;
    public bool LockMouse { get; set; } = true;
    public int OverlayOpacity { get; set; } = 85;
    public int OverlayWidth { get; set; } = 400;
    public double[]? OverlayCorner { get; set; }
    public string Humanize { get; set; } = "light";

    /// <summary>Anything in the file this version doesn't use is kept, so going back to an older GrowBot loses nothing.</summary>
    [JsonExtensionData] public Dictionary<string, JsonElement>? Other { get; set; }
}

public static class MoveKeys
{
    public const string Forward = "Forward mouse button", CtrlClick = "Ctrl+click only";
    public static readonly string[] Choices =
        [Forward, "Back mouse button", "Middle mouse button", "Right mouse button", CtrlClick];
}
