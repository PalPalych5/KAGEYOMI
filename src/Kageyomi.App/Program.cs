using Avalonia;
using ReactiveUI.Avalonia;
using System;

namespace Kageyomi.App;

sealed class Program
{
    // Avalonia задаёт код завершения при штатном закрытии последнего окна.
    internal static bool DiagnosticFailed { get; set; }

    // Код инициализации. Не используйте API Avalonia, сторонние библиотеки и код,
    // зависящий от SynchronizationContext, до вызова AppMain: подсистемы ещё не инициализированы.
    [STAThread]
    public static int Main(string[] args)
    {
        Diagnostics.BattlePerformanceBenchmark.CurrentOptions = Diagnostics.PerfBenchmarkOptions.Parse(args);
        Diagnostics.MainMenuCapture.ParseArgs(args);
        Diagnostics.GameScreensCapture.ParseArgs(args);
        Diagnostics.UiAnimationsCapture.ParseArgs(args);
        Diagnostics.LanScreensCapture.ParseArgs(args);
        Diagnostics.SettingsCapture.ParseArgs(args);
        Diagnostics.SetupMemoryBenchmark.ParseArgs(args);
        Diagnostics.SetupLiveDiagnostics.ParseArgs(args);
        var exitCode = BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);
        return DiagnosticFailed ? 1 : exitCode;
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
