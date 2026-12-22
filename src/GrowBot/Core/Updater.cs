using System.Diagnostics;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text.Json;

namespace GrowBot.Core;

public sealed record NewVersion(string Version, string Url, string Notes, long Size, string? Sha256);

/// <summary>Finds new versions in GrowBot's GitHub releases, downloads them and swaps them in.</summary>
public static class Updater
{
    const string ExeName = "GrowBot.exe", AfterUpdate = "--after-update";
    static readonly HttpClient Http = MakeHttp();

    static HttpClient MakeHttp()
    {
        var http = new HttpClient { Timeout = Timeout.InfiniteTimeSpan };
        http.DefaultRequestHeaders.UserAgent.Add(new ProductInfoHeaderValue("GrowBot-updater", "2.0"));
        return http;
    }

    static string NewFile => AppInfo.PathOf("GrowBot.new.exe");
    static string OldFile => AppInfo.PathOf("GrowBot.old.exe");

    /// <summary>1.10.0 is newer than 1.9.0, and 2.0.0 is newer than 2.0.0-test1.</summary>
    internal static bool IsNewer(string tag, string current)
    {
        var (a, aTest) = Parse(tag);
        var (b, bTest) = Parse(current);
        var c = a.CompareTo(b);
        return c > 0 || (c == 0 && bTest && !aTest);

        static (Version, bool Test) Parse(string v)
        {
            var parts = v.TrimStart('v', 'V').Split('-', 2);
            var n = parts[0].Split('.').Select(x => int.TryParse(x, out var i) ? i : 0).Concat([0, 0, 0]).Take(3).ToArray();
            return (new Version(n[0], n[1], n[2]), parts.Length > 1);
        }
    }

    public static async Task<NewVersion?> Check(Settings settings)
    {
        var repo = settings.UpdateRepo.Trim() is { Length: > 0 } own ? own : AppInfo.UpdateRepo;
        using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        using var request = new HttpRequestMessage(HttpMethod.Get, $"https://api.github.com/repos/{repo}/releases/latest");
        request.Headers.Accept.ParseAdd("application/vnd.github+json");
        using var reply = await Http.SendAsync(request, limit.Token);
        reply.EnsureSuccessStatusCode();
        var found = Read(await reply.Content.ReadAsStringAsync(limit.Token), AppInfo.Version);
        Log.Write(found is null ? $"update check: {AppInfo.Version} is the newest" : $"update check: {found.Version} is out");
        return found;
    }

    internal static NewVersion? Read(string json, string current)
    {
        using var doc = JsonDocument.Parse(json);
        var rel = doc.RootElement;
        var tag = rel.GetProperty("tag_name").GetString() ?? "";
        if (!IsNewer(tag, current)) return null;
        foreach (var a in rel.GetProperty("assets").EnumerateArray())
        {
            if (!string.Equals(a.GetProperty("name").GetString(), ExeName, StringComparison.OrdinalIgnoreCase)) continue;
            var digest = a.TryGetProperty("digest", out var d) ? d.GetString() : null;
            return new NewVersion(tag.TrimStart('v', 'V'), a.GetProperty("browser_download_url").GetString()!,
                (rel.TryGetProperty("body", out var b) ? b.GetString() ?? "" : "").Trim(), a.GetProperty("size").GetInt64(),
                digest?.StartsWith("sha256:") == true ? digest[7..] : null);
        }
        return null; // the build hasn't added GrowBot.exe yet
    }

    /// <summary>Downloads next to the running program and checks that all of it arrived unchanged.</summary>
    public static async Task Download(NewVersion v, Action<double> progress)
    {
        try
        {
            using var reply = await Http.GetAsync(v.Url, HttpCompletionOption.ResponseHeadersRead);
            reply.EnsureSuccessStatusCode();
            await using (var from = await reply.Content.ReadAsStreamAsync())
            await using (var to = File.Create(NewFile))
            {
                var buffer = new byte[1 << 18];
                long done = 0;
                while (true)
                {
                    using var stuck = new CancellationTokenSource(TimeSpan.FromSeconds(30));
                    var n = await from.ReadAsync(buffer, stuck.Token);
                    if (n == 0) break;
                    await to.WriteAsync(buffer.AsMemory(0, n));
                    done += n;
                    progress(Math.Min(1, (double)done / Math.Max(1, v.Size)));
                }
            }
            await Verify(NewFile, v);
        }
        catch
        {
            TryDelete(NewFile);
            throw;
        }
    }

    internal static async Task Verify(string file, NewVersion v)
    {
        await using var f = File.OpenRead(file);
        if (f.Length != v.Size) throw new InvalidDataException("the download was cut off");
        if (f.ReadByte() != 'M' || f.ReadByte() != 'Z') throw new InvalidDataException("the download isn't a Windows program");
        f.Position = 0;
        if (v.Sha256 is { } want && !want.Equals(Convert.ToHexString(await SHA256.HashDataAsync(f)), StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("the download is damaged");
    }

    /// <summary>
    /// Puts the new version in place and starts it. Windows lets a running program be renamed, so the old one steps aside
    /// and is removed by the new one. If anything fails, the old one goes back.
    /// </summary>
    public static void Install()
    {
        var exe = Environment.ProcessPath ?? throw new InvalidOperationException("no program path");
        TryDelete(OldFile);
        File.Move(exe, OldFile);
        try
        {
            File.Move(NewFile, exe);
            Process.Start(new ProcessStartInfo(exe, [AfterUpdate, Environment.ProcessId.ToString()]) { WorkingDirectory = AppInfo.Dir });
        }
        catch
        {
            TryDelete(exe);
            File.Move(OldFile, exe);
            throw;
        }
    }

    /// <summary>First thing on start: after an update, waits for the old version to close. Then clears up.</summary>
    public static void FinishUpdate(string[] args)
    {
        if (args is [AfterUpdate, var id, ..] && int.TryParse(id, out var pid))
        {
            try
            {
                using var old = Process.GetProcessById(pid);
                old.WaitForExit(20_000);
            }
            catch (ArgumentException) { } // already gone
        }
        TryDelete(OldFile);
        TryDelete(NewFile);
        TryDelete(AppInfo.PathOf("growbot_update.bat"));
    }

    static void TryDelete(string file)
    {
        try { File.Delete(file); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Log.Write($"couldn't remove {Path.GetFileName(file)}: {e.Message}"); }
    }
}
