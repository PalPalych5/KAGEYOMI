using Avalonia;
using Kageyomi.App.Diagnostics;
using Kageyomi.Bench;
using AppHost = Kageyomi.App.App;
using AppProgram = Kageyomi.App.Program;

namespace Kageyomi.Bench;

internal static class Program
{
    // Avalonia задаёт код завершения при штатном закрытии последнего окна.
    internal static bool DiagnosticFailed { get; set; }

    [STAThread]
    public static int Main(string[] args)
    {
        var perfOptions = PerfBenchmarkOptions.Parse(args);
        BattlePerformanceBenchmark.CurrentOptions = perfOptions;
        SetupMemoryBenchmark.ParseArgs(args);

        AppHost.SuppressIdlePrewarm = SetupMemoryBenchmark.IsActive;
        AppHost.DiagnosticStartupHook = (window, model) =>
        {
            if (perfOptions is not null)
                BattlePerformanceBenchmark.Attach(window, perfOptions);
            SetupMemoryBenchmark.Attach(window, model);
        };

        var exitCode = AppProgram.BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);
        return DiagnosticFailed ? 1 : exitCode;
    }
}
