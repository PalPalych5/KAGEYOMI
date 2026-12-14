using Avalonia;
using ReactiveUI.Avalonia;
using System;

namespace YomiLite.App;

sealed class Program
{
    // Код инициализации. Не используйте API Avalonia, сторонние библиотеки и код,
    // зависящий от SynchronizationContext, до вызова AppMain: подсистемы ещё не инициализированы.
    [STAThread]
    public static void Main(string[] args)
    {
        Diagnostics.BattlePerformanceBenchmark.CurrentOptions = Diagnostics.PerfBenchmarkOptions.Parse(args);
        Diagnostics.MainMenuCapture.ParseArgs(args);
        BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);
    }

    // Конфигурация Avalonia, не удалять; используется также визуальным дизайнером.
    public static AppBuilder BuildAvaloniaApp()
        => AppBuilder.Configure<App>()
            .UsePlatformDetect()
            .With(new SkiaOptions
            {
                MaxGpuResourceSizeBytes = 256 * 1024 * 1024
            })
#if DEBUG
            .WithDeveloperTools()
#endif
                .LogToTrace()
            .UseReactiveUI(_ => { });
}
