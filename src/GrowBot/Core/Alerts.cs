using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace GrowBot.Core;

/// <summary>One entry behind the bell.</summary>
public sealed class Note
{
    [System.Text.Json.Serialization.JsonPropertyName("t")] public double Time { get; set; }
    public string Title { get; set; } = "";
    public string Body { get; set; } = "";
    public string Kind { get; set; } = Mood.Info;
    public bool Read { get; set; }
}

/// <summary>The tone of an alert, which sets its colour.</summary>
public static class Mood
{
    public const string Good = "good", Info = "info", Warn = "warn", Stop = "stop";
    internal static int DiscordColour(string mood) => mood switch { Good => 0x4CC77A, Warn => 0xE8A93F, Stop => 0xE5605E, _ => 0x5B9CF5 };
}

/// <summary>What an alert is about. Each kind has its own switches in Settings.</summary>
public enum AlertKind { Start, Ready, Harvest, Bags, Stop, Downed, Safe }

/// <summary>Sends alerts to GrowBot's own list and to a Discord webhook.</summary>
public sealed class Alerts(Settings settings, Func<string> playerName)
{
    static readonly HttpClient Http = MakeHttp();
    static readonly string[] Prefixes = ["https://discord.com/api/webhooks/", "https://discordapp.com/api/webhooks/",
        "https://ptb.discord.com/api/webhooks/", "https://canary.discord.com/api/webhooks/"];

    public static readonly (AlertKind Kind, string Text)[] Kinds =
    [
        (AlertKind.Start, "Bot started"), (AlertKind.Ready, "Plants ready to harvest"), (AlertKind.Harvest, "Harvest trip done"),
        (AlertKind.Bags, "Bags full, bot paused"), (AlertKind.Stop, "Bot stopped"), (AlertKind.Downed, "Downed in the game"),
        (AlertKind.Safe, "Safe saved"),
    ];

    /// <summary>Shows an alert in GrowBot: title, text, mood.</summary>
    public event Action<string, string, string>? Shown;

    static HttpClient MakeHttp()
    {
        var http = new HttpClient { Timeout = TimeSpan.FromSeconds(10) };
        http.DefaultRequestHeaders.UserAgent.Add(new ProductInfoHeaderValue("GrowBot", "2.0"));
        return http;
    }

    public static bool ValidWebhook(string url) => Prefixes.Any(p => url.Trim().StartsWith(p, StringComparison.Ordinal));

    public bool InApp(AlertKind kind) => settings.NoteKinds.GetValueOrDefault(Key(kind), true);
    public static string Key(AlertKind kind) => kind.ToString().ToLowerInvariant();

    public bool OnDiscord(AlertKind kind) => kind switch
    {
        AlertKind.Start => settings.AlertStart, AlertKind.Ready => settings.AlertReady, AlertKind.Harvest => settings.AlertHarvest,
        AlertKind.Bags => settings.AlertBags, AlertKind.Stop => settings.AlertStop, AlertKind.Downed => settings.AlertDowned,
        _ => false, // the safe note only shows in GrowBot
    };

    public void SetDiscord(AlertKind kind, bool on)
    {
        switch (kind)
        {
            case AlertKind.Start: settings.AlertStart = on; break;
            case AlertKind.Ready: settings.AlertReady = on; break;
            case AlertKind.Harvest: settings.AlertHarvest = on; break;
            case AlertKind.Bags: settings.AlertBags = on; break;
            case AlertKind.Stop: settings.AlertStop = on; break;
            case AlertKind.Downed: settings.AlertDowned = on; break;
        }
    }

    /// <summary>The name in alerts: read from the game, or typed in Settings, or the Windows user name.</summary>
    public string Who => playerName() is { Length: > 0 } seen ? seen
        : settings.AlertName.Trim() is { Length: > 0 } typed ? typed : Environment.UserName;

    public void Send(AlertKind kind, string title, string text, string mood)
    {
        if (InApp(kind)) Shown?.Invoke(title, text.Replace("**", ""), mood);
        if (!OnDiscord(kind) || !ValidWebhook(settings.Webhook)) return;
        var (role, user) = kind switch
        {
            AlertKind.Downed or AlertKind.Bags => (settings.PingRole, ""),
            AlertKind.Ready => ("", settings.PingUser),
            _ => ("", ""),
        };
        _ = Post(settings.Webhook, title, text, mood, role, user);
    }

    /// <summary>Posts to Discord. Returns null when it worked, or else what went wrong.</summary>
    public async Task<string?> Post(string url, string title, string text, string mood, string role = "", string user = "")
    {
        if (!ValidWebhook(url)) return "That doesn't look like a Discord webhook link.";
        try
        {
            using var body = new StringContent(Message(title, text, mood, Who, role, user).ToJsonString(), Encoding.UTF8, "application/json");
            using var reply = await Http.PostAsync(url.Trim(), body).ConfigureAwait(false);
            if (reply.IsSuccessStatusCode) return null;
            Log.Write($"discord: answered {(int)reply.StatusCode}");
            return $"Discord said {(int)reply.StatusCode}. Check the webhook link.";
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException or UriFormatException)
        {
            Log.Write($"discord: {e.Message}");
            return "Couldn't reach Discord. Check your internet connection.";
        }
    }

    internal static JsonObject Message(string title, string text, string mood, string who, string role, string user)
    {
        static bool IsId(string s) => s.Length > 0 && s.All(char.IsAsciiDigit);
        var msg = new JsonObject { ["username"] = "GrowBot" };
        if (IsId(role)) // a mention only pings from the message text, not from the card
        {
            msg["content"] = $"<@&{role}>";
            msg["allowed_mentions"] = new JsonObject { ["roles"] = new JsonArray(JsonValue.Create(role)) };
        }
        else if (IsId(user))
        {
            msg["content"] = $"<@{user}>";
            msg["allowed_mentions"] = new JsonObject { ["users"] = new JsonArray(JsonValue.Create(user)) };
        }
        msg["embeds"] = new JsonArray(new JsonObject
        {
            ["title"] = title,
            ["description"] = text,
            ["color"] = Mood.DiscordColour(mood),
            ["footer"] = new JsonObject { ["text"] = $"Started by {who}" },
            ["timestamp"] = DateTime.UtcNow.ToString("yyyy-MM-ddTHH:mm:ss.fffZ"),
        });
        return msg;
    }
}

/// <summary>The list behind the bell, saved in growbot_notifications.json.</summary>
public sealed class NoteList
{
    const int Keep = 200;
    static string FilePath => AppInfo.PathOf("growbot_notifications.json");

    public List<Note> Items { get; private set; } = [];
    public int Unread => Items.Count(n => !n.Read);

    public static NoteList Load()
    {
        var list = new NoteList();
        try
        {
            if (File.Exists(FilePath))
                list.Items = JsonSerializer.Deserialize(File.ReadAllText(FilePath), JsonShape.Default.ListNote) ?? [];
        }
        catch (Exception e) when (e is IOException or JsonException or UnauthorizedAccessException) { Log.Error("notifications", e); }
        return list;
    }

    void Save() => Store.SafeWrite(FilePath, JsonSerializer.Serialize(Items, JsonShape.Default.ListNote));

    public void Add(string title, string body, string mood)
    {
        Items.Add(new Note { Time = Clock.Now, Title = title, Body = body, Kind = mood });
        if (Items.Count > Keep) Items.RemoveRange(0, Items.Count - Keep);
        Save();
    }

    public void MarkRead()
    {
        foreach (var n in Items) n.Read = true;
        Save();
    }

    public void Clear()
    {
        Items.Clear();
        Save();
    }
}
