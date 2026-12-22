using System.Runtime.CompilerServices;
using Avalonia;
using Avalonia.Headless;
using GrowBot.Core;

[assembly: AvaloniaTestApplication(typeof(GrowBot.Tests.Setup))]
[assembly: CollectionBehavior(DisableTestParallelization = true)] // the data folder is shared

namespace GrowBot.Tests;

public static class Setup
{
    /// <summary>Never the real data folder.</summary>
    [ModuleInitializer]
    internal static void UseTempFolder() => NewFolder();

    public static string NewFolder() => AppInfo.Dir = Directory.CreateTempSubdirectory("growbot-test-").FullName;

    public static AppBuilder BuildAvaloniaApp() => AppBuilder.Configure<App>().UseSkia().WithInterFont()
        .UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false });
}
