namespace GrowBot.Core;

/// <summary>What the game's grow room is made of: bushes, upgrades, prices and places.</summary>
public static class Game
{
    public const string Uncommon = "Uncommon", Epic = "Epic", Legendary = "Legendary", Item = "Item";
    public static readonly string[] Rarities = [Uncommon, Epic, Legendary];

    /// <summary>Default bag values. Selling raises them in game, but GrowBot doesn't sell.</summary>
    public static readonly IReadOnlyDictionary<string, int> BagPrice =
        new Dictionary<string, int> { [Uncommon] = 4000, [Epic] = 6000, [Legendary] = 8000 };

    public const string Fan = "Fan", Pump = "Water Pump", Uv = "UV Lamp";

    /// <summary>Upgrades and how much faster each one makes a table grow.</summary>
    public static readonly (string Name, double Bonus)[] Upgrades = [(Fan, 0.12), (Pump, 0.14), (Uv, 0.24)];

    public const double DefaultGrowMinutes = 60;
    public const int MaxTables = 6, BushesPerTable = 6;
    public const int SafeSlots = 162, SafeColumns = 6;

    /// <summary>Stops that aren't tables. Tables are 0 to 5.</summary>
    public const int Board = -1, Safe = -2;

    public static string KindName(string kind) => kind switch
    {
        Uncommon => "Green bag", Epic => "Purple bag", Legendary => "Yellow bag", _ => "Other item",
    };

    public static string StopName(int stop) => stop switch
    {
        Board => "the Structure Plan board", Safe => "the safe", _ => $"table {stop + 1}",
    };
}
