using Avalonia;
using ReactiveUI.Avalonia;
using System;

namespace Kageyomi.App;

internal static class Program
{
    internal static string? SmokeTestOutputDirectory { get; private set; }
    internal static bool SmokeTestFailed { get; set; }

#if DIAGNOSTICS
    // Avalonia задаёт код завершения при штатном закрытии последнего окна.
    internal static bool DiagnosticFailed { get; set; }
#endif

    // Код инициализации. Не используйте API Avalonia, сторонние библиотеки и код,
    // зависящий от SynchronizationContext, до вызова AppMain: подсистемы ещё не инициализированы.
    [STAThread]
    public static int Main(string[] args)
    {
        ParseSmokeTestArg(args);
#if DIAGNOSTICS
        Diagnostics.BattlePerformanceBenchmark.CurrentOptions = Diagnostics.PerfBenchmarkOptions.Parse(args);
        Diagnostics.MainMenuCapture.ParseArgs(args);
        Diagnostics.GameScreensCapture.ParseArgs(args);
        Diagnostics.LanScreensCapture.ParseArgs(args);
        Diagnostics.SettingsCapture.ParseArgs(args);
        Diagnostics.SetupMemoryBenchmark.ParseArgs(args);
        var exitCode = BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);
        return (DiagnosticFailed || SmokeTestFailed) ? 1 : exitCode;
#else
        var exitCode = BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);
        return SmokeTestFailed ? 1 : exitCode;
#endif
    }

    private static void ParseSmokeTestArg(string[] args)
    {
        for (var i = 0; i < args.Length - 1; i++)
        {
            if (string.Equals(args[i], "--smoke-test", StringComparison.OrdinalIgnoreCase) &&
                !string.IsNullOrWhiteSpace(args[i + 1]))
            {
                SmokeTestOutputDirectory = args[i + 1];
                return;
            }
        }
    }

    // Конфигурация Avalonia, не удалять; используется также визуальным дизайнером.
    public static AppBuilder BuildAvaloniaApp()
        => AppBuilder.Configure<App>()
            .UsePlatformDetect()
            .With(new SkiaOptions
            {
                // Рабочий набор боя ≈126 МиБ с запасом на переходы и изменение размера.
                MaxGpuResourceSizeBytes = 192 * 1024 * 1024
            })
#if DEBUG
            .WithDeveloperTools()
#endif
                .LogToTrace()
            .UseReactiveUI(_ => { });
}
