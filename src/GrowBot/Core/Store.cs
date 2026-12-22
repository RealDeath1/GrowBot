using System.Text.Json;
using System.Text.Json.Nodes;

namespace GrowBot.Core;

/// <summary>
/// Profiles and settings in growbot_profiles.json, in the same format as GrowBot 1.0.
/// Only the window's own thread changes or saves them; the bot hands its changes over.
/// </summary>
public sealed class Store
{
    public const string FileName = "growbot_profiles.json";
    static readonly JsonSerializerOptions Indented = new() { WriteIndented = true };

    public Settings Settings { get; private set; } = new();
    public List<Profile> Profiles { get; private set; } = [];

    static string FilePath => AppInfo.PathOf(FileName);

    public static Store Load()
    {
        var store = new Store();
        if (!File.Exists(FilePath)) return store;
        try
        {
            var root = JsonNode.Parse(File.ReadAllText(FilePath))!.AsObject();
            KeepFirstBackup(root);
            var damaged = false;
            store.Settings = ReadSettings(root["settings"] as JsonObject, ref damaged);
            foreach (var node in root["profiles"] as JsonArray ?? [])
            {
                try { store.Profiles.Add(ReadProfile(node!.AsObject())); }
                catch (Exception e)
                {
                    damaged = true;
                    Log.Error("a profile couldn't be read", e);
                }
            }
            if (damaged) KeepCopy("damaged");
        }
        catch (Exception e)
        {
            Log.Error("profiles", e);
            KeepCopy("damaged"); // the next save would overwrite it
        }
        return store;
    }

    static Settings ReadSettings(JsonObject? node, ref bool damaged)
    {
        if (node is null) return new Settings();
        node = WithoutNulls(node);
        try { return node.Deserialize(JsonShape.Default.Settings) ?? new Settings(); }
        catch (JsonException) { damaged = true; }
        // one bad value shouldn't reset the rest: drop only the ones that don't fit
        var good = new JsonObject();
        foreach (var (key, value) in node)
        {
            var one = new JsonObject { [key] = value?.DeepClone() };
            try
            {
                one.Deserialize(JsonShape.Default.Settings);
                good[key] = value?.DeepClone();
            }
            catch (JsonException) { Log.Write($"settings: {key} couldn't be read, using the default"); }
        }
        return good.Deserialize(JsonShape.Default.Settings) ?? new Settings();
    }

    /// <summary>A copy where empty values are left out, so they get their defaults.</summary>
    static JsonObject WithoutNulls(JsonObject node) =>
        new(node.Where(kv => kv.Value is not null).Select(kv => KeyValuePair.Create(kv.Key, kv.Value?.DeepClone())));

    internal static Profile ReadProfile(JsonObject node)
    {
        node = WithoutNulls(node);
        if (node["tables"] is not JsonArray) // a very old version saved only how many tables there were
        {
            var n = node["tables"] is JsonValue v && v.TryGetValue(out int count) ? count : Game.MaxTables;
            node["tables"] = new JsonArray([.. Enumerable.Range(0, Game.MaxTables)
                .Select(i => (JsonNode)new JsonObject { ["owned"] = i < n })]);
        }
        return node.Deserialize(JsonShape.Default.Profile)!.Tidy();
    }

    public void Save()
    {
        var root = new JsonObject
        {
            ["app_version"] = AppInfo.Version,
            ["settings"] = JsonSerializer.SerializeToNode(Settings, JsonShape.Default.Settings),
            ["profiles"] = new JsonArray([.. Profiles.Select(p => JsonSerializer.SerializeToNode(p, JsonShape.Default.Profile))]),
        };
        SafeWrite(FilePath, root.ToJsonString(Indented));
    }

    /// <summary>Writes to a second file first, so a crash never leaves half a file.</summary>
    internal static void SafeWrite(string path, string text)
    {
        try
        {
            var tmp = Path.ChangeExtension(path, ".tmp");
            File.WriteAllText(tmp, text);
            File.Move(tmp, path, overwrite: true);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Log.Error("save", e); }
    }

    /// <summary>The first time this version sees a file from GrowBot 1.0, it keeps an untouched copy.</summary>
    static void KeepFirstBackup(JsonObject root)
    {
        if (!root.ContainsKey("app_version")) KeepCopy("1.0-backup");
    }

    static void KeepCopy(string why)
    {
        try
        {
            var copy = AppInfo.PathOf($"growbot_profiles.{why}.json");
            if (why == "damaged") copy = AppInfo.PathOf($"growbot_profiles.damaged-{DateTime.Now:yyyyMMdd-HHmmss}.json");
            File.Copy(FilePath, copy, overwrite: true);
            Log.Write($"profiles: kept a copy as {Path.GetFileName(copy)}");
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Log.Error("backup", e); }
    }
}
