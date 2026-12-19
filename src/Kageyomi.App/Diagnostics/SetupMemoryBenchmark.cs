using System;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Text;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Threading;
using Kageyomi.App.ViewModels;
using Kageyomi.App.Views;

namespace Kageyomi.App.Diagnostics;

/// <summary>
/// Замер памяти экрана подготовки локального матча в сопоставимых условиях:
/// меню → подготовка → меню → повторная подготовка. Снимки не делаются, чтобы
/// RenderTargetBitmap не искажал рабочий набор.
/// Запуск: KAGEYOMI.exe --measure-setup-memory &lt;каталог&gt;.
/// </summary>
internal static class SetupMemoryBenchmark
{
    public static string? OutputDirectory { get; private set; }
    public static bool IsActive => !string.IsNullOrWhiteSpace(OutputDirectory);

    public static void ParseArgs(string[] args)
    {
        for (var i = 0; i < args.Length - 1; i++)
        {
            if (string.Equals(args[i], "--measure-setup-memory", StringComparison.OrdinalIgnoreCase))
                OutputDirectory = args[i + 1];
        }
    }

    public static void Attach(MainWindow window, MainViewModel model)
    {
        if (!IsActive) return;

        window.Opened += async (_, _) =>
        {
            try
            {
                await RunAsync(window, model, OutputDirectory!);
            }
            catch (Exception error)
            {
                Program.DiagnosticFailed = true;
                Directory.CreateDirectory(OutputDirectory!);
                File.WriteAllText(Path.Combine(OutputDirectory!, "setup_memory_report.txt"),
                    "Status=ERROR\n" + error, Encoding.UTF8);
            }
            finally
            {
                window.Close();
            }
        };
    }

    private static async Task RunAsync(MainWindow window, MainViewModel model, string dir)
    {
        Directory.CreateDirectory(dir);
        var report = new StringBuilder();
        report.AppendLine("Setup memory benchmark");
        report.AppendLine("Window=1280x720, idle settle=900 ms, no screenshots");
        report.AppendLine();

        window.WindowState = WindowState.Normal;
        await ResizeAndWait(window, 1280, 720);
        await SettleAsync(900);

        var menu = Sample();
        Write(report, "01_menu", menu, null);
        WriteCounts(report, "01_menu");

        if (!model.OpenMatchSetup(training: false))
            throw new InvalidOperationException("Could not open local setup.");
        await SettleAsync(900);
        var setup = Sample();
        Write(report, "02_setup_open", setup, menu);
        WriteCounts(report, "02_setup_open");

        model.NavigateToMainMenu();
        await SettleAsync(900);
        var menuAfter = Sample();
        Write(report, "03_menu_after", menuAfter, setup);
        WriteCounts(report, "03_menu_after");

        if (!model.OpenMatchSetup(training: false))
            throw new InvalidOperationException("Could not reopen local setup.");
        await SettleAsync(900);
        var reopened = Sample();
        Write(report, "04_setup_reopened", reopened, setup);
        WriteCounts(report, "04_setup_reopened");

        model.NavigateToMainMenu();
        await SettleAsync(700);
        var disposed = TryDisposeSetupCache();
        await SettleAsync(500);
        var afterDispose = Sample();
        Write(report, "05_menu_cache_disposed", afterDispose, menuAfter);
        WriteCounts(report, "05_menu_cache_disposed");

        report.AppendLine();
        report.AppendLine("Interpretation:");
        report.AppendLine("- 02_setup_open minus 01_menu: decoded background + four brush textures + view tree.");
        report.AppendLine("- 04_setup_reopened vs 02_setup_open: should stay flat when images are decoded once.");
        report.AppendLine("- decode_count: number of MatchSetupAssets bitmap decodes for the current setup screen.");
        report.AppendLine($"- cache_dispose_supported={disposed}; 05 vs 03 shows memory held by the intentional setup cache.");
        report.AppendLine("Status=OK");
        File.WriteAllText(Path.Combine(dir, "setup_memory_report.txt"), report.ToString(), Encoding.UTF8);
    }

    private static SampleResult Sample()
    {
        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();
        using var process = Process.GetCurrentProcess();
        process.Refresh();
        return new SampleResult(
            process.WorkingSet64 / (1024.0 * 1024.0),
            process.PrivateMemorySize64 / (1024.0 * 1024.0),
            process.PeakWorkingSet64 / (1024.0 * 1024.0),
            GC.GetTotalMemory(forceFullCollection: false) / (1024.0 * 1024.0));
    }

    private static void Write(StringBuilder report, string label, SampleResult sample, SampleResult? previous)
    {
        var delta = previous is not { } before
            ? ""
            : $"  ΔWS={sample.WorkingSetMb - before.WorkingSetMb:+0.0;-0.0;0.0} MB  ΔPrivate={sample.PrivateMb - before.PrivateMb:+0.0;-0.0;0.0} MB";
        report.AppendLine(
            $"{label,-18} WS={sample.WorkingSetMb,6:F1} MB  Private={sample.PrivateMb,6:F1} MB  " +
            $"PeakWS={sample.PeakWorkingSetMb,6:F1} MB  Managed={sample.ManagedMb,6:F1} MB{delta}");
    }

    private static void WriteCounts(StringBuilder report, string label)
    {
        var count = TryGetDecodeCount();
        if (count is not null)
            report.AppendLine($"  {label}: decode_count={count}");
    }

    private static int? TryGetDecodeCount()
    {
        var type = Type.GetType("Kageyomi.App.Views.Screens.MatchSetupAssets");
        if (type is null) return null;
        var property = type.GetProperty("DecodeCount", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static);
        return property?.GetValue(null) as int?;
    }

    private static bool TryDisposeSetupCache()
    {
        var type = Type.GetType("Kageyomi.App.Views.Screens.MatchSetupAssets");
        if (type is null) return false;
        var method = type.GetMethod("Dispose", BindingFlags.Static | BindingFlags.NonPublic);
        if (method is null) return false;
        method.Invoke(null, null);
        return true;
    }

    private static async Task SettleAsync(int milliseconds)
    {
        await Task.Delay(milliseconds);
        for (var i = 0; i < 4; i++)
            await Dispatcher.UIThread.InvokeAsync(() => { }, DispatcherPriority.Render);
    }

    private static async Task ResizeAndWait(Window window, int width, int height)
    {
        window.Width = width;
        window.Height = height;
        window.Arrange(new Rect(0, 0, width, height));
        window.UpdateLayout();
        for (var i = 0; i < 3; i++)
            await Dispatcher.UIThread.InvokeAsync(() => { }, DispatcherPriority.Render);
    }

    private readonly record struct SampleResult(
        double WorkingSetMb, double PrivateMb, double PeakWorkingSetMb, double ManagedMb);
}
