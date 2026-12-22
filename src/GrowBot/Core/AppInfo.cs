using System.Reflection;

namespace GrowBot.Core;

/// <summary>Version, folders and the debug log.</summary>
public static class AppInfo
{
    public const string Name = "GrowBot";
    public const string UpdateRepo = "RealDeath1/GrowBot";

    public static string Version { get; } =
        typeof(AppInfo).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion ?? "0.0.0";

    /// <summary>The folder GrowBot.exe is in. Profiles, notifications, pictures and the log live there.</summary>
    public static string Dir { get; set; } =
        Environment.GetEnvironmentVariable("GROWBOT_DIR") ?? Path.GetDirectoryName(Environment.ProcessPath) ?? AppContext.BaseDirectory;

    public static string PathOf(string file) => Path.Combine(Dir, file);
}

/// <summary>The debug log: kept in memory for the Debug window and written to growbot_debug.log (a new file each start).</summary>
public static class Log
{
    const int MaxLines = 3000;
    static readonly object Gate = new();
    static readonly Queue<string> Lines = new();
    static StreamWriter? _file;
    static long _written;

    /// <summary>Goes up by one for every line, so the Debug window knows when to refresh.</summary>
    public static long Count => Interlocked.Read(ref _written);

    public static void Open()
    {
        try
        {
            _file = new StreamWriter(new FileStream(AppInfo.PathOf("growbot_debug.log"), FileMode.Create, FileAccess.Write, FileShare.ReadWrite))
            {
                AutoFlush = true,
            };
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            _file = null; // the Debug window still works
        }
    }

    public static void Write(string text)
    {
        var line = $"{DateTime.Now:HH:mm:ss.fff}  {text}";
        lock (Gate)
        {
            Lines.Enqueue(line);
            while (Lines.Count > MaxLines) Lines.Dequeue();
            _written++;
            try { _file?.WriteLine(line); }
            catch (IOException) { }
        }
    }

    public static void Error(string where, Exception e) => Write($"ERROR ({where}): {e}");

    public static string All()
    {
        lock (Gate) return string.Join("\n", Lines);
    }
}

/// <summary>Numbers and times the way GrowBot shows them.</summary>
public static class Fmt
{
    public static string Money(double n) => (n < 0 ? "-$" : "$") + Math.Abs(Math.Round(n, MidpointRounding.ToEven)).ToString("#,0");

    /// <summary>1:02:03, or 2:03 when short and under an hour.</summary>
    public static string Duration(double seconds, bool shortForm = false)
    {
        var s = (long)Math.Max(0, Math.Ceiling(seconds));
        var (h, m, sec) = (s / 3600, s / 60 % 60, s % 60);
        return shortForm && h == 0 ? $"{m}:{sec:00}" : $"{h}:{m:00}:{sec:00}";
    }

    public static string Plural(int n, string word) => $"{n} {word}{(n == 1 ? "" : "s")}";

    /// <summary>Reads "500k", "$1,200" or "2.5m". Empty is 0. Null when it isn't a number.</summary>
    public static double? Amount(string? text)
    {
        var raw = (text ?? "").Replace(",", "").Replace("$", "").Replace(" ", "").ToLowerInvariant();
        if (raw == "") return 0;
        var mult = raw[^1] switch { 'k' => 1e3, 'm' => 1e6, _ => 1.0 };
        if (mult > 1) raw = raw[..^1];
        return Number(raw) is { } v ? v * mult : null;
    }

    /// <summary>Reads a plain number with a dot or a comma. Null when it isn't one.</summary>
    public static double? Number(string? text) =>
        double.TryParse((text ?? "").Trim().Replace(',', '.'), System.Globalization.NumberStyles.Float, null, out var v) && double.IsFinite(v)
            ? v : null;
}

public static class Clock
{
    /// <summary>Wall-clock seconds since 1970. Table timers use this, because plants keep growing while GrowBot is closed.</summary>
    public static double Now => (DateTime.UtcNow - DateTime.UnixEpoch).TotalSeconds;

    /// <summary>Seconds that only ever go forward, for measuring how long things take.</summary>
    public static double Mono => System.Diagnostics.Stopwatch.GetTimestamp() / (double)System.Diagnostics.Stopwatch.Frequency;

    public static DateTime Local(double t) => DateTime.UnixEpoch.AddSeconds(t).ToLocalTime();
}
