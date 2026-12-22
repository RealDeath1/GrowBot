using Avalonia;
using GrowBot.Core;

namespace GrowBot;

internal static class Program
{
    [STAThread]
    public static int Main(string[] args)
    {
        Updater.FinishUpdate(args);
        // two copies would press keys at the same time and overwrite each other's timers
        using var only = new Mutex(true, "GrowBot-is-open", out var first);
        if (!first)
        {
            ShowOpenCopy();
            return 0;
        }
        Log.Open();
        AppDomain.CurrentDomain.UnhandledException += (_, e) => Log.Write($"ERROR (crash): {e.ExceptionObject}");
        TaskScheduler.UnobservedTaskException += (_, e) => Log.Error("background", e.Exception);
        Log.Write($"GrowBot {AppInfo.Version} started | {Environment.OSVersion}");
        if (OperatingSystem.IsWindows()) Win32.StayAwake();
        return BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);
    }

    public static AppBuilder BuildAvaloniaApp() => AppBuilder.Configure<App>().UsePlatformDetect().WithInterFont();

    static void ShowOpenCopy()
    {
        if (!OperatingSystem.IsWindows()) return;
        var window = Win32.FindWindowW(null, UI.MainWindow.WindowTitle);
        if (window == 0) return;
        Win32.ShowWindow(window, 9); // back from minimised
        Win32.SetForegroundWindow(window);
    }
}
