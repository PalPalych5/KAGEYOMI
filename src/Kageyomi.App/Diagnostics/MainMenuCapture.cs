using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Avalonia.VisualTree;
using SkiaSharp;
using Kageyomi.App.ViewModels;
using Kageyomi.App.Views;
using Kageyomi.App.Views.MainMenu;

namespace Kageyomi.App.Diagnostics;

/// <summary>
/// Диагностический захват скриншотов, пошагового композитинга, проверки всех 6 водопадов,
/// полного жизненного цикла (20 циклов бой↔меню), 30-секундного бенчмарка и записи MP4.
/// </summary>
internal static class MainMenuCapture
{
    public static string? OutputDirectory { get; private set; }
    public static string? BenchmarkDirectory { get; private set; }
    public static string? ProfileDirectory { get; private set; }
    public static string? VerifyResizeDirectory { get; private set; }
    public static string? RecordDirectory { get; private set; }
    public static string? OverlayDirectory { get; private set; }
    public static string? ExitDuringLoadDirectory { get; private set; }

    public static bool IsActive =>
        !string.IsNullOrWhiteSpace(OutputDirectory)
        || !string.IsNullOrWhiteSpace(BenchmarkDirectory)
        || !string.IsNullOrWhiteSpace(ProfileDirectory)
        || !string.IsNullOrWhiteSpace(VerifyResizeDirectory)
        || !string.IsNullOrWhiteSpace(OverlayDirectory)
        || !string.IsNullOrWhiteSpace(ExitDuringLoadDirectory)
        || !string.IsNullOrWhiteSpace(RecordDirectory);

    public static void ParseArgs(string[] args)
    {
        for (var i = 0; i < args.Length - 1; i++)
        {
            if (string.Equals(args[i], "--capture-menu", StringComparison.OrdinalIgnoreCase))
                OutputDirectory = args[i + 1];
            else if (string.Equals(args[i], "--benchmark-menu", StringComparison.OrdinalIgnoreCase))
                BenchmarkDirectory = args[i + 1];
            else if (string.Equals(args[i], "--profile-menu", StringComparison.OrdinalIgnoreCase))
                ProfileDirectory = args[i + 1];
            else if (string.Equals(args[i], "--verify-resize", StringComparison.OrdinalIgnoreCase))
                VerifyResizeDirectory = args[i + 1];
            else if (string.Equals(args[i], "--verify-overlays", StringComparison.OrdinalIgnoreCase))
                OverlayDirectory = args[i + 1];
            else if (string.Equals(args[i], "--verify-exit-during-load", StringComparison.OrdinalIgnoreCase))
                ExitDuringLoadDirectory = args[i + 1];
            else if (string.Equals(args[i], "--record-menu", StringComparison.OrdinalIgnoreCase))
                RecordDirectory = args[i + 1];
        }
    }

    public static void Attach(MainWindow window, MainViewModel model)
    {
        if (!IsActive)
            return;

        window.Opened += async (_, _) =>
        {
            try
            {
                if (!string.IsNullOrWhiteSpace(VerifyResizeDirectory))
                {
                    await WaitFrames(5);
                    await RunVerifyResizeAsync(window, model, VerifyResizeDirectory!);
                    return;
                }

                if (!string.IsNullOrWhiteSpace(OverlayDirectory))
                {
                    await WaitFrames(5);
                    await RunVerifyOverlaysAsync(window, model, OverlayDirectory!);
                    return;
                }

                if (!string.IsNullOrWhiteSpace(ExitDuringLoadDirectory))
                {
                    await WaitFrames(5);
                    Directory.CreateDirectory(ExitDuringLoadDirectory!);
                    var pending = window.StartLocalAsync();
                    if (pending.IsCompleted || model.HasBattle)
                        Program.DiagnosticFailed = true;
                    File.WriteAllText(Path.Combine(ExitDuringLoadDirectory!, "exit_during_load.txt"),
                        $"pending={!pending.IsCompleted}\narenaPrepared={SakuraArena.IsPrepared}\n");
                    return;
                }

                window.WindowState = WindowState.Normal;
                await WaitFrames(3);

                if (!string.IsNullOrWhiteSpace(OutputDirectory))
                    await RunCaptureAsync(window, model, OutputDirectory!);

                if (!string.IsNullOrWhiteSpace(BenchmarkDirectory))
                    await RunBenchmarkAsync(window, model, BenchmarkDirectory!);

                if (!string.IsNullOrWhiteSpace(ProfileDirectory))
                    await RunProfileAsync(window, model, ProfileDirectory!);

                if (!string.IsNullOrWhiteSpace(RecordDirectory))
                    await RunRecordAsync(window, model, RecordDirectory!);
            }
            catch (Exception error)
            {
                Program.DiagnosticFailed = true;
                var dir = VerifyResizeDirectory ?? OverlayDirectory ?? ExitDuringLoadDirectory
                    ?? OutputDirectory ?? BenchmarkDirectory ?? ProfileDirectory ?? RecordDirectory;
                if (!string.IsNullOrWhiteSpace(dir))
                {
                    try
                    {
                        Directory.CreateDirectory(dir);
                        File.WriteAllText(Path.Combine(dir, "mainmenu_error.txt"), error.ToString(), Encoding.UTF8);
                    }
                    catch (IOException)
                    {
                    }
                }
            }
            finally
            {
                window.Close();
            }
        };
    }

    private static async Task RunCaptureAsync(MainWindow window, MainViewModel model, string dir)
    {
        ResetDirectory(dir);
        var report = new StringBuilder();
        try
        {
            // Пошаговая диагностика сборки CompositeBase (для проверки отсутствия швов за логотипом).
            var stepsDir = Path.Combine(dir, "composite_steps");
            MainMenuSceneResources.SaveCompositeSteps(stepsDir);

            var menu = window.FindControl<MainMenuView>("MainMenu")!;
            var scene = menu.SceneControl;
            scene.EnsureInitialized();

            // 1. Чистая статическая композиция без анимаций
            scene.Config = MainMenuAnimationConfig.StaticOnly;
            scene.StepDeterministic(0.0);
            menu.FocusLocalMatch();
            await WaitFrames(2);
            SaveShot(menu, Path.Combine(dir, "00_static_composite_no_anim.png"), 1920, 1080);

            // 2. Все эффекты: t=0, t=2s, t=6s
            scene.Config = MainMenuAnimationConfig.Default;
            scene.Clock.Reset();
            scene.StepDeterministic(0.0);
            SaveShot(menu, Path.Combine(dir, "1920x1080_default.png"), 1920, 1080);

            for (var i = 0; i < 48; i++) scene.StepDeterministic(1.0 / 24.0);
            SaveShot(menu, Path.Combine(dir, "1920x1080_clouds_phase_mid.png"), 1920, 1080);
            for (var i = 0; i < 96; i++) scene.StepDeterministic(1.0 / 24.0);
            SaveShot(menu, Path.Combine(dir, "1920x1080_clouds_phase_late.png"), 1920, 1080);

            // 3. Проверка каждого из 6 водопадов (фактический pixel diff внутри bbox маски)
            report.AppendLine("=== WATERFALL INDIVIDUAL MOTION CHECK (t=0s vs t=1.5s) ===");
            using var wfRes = new MainMenuSceneResources();
            scene.Config = MainMenuAnimationConfig.WaterfallsOnly;
            scene.Clock.Reset();
            scene.StepDeterministic(0.0);
            var wf0 = RenderToBytes(menu, 1672, 941);
            for (var s = 0; s < 36; s++) scene.StepDeterministic(1.0 / 24.0);
            var wf1 = RenderToBytes(menu, 1672, 941);
            var allMoving = true;
            for (var wfIdx = 0; wfIdx < wfRes.Waterfalls.Length; wfIdx++)
            {
                var wf = wfRes.Waterfalls[wfIdx];
                var diff = ComputeMeanAbsDiff(wf0, wf1, 1672, wf.Mask.Bounds);
                var moving = diff > 0.2;
                allMoving &= moving;
                report.AppendLine(string.Format(CultureInfo.InvariantCulture,
                    "{0,-28} bounds=({1:F0},{2:F0},{3:F0},{4:F0})  meanAbsDiff={5:F3}  moving={6}",
                    wf.Name, wf.Mask.Bounds.Left, wf.Mask.Bounds.Top, wf.Mask.Bounds.Width, wf.Mask.Bounds.Height,
                    diff, moving));
            }

            scene.Config = MainMenuAnimationConfig.Default;
            scene.Clock.Reset();
            scene.StepDeterministic(0.0);
            SaveShot(menu, Path.Combine(dir, "1280x720.png"), 1280, 720);
            SaveShot(menu, Path.Combine(dir, "1024x768_4x3.png"), 1024, 768);
            SaveShot(menu, Path.Combine(dir, "2560x1440.png"), 2560, 1440);
            SaveShot(menu, Path.Combine(dir, "1920x820_ultrawide.png"), 1920, 820);

            scene.ReleaseDeterministicMode();
            if (!allMoving)
                throw new InvalidOperationException("Waterfall motion check failed.");
            report.AppendLine("Status=OK");
        }
        catch (Exception ex)
        {
            Program.DiagnosticFailed = true;
            report.AppendLine("Status=ERROR");
            report.AppendLine(ex.ToString());
        }
        finally
        {
            File.WriteAllText(Path.Combine(dir, "capture_report.txt"), report.ToString(), Encoding.UTF8);
        }
    }

    private static async Task RunBenchmarkAsync(MainWindow window, MainViewModel model, string dir)
    {
        Directory.CreateDirectory(dir);
        var report = new StringBuilder();
        try
        {
            var menu = window.FindControl<MainMenuView>("MainMenu")!;
            var scene = menu.SceneControl;
            scene.Config = MainMenuAnimationConfig.Default;
            scene.EnsureInitialized();
            scene.ReleaseDeterministicMode();
            menu.FocusLocalMatch();
            await ResizeAndWait(window, 1280, 720);
            await WaitFrames(5);

            var proc = Process.GetCurrentProcess();
            var scale = window.RenderScaling;
            report.AppendLine("=== LIFECYCLE VERIFICATION (REAL USER NAVIGATION) ===");
            report.AppendLine($"InitialActiveLoopCount={scene.ActiveAnimationLoopCount}");

            // 1. Бой -> пауза
            await window.StartLocalAsync();
            await WaitFrames(4);
            var tB0 = scene.Clock.TotalSeconds;
            var pB0 = scene.PetalsPositionSignature;
            var loopsInBattle = scene.ActiveAnimationLoopCount;
            await Task.Delay(300);
            await WaitFrames(2);
            var tB1 = scene.Clock.TotalSeconds;
            var pB1 = scene.PetalsPositionSignature;
            var pausedInBattle = Math.Abs(tB1 - tB0) < 0.0001 && Math.Abs(pB1 - pB0) < 0.0001;
            report.AppendLine($"AnimationPausedWhileBattleVisible={pausedInBattle} (dt={tB1 - tB0:F5}s, loopCount={loopsInBattle})");

            // 2. Возвращение из боя -> возобновление (проверяем и время, и координаты лепестков)
            model.ReturnToMenu();
            await WaitFrames(4);
            var tR0 = scene.Clock.TotalSeconds;
            var pR0 = scene.PetalsPositionSignature;
            await Task.Delay(350);
            await WaitFrames(4);
            var tR1 = scene.Clock.TotalSeconds;
            var pR1 = scene.PetalsPositionSignature;
            var resumedAfterBattle = tR1 > tR0 + 0.05 && Math.Abs(pR1 - pR0) > 0.1;
            report.AppendLine($"AnimationResumedAfterBattle={resumedAfterBattle} (dt={tR1 - tR0:F3}s, petalDelta={Math.Abs(pR1 - pR0):F2}, loopCount={scene.ActiveAnimationLoopCount})");

            // 3. 20 последовательных циклов входа и выхода из боя
            var maxLoops = 0;
            var allResumed = true;
            for (var i = 0; i < 20; i++)
            {
                await window.StartLocalAsync();
                await WaitFrames(1);
                if (scene.ActiveAnimationLoopCount != 0) allResumed = false;
                model.ReturnToMenu();
                await WaitFrames(2);
                maxLoops = Math.Max(maxLoops, scene.ActiveAnimationLoopCount);
                if (scene.ActiveAnimationLoopCount != 1) allResumed = false;
            }
            var t20_0 = scene.Clock.TotalSeconds;
            await Task.Delay(250);
            await WaitFrames(2);
            var t20_1 = scene.Clock.TotalSeconds;
            var resumedAfterCycles = allResumed && t20_1 > t20_0 + 0.05;
            report.AppendLine($"After20BattleCyclesResumed={resumedAfterCycles} (dt={t20_1 - t20_0:F3}s, maxLoopCount={maxLoops})");

            // 4. Настройки и обратно
            model.IsSettingsOpen = true;
            await WaitFrames(2);
            model.IsSettingsOpen = false;
            await WaitFrames(2);
            var tS0 = scene.Clock.TotalSeconds;
            await Task.Delay(250);
            await WaitFrames(2);
            var tS1 = scene.Clock.TotalSeconds;
            var resumedAfterSettings = tS1 > tS0 + 0.05;
            report.AppendLine($"AnimationResumedAfterSettings={resumedAfterSettings} (dt={tS1 - tS0:F3}s, loopCount={scene.ActiveAnimationLoopCount})");

            // 5. Сворачивание и восстановление окна
            window.WindowState = WindowState.Minimized;
            await Task.Delay(200);
            var tM0 = scene.Clock.TotalSeconds;
            await Task.Delay(250);
            var tM1 = scene.Clock.TotalSeconds;
            window.WindowState = WindowState.Normal;
            await WaitFrames(4);
            var tM2 = scene.Clock.TotalSeconds;
            await Task.Delay(300);
            await WaitFrames(4);
            var tM3 = scene.Clock.TotalSeconds;
            var pausedMinimized = Math.Abs(tM1 - tM0) < 0.0001;
            report.AppendLine($"AnimationPausedMinimized={pausedMinimized} (dt={tM1 - tM0:F5}s)");
            var resumedAfterMinimize = tM3 > tM2 + 0.05;
            report.AppendLine($"AnimationResumedAfterMinimize={resumedAfterMinimize} (dt={tM3 - tM2:F3}s, loopCount={scene.ActiveAnimationLoopCount})");
            report.AppendLine($"ActiveAnimationLoopCount={scene.ActiveAnimationLoopCount}");

            if (!pausedInBattle || !resumedAfterBattle || !resumedAfterCycles ||
                !resumedAfterSettings || !pausedMinimized || !resumedAfterMinimize)
                throw new InvalidOperationException("Menu animation lifecycle check failed.");

            // 30-секундный замер производительности после прогрева
            report.AppendLine();
            report.AppendLine("=== 30s REAL RequestAnimationFrame BENCHMARK ===");
            report.AppendLine($"LogicalClientSize={window.ClientSize.Width:F0}x{window.ClientSize.Height:F0}  DPI_Scale={scale:F2}  PhysicalSize={window.ClientSize.Width * scale:F0}x{window.ClientSize.Height * scale:F0}");
            var tickIntervals = new List<double>(2500);
            var renderOps = new List<double>(2500);
            await Task.Delay(1000); // прогрев
            scene.AnimationTicked = ms => tickIntervals.Add(ms);
            scene.FrameRendered = ms => renderOps.Add(ms);
            proc.Refresh();
            var cpu0 = proc.TotalProcessorTime;
            var sw = Stopwatch.StartNew();
            await Task.Delay(30000);
            sw.Stop();
            scene.AnimationTicked = null;
            scene.FrameRendered = null;
            proc.Refresh();
            var cpu1 = proc.TotalProcessorTime;
            var (backend, usedBytes, limitBytes) = scene.LastRenderBackendInfo;

            var cpuPct = (cpu1 - cpu0).TotalMilliseconds / (sw.Elapsed.TotalMilliseconds * Environment.ProcessorCount) * 100.0;
            var (iAvg, iMed, iP95, iP99, iStd) = Stats(tickIntervals);
            var (rAvg, rMed, rP95, rP99, _) = Stats(renderOps);

            report.AppendLine($"Backend={backend}  GpuCache={usedBytes / (1024.0 * 1024.0):F1}/{limitBytes / (1024.0 * 1024.0):F1} MB");
            report.AppendLine(string.Format(CultureInfo.InvariantCulture,
                "Duration={0:F2}s  RAF_FPS={1:F1}  TickMs(avg/med/p95/p99/std)={2:F2}/{3:F2}/{4:F2}/{5:F2}/{6:F2}",
                sw.Elapsed.TotalSeconds, tickIntervals.Count / sw.Elapsed.TotalSeconds, iAvg, iMed, iP95, iP99, iStd));
            report.AppendLine(string.Format(CultureInfo.InvariantCulture,
                "RenderSubmitMs(avg/med/p95/p99)={0:F2}/{1:F2}/{2:F2}/{3:F2}  CPU={4:F1}%  WS={5:F1}MB  Priv={6:F1}MB  Managed={7:F1}MB",
                rAvg, rMed, rP95, rP99, cpuPct,
                proc.WorkingSet64 / (1024.0 * 1024.0),
                proc.PrivateMemorySize64 / (1024.0 * 1024.0),
                GC.GetTotalMemory(false) / (1024.0 * 1024.0)));
            report.AppendLine("Status=OK");
        }
        catch (Exception ex)
        {
            Program.DiagnosticFailed = true;
            report.AppendLine("Status=ERROR");
            report.AppendLine(ex.ToString());
        }
        finally
        {
            File.WriteAllText(Path.Combine(dir, "benchmark.txt"), report.ToString(), Encoding.UTF8);
        }
    }

    private static async Task RunProfileAsync(MainWindow window, MainViewModel model, string dir)
    {
        Directory.CreateDirectory(dir);
        var report = new StringBuilder();
        try
        {
            var menu = window.FindControl<MainMenuView>("MainMenu")!;
            var scene = menu.SceneControl;
            scene.EnsureInitialized();
            scene.ReleaseDeterministicMode();
            menu.FocusLocalMatch();
            await ResizeAndWait(window, 1280, 720);
            await WaitFrames(5);

            var proc = Process.GetCurrentProcess();
            var scale = window.RenderScaling;
            report.AppendLine($"=== PER-EFFECT PROFILE (Logical={window.ClientSize.Width:F0}x{window.ClientSize.Height:F0}  DPI={scale:F2}  Physical={window.ClientSize.Width * scale:F0}x{window.ClientSize.Height * scale:F0}) ===");
            report.AppendLine("Mode             | RAF_FPS | TickAvg | TickP95 | TickStd | SubmitAvg | SubmitP95 | CPU%  | GpuMB  | WS_MB  | PrivMB | ManagedMB");

            (string name, MainMenuAnimationConfig cfg, int ms)[] modes =
            [
                ("StaticOnly",     MainMenuAnimationConfig.StaticOnly,     10000),
                ("PetalsOnly",     MainMenuAnimationConfig.PetalsOnly,     10000),
                ("CloudsOnly",     MainMenuAnimationConfig.CloudsOnly,     10000),
                ("WaterfallsOnly", MainMenuAnimationConfig.WaterfallsOnly, 10000),
                ("LakeOnly",       MainMenuAnimationConfig.LakeOnly,       10000),
                ("Default(All)",   MainMenuAnimationConfig.Default,        30000),
            ];

            foreach (var (name, cfg, durationMs) in modes)
            {
                scene.Config = cfg;
                await WaitFrames(4);
                await Task.Delay(1200); // прогрев перед замером

                var ticks = new List<double>(2500);
                var submits = new List<double>(2500);
                scene.AnimationTicked = ms => ticks.Add(ms);
                scene.FrameRendered = ms => submits.Add(ms);
                proc.Refresh();
                var cpu0 = proc.TotalProcessorTime;
                var sw = Stopwatch.StartNew();
                await Task.Delay(durationMs);
                sw.Stop();
                scene.AnimationTicked = null;
                scene.FrameRendered = null;
                proc.Refresh();
                var cpu1 = proc.TotalProcessorTime;

                var (_, usedBytes, _) = scene.LastRenderBackendInfo;
                var cpuPct = (cpu1 - cpu0).TotalMilliseconds / (sw.Elapsed.TotalMilliseconds * Environment.ProcessorCount) * 100.0;
                var (tAvg, _, tP95, _, tStd) = Stats(ticks);
                var (sAvg, _, sP95, _, _) = Stats(submits);
                report.AppendLine(string.Format(CultureInfo.InvariantCulture,
                    "{0,-16} | {1,7:F1} | {2,7:F2} | {3,7:F2} | {4,7:F2} | {5,9:F2} | {6,9:F2} | {7,5:F1} | {8,6:F1} | {9,6:F1} | {10,6:F1} | {11,9:F1}",
                    name, ticks.Count / sw.Elapsed.TotalSeconds, tAvg, tP95, tStd, sAvg, sP95, cpuPct,
                    usedBytes / (1024.0 * 1024.0),
                    proc.WorkingSet64 / (1024.0 * 1024.0),
                    proc.PrivateMemorySize64 / (1024.0 * 1024.0),
                    GC.GetTotalMemory(false) / (1024.0 * 1024.0)));
            }

            // Проверка памяти после прогрева, 5, 10 и 20 циклов бой<->меню.
            report.AppendLine();
            report.AppendLine("=== MEMORY LIFECYCLE (Warmup / 5 / 10 / 20 Battle<->Menu Cycles) ===");
            scene.Config = MainMenuAnimationConfig.Default;
            await WaitFrames(3);
            LogMem("Warmup");
            var maxLoops = 0;
            for (var c = 1; c <= 20; c++)
            {
                await window.StartLocalAsync();
                await WaitFrames(1);
                model.ReturnToMenu();
                await WaitFrames(2);
                maxLoops = Math.Max(maxLoops, scene.ActiveAnimationLoopCount);
                if (c is 5 or 10 or 20)
                    LogMem($"After_{c}_Cycles");
            }
            report.AppendLine($"MaxActiveLoopCountDuringCycles={maxLoops}");
            report.AppendLine("Status=OK");

            void LogMem(string label)
            {
                proc.Refresh();
                var (_, usedBytes, limitBytes) = scene.LastRenderBackendInfo;
                report.AppendLine(string.Format(CultureInfo.InvariantCulture,
                    "{0,-18} WS={1:F1}MB  Priv={2:F1}MB  Managed={3:F1}MB  GpuCache={4:F1}/{5:F1}MB  LoopCount={6}",
                    label,
                    proc.WorkingSet64 / (1024.0 * 1024.0),
                    proc.PrivateMemorySize64 / (1024.0 * 1024.0),
                    GC.GetTotalMemory(false) / (1024.0 * 1024.0),
                    usedBytes / (1024.0 * 1024.0),
                    limitBytes / (1024.0 * 1024.0),
                    scene.ActiveAnimationLoopCount));
            }
        }
        catch (Exception ex)
        {
            Program.DiagnosticFailed = true;
            report.AppendLine("Status=ERROR");
            report.AppendLine(ex.ToString());
        }
        finally
        {
            File.WriteAllText(Path.Combine(dir, "profile.txt"), report.ToString(), Encoding.UTF8);
        }
    }

    /// <summary>
    /// Визуальная и ресурсная проверка ленивых оверлеев: скриншоты экранов, объём
    /// тонированных растров надписей до/после скрытия и момент подготовки арены.
    /// </summary>
    private static async Task RunVerifyOverlaysAsync(MainWindow window, MainViewModel model, string dir)
    {
        Directory.CreateDirectory(dir);
        using var report = new StreamWriter(Path.Combine(dir, "overlays_report.txt"), false, Encoding.UTF8);

        void Log(string label) =>
            report.WriteLine($"{label} ArenaPrepared={SakuraArena.IsPrepared}");

        void Click(string name)
        {
            var button = window.GetVisualDescendants().OfType<Button>()
                .FirstOrDefault(b => b.Name == name)
                ?? throw new InvalidOperationException($"Button '{name}' not found.");
            button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        }

        void Shot(string file) => SaveShot(window, Path.Combine(dir, file),
            Math.Max(1, (int)Math.Round(window.ClientSize.Width)),
            Math.Max(1, (int)Math.Round(window.ClientSize.Height)));

        try
        {
            window.WindowState = WindowState.Normal;
            await ResizeAndWait(window, 1280, 720);
            Shot("01_menu.png");
            Log("menu_baseline");
            Click("SettingsButton");
            Shot("02_settings.png");
            Log("settings_open");
            Click("BackFromSettings");
            Log("settings_closed");

            var loading = window.FindControl<Grid>("BattleLoadingOverlay")
                ?? throw new InvalidOperationException("BattleLoadingOverlay not found.");
            // Отмена и ошибка не публикуют матч и допускают немедленный повтор.
            var pending = window.StartLocalAsync();
            window.CancelPreparation();
            await pending;
            if (model.HasBattle || loading.IsVisible)
                throw new InvalidOperationException("Cancellation failed.");
            try
            {
                SakuraArena.LoadOverrideForTests = _ => throw new IOException("Test arena load failure");
                await window.StartLocalAsync();
                if (model.HasBattle || !loading.IsVisible)
                    throw new InvalidOperationException("Failed load exposed battle.");
            }
            finally
            {
                SakuraArena.LoadOverrideForTests = null;
                window.CancelPreparation();
            }
            Log("cancel_error_recovered");

            var preparation = window.StartLocalAsync();
            Click("LocalMatch");
            if (!loading.IsVisible || model.HasBattle)
                throw new InvalidOperationException("Battle preparation was bypassed.");
            Shot("05_battle_loading_overlay.png");
            await preparation.WaitAsync(TimeSpan.FromSeconds(15));
            if (loading.IsVisible || !model.HasBattle || !SakuraArena.IsPrepared)
                throw new InvalidOperationException("Battle failed to start.");

            await WaitFrames(2);
            Shot("06_first_battle.png");
            Log("first_battle");
            var pauseButton = window.GetVisualDescendants().OfType<Button>()
                .First(b => AutomationProperties.GetName(b) == "Пауза");
            pauseButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Shot("03_pause.png");
            Log("pause_open");
            Click("PauseExitButton");
            Shot("04_confirm.png");
            Click("CancelNavigation");
            Click("PauseRestartButton");
            Shot("10_restart_confirm.png");
            Click("AcceptNavigation");
            if (model.IsBattleMenuOpen || model.Battle?.Frame != 0)
                throw new InvalidOperationException("Restart failed.");

            pauseButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Click("PauseMenuButton");
            Click("AcceptNavigation");
            if (model.HasBattle)
                throw new InvalidOperationException("Return to menu failed.");
            Shot("07_menu_after_battle.png");
            Log("menu_after_battle");

            Click("LocalMatch");
            await WaitFrames(3);
            if (model.CurrentScreen != AppScreen.LocalSetup)
                throw new InvalidOperationException("Local match setup did not open.");
            Click("StartMatchButton");
            await WaitFrames(3);
            if (loading.IsVisible || !model.HasBattle)
                throw new InvalidOperationException("Unexpected repeat preparation.");
            await WaitFrames(2);
            Shot("08_repeat_battle.png");
            Log("repeat_battle");
            report.WriteLine("Status=OK");
        }
        catch (Exception ex)
        {
            Program.DiagnosticFailed = true;
            report.WriteLine("Status=ERROR");
            report.WriteLine(ex);
        }
    }

    private static async Task RunVerifyResizeAsync(MainWindow window, MainViewModel model, string dir)
    {
        ResetDirectory(dir);
        var report = new StringBuilder();
        var proc = Process.GetCurrentProcess();
        try
        {
            var menu = window.FindControl<MainMenuView>("MainMenu")!;
            var scene = menu.SceneControl;
            scene.EnsureInitialized();
            scene.Config = MainMenuAnimationConfig.Default;
            scene.ReleaseDeterministicMode();
            menu.FocusLocalMatch();

            // 1. Первый запуск — окно должно открываться в развёрнутом состоянии.
            await WaitFrames(6);
            report.AppendLine($"FirstLaunch_WindowState={window.WindowState}");
            report.AppendLine($"FirstLaunch_Logical={window.ClientSize.Width:F0}x{window.ClientSize.Height:F0}  DPI={window.RenderScaling:F2}  Physical={window.ClientSize.Width * window.RenderScaling:F0}x{window.ClientSize.Height * window.RenderScaling:F0}");
            SaveShot(window, Path.Combine(dir, "01_first_launch_maximized.png"), Math.Max(800, (int)window.ClientSize.Width), Math.Max(600, (int)window.ClientSize.Height));

            // 2. Обычный оконный режим (1120×760).
            window.WindowState = WindowState.Normal;
            await ResizeAndWait(window, 1120, 760);
            await WaitFrames(4);
            report.AppendLine($"Windowed_Logical={window.ClientSize.Width:F0}x{window.ClientSize.Height:F0}  DPI={window.RenderScaling:F2}");
            SaveShot(window, Path.Combine(dir, "02_windowed_1120x760.png"), (int)window.ClientSize.Width, (int)window.ClientSize.Height);

            // 3. Повторное разворачивание того же окна + 2x кропы пагоды и правой конструкции крыши/стойки.
            window.WindowState = WindowState.Maximized;
            await WaitFrames(6);
            var mw = (int)Math.Round(window.ClientSize.Width);
            var mh = (int)Math.Round(window.ClientSize.Height);
            report.AppendLine($"ReMaximized_Logical={mw}x{mh}  DPI={window.RenderScaling:F2}  Physical={mw * window.RenderScaling:F0}x{mh * window.RenderScaling:F0}");
            var maxPath = Path.Combine(dir, "03_remaximized_same_window.png");
            SaveShot(window, maxPath, mw, mh);
            SaveZoomCrop(maxPath, Path.Combine(dir, "crop_maximized_pagoda_sky.png"),
                new SKRectI((int)(mw * 0.68), (int)(mh * 0.14), (int)(mw * 0.80), (int)(mh * 0.45)), scale: 2);
            SaveZoomCrop(maxPath, Path.Combine(dir, "crop_maximized_roof_column.png"),
                new SKRectI((int)(mw * 0.88), 0, mw, (int)(mh * 0.50)), scale: 2);

            // 4. Повторное восстановление обычного размера.
            window.WindowState = WindowState.Normal;
            await ResizeAndWait(window, 1120, 760);
            SaveShot(window, Path.Combine(dir, "04_rerestored_windowed.png"), (int)window.ClientSize.Width, (int)window.ClientSize.Height);

            // 5. Последовательное изменение размеров одного и того же окна.
            (int w, int h)[] sizes = [(1024, 768), (1280, 720), (1280, 800), (1366, 768), (1440, 900), (1600, 900), (1920, 820)];
            foreach (var (sw, sh) in sizes)
            {
                await ResizeAndWait(window, sw, sh);
                SaveShot(window, Path.Combine(dir, $"resize_{sw}x{sh}.png"), (int)window.ClientSize.Width, (int)window.ClientSize.Height);
            }

            // 6. Проверка жизненного цикла (20 циклов бой<->меню) в Windowed, Maximized и Fullscreen
            // с реальным замером времени, движения лепестков и числа отрисованных кадров за 2 с.
            report.AppendLine();
            var allModesPassed = true;
            report.AppendLine("=== BATTLE-RETURN LIFECYCLE (20 cycles per display mode) ===");
            foreach (var (modeName, modeState) in new[] { ("Windowed", WindowState.Normal), ("Maximized", WindowState.Maximized), ("Fullscreen", WindowState.FullScreen) })
            {
                window.WindowState = modeState;
                if (modeState == WindowState.Normal)
                    await ResizeAndWait(window, 1120, 760);
                else
                    await WaitFrames(4);

                var maxLoops = 0;
                var allPaused = true;
                for (var i = 0; i < 20; i++)
                {
                    await window.StartLocalAsync();
                    await WaitFrames(1);
                    if (scene.ActiveAnimationLoopCount != 0) allPaused = false;
                    model.ReturnToMenu();
                    await WaitFrames(2);
                    maxLoops = Math.Max(maxLoops, scene.ActiveAnimationLoopCount);
                }

                var frames = 0;
                scene.FrameRendered = _ => frames++;
                var t0 = scene.Clock.TotalSeconds;
                var p0 = scene.PetalsPositionSignature;
                await Task.Delay(2000);
                await WaitFrames(3);
                scene.FrameRendered = null;
                var dt = scene.Clock.TotalSeconds - t0;
                var dp = Math.Abs(scene.PetalsPositionSignature - p0);
                var resumed = dt > 0.3 && dp > 1.0 && frames > 10;
                allModesPassed &= allPaused && resumed;
                report.AppendLine(string.Format(CultureInfo.InvariantCulture,
                    "{0,-10}: pausedInBattle={1}  resumed={2}  dt={3:F3}s  petalDelta={4:F2}  frames={5}  loop={6}  maxLoop={7}",
                    modeName, allPaused, resumed, dt, dp, frames, scene.ActiveAnimationLoopCount, maxLoops));
            }

            // 7. Сворачивание и восстановление приложения.
            window.WindowState = WindowState.Minimized;
            await Task.Delay(200);
            window.WindowState = WindowState.Maximized;
            await WaitFrames(4);
            var tm0 = scene.Clock.TotalSeconds;
            await Task.Delay(350);
            await WaitFrames(3);
            var tm1 = scene.Clock.TotalSeconds;
            var resumedAfterRestore = tm1 > tm0 + 0.05;
            report.AppendLine($"MinimizeRestore_Resumed={resumedAfterRestore} (dt={tm1 - tm0:F3}s, loop={scene.ActiveAnimationLoopCount})");

            if (!allModesPassed || !resumedAfterRestore)
                throw new InvalidOperationException("Menu animation lifecycle check failed.");

            // 8. Быстрый контрольный замер в Maximized (15 с) для подтверждения сохранения FPS.
            report.AppendLine();
            report.AppendLine("=== DISPLAY MODE PERFORMANCE COMPARISON (15s each) ===");
            report.AppendLine("Mode       | Logical   | Physical  | DPI  | RAF_FPS | TickAvg | TickP95 | TickStd | SubmitAvg | CPU% | GpuMB | WS_MB");
            await MeasureModeAsync("Maximized", WindowState.Maximized, 0, 0);
            report.AppendLine("Status=OK");

            async Task MeasureModeAsync(string label, WindowState state, int w, int h)
            {
                window.WindowState = state;
                if (state == WindowState.Normal && w > 0 && h > 0)
                    await ResizeAndWait(window, w, h);
                else
                    await WaitFrames(5);
                await Task.Delay(1200);

                var ticks = new List<double>(1200);
                var submits = new List<double>(1200);
                scene.AnimationTicked = ms => ticks.Add(ms);
                scene.FrameRendered = ms => submits.Add(ms);
                proc.Refresh();
                var cpu0 = proc.TotalProcessorTime;
                var sw = Stopwatch.StartNew();
                await Task.Delay(15000);
                sw.Stop();
                scene.AnimationTicked = null;
                scene.FrameRendered = null;
                proc.Refresh();
                var cpu1 = proc.TotalProcessorTime;

                var (_, usedBytes, _) = scene.LastRenderBackendInfo;
                var dpi = window.RenderScaling;
                var lw = window.ClientSize.Width;
                var lh = window.ClientSize.Height;
                var cpuPct = (cpu1 - cpu0).TotalMilliseconds / (sw.Elapsed.TotalMilliseconds * Environment.ProcessorCount) * 100.0;
                var (tAvg, _, tP95, _, tStd) = Stats(ticks);
                var (sAvg, _, _, _, _) = Stats(submits);
                report.AppendLine(string.Format(CultureInfo.InvariantCulture,
                    "{0,-10} | {1,4:F0}x{2,-4:F0} | {3,4:F0}x{4,-4:F0} | {5,4:F2} | {6,7:F1} | {7,7:F2} | {8,7:F2} | {9,7:F2} | {10,9:F2} | {11,4:F1} | {12,5:F1} | {13,5:F1}",
                    label, lw, lh, lw * dpi, lh * dpi, dpi,
                    ticks.Count / sw.Elapsed.TotalSeconds, tAvg, tP95, tStd, sAvg, cpuPct,
                    usedBytes / (1024.0 * 1024.0), proc.WorkingSet64 / (1024.0 * 1024.0)));
            }
        }
        catch (Exception ex)
        {
            Program.DiagnosticFailed = true;
            report.AppendLine("Status=ERROR");
            report.AppendLine(ex.ToString());
        }
        finally
        {
            File.WriteAllText(Path.Combine(dir, "verify_resize_report.txt"), report.ToString(), Encoding.UTF8);
        }
    }

    private static void SaveZoomCrop(string srcPath, string dstPath, SKRectI crop, int scale)
    {
        using var full = SKBitmap.Decode(srcPath);
        if (full is null) return;
        var safe = SKRectI.Intersect(crop, new SKRectI(0, 0, full.Width, full.Height));
        if (safe.Width <= 0 || safe.Height <= 0) return;
        using var sub = new SKBitmap(safe.Width, safe.Height);
        if (!full.ExtractSubset(sub, safe)) return;
        using var outBmp = new SKBitmap(safe.Width * scale, safe.Height * scale);
        using (var cv = new SKCanvas(outBmp))
            cv.DrawBitmap(sub, new SKRect(0, 0, outBmp.Width, outBmp.Height));
        using var img = SKImage.FromBitmap(outBmp);
        using var data = img.Encode(SKEncodedImageFormat.Png, 100);
        using var fs = File.Create(dstPath);
        data.SaveTo(fs);
    }

    private static async Task RunRecordAsync(MainWindow window, MainViewModel model, string dir)
    {
        ResetDirectory(dir);
        var ffmpeg = Environment.GetEnvironmentVariable("KAGEYOMI_FFMPEG") ?? "ffmpeg";
        var menu = window.FindControl<MainMenuView>("MainMenu")!;
        var scene = menu.SceneControl;
        scene.Config = MainMenuAnimationConfig.Default;
        scene.EnsureInitialized();
        menu.FocusLocalMatch();
        var log = new StringBuilder();
        log.AppendLine("01..03=DeterministicFrameByFrame (24fps); 04=RealNavigationTransition");

        try
        {
            var fullFrames = Path.Combine(dir, "_frames_full");
            ResetDirectory(fullFrames);
            const int fps = 24;
            const int totalFrames = 30 * fps;
            const double dt = 1.0 / fps;
            scene.Clock.Reset();
            scene.StepDeterministic(0.0);

            for (var i = 0; i < totalFrames; i++)
            {
                scene.StepDeterministic(dt);
                SaveShot(menu, Path.Combine(fullFrames, $"f_{i:D4}.png"), 1280, 720);
                if (i % 60 == 0)
                    await Dispatcher.UIThread.InvokeAsync(() => { }, DispatcherPriority.Background);
            }

            var inputPattern = Path.Combine(fullFrames, "f_%04d.png");
            RunFfmpeg(ffmpeg, $"-y -framerate {fps} -i \"{inputPattern}\" -c:v libx264 -pix_fmt yuv420p -crf 20 -preset fast \"{Path.Combine(dir, "01_main_menu_full_30s.mp4")}\"", log, "01_main_menu_full_30s.mp4");
            RunFfmpeg(ffmpeg, $"-y -framerate {fps} -i \"{inputPattern}\" -t 20 -vf \"crop=480:320:800:0,scale=960:640\" -c:v libx264 -pix_fmt yuv420p -crf 20 -preset fast \"{Path.Combine(dir, "02_clouds_roof_and_pagoda.mp4")}\"", log, "02_clouds_roof_and_pagoda.mp4");
            RunFfmpeg(ffmpeg, $"-y -framerate {fps} -i \"{inputPattern}\" -t 12 -vf \"crop=470:240:680:350,scale=940:480\" -c:v libx264 -pix_fmt yuv420p -crf 20 -preset fast \"{Path.Combine(dir, "03_all_6_waterfalls_zoom.mp4")}\"", log, "03_all_6_waterfalls_zoom.mp4");
            Directory.Delete(fullFrames, recursive: true);

            // 4. Реальный пользовательский сценарий: живое меню -> вход в бой -> возврат -> анимация продолжает идти
            var navFrames = Path.Combine(dir, "_frames_nav");
            ResetDirectory(navFrames);
            scene.ReleaseDeterministicMode();
            await ResizeAndWait(window, 1280, 720);
            var n = 0;
            for (var i = 0; i < 36; i++)
            {
                await WaitFrames(1);
                SaveShot(window, Path.Combine(navFrames, $"f_{n++:D4}.png"), 1280, 720);
            }
            await window.StartLocalAsync();
            for (var i = 0; i < 24; i++)
            {
                await WaitFrames(1);
                SaveShot(window, Path.Combine(navFrames, $"f_{n++:D4}.png"), 1280, 720);
            }
            model.ReturnToMenu();
            menu.FocusLocalMatch();
            for (var i = 0; i < 48; i++)
            {
                await WaitFrames(1);
                SaveShot(window, Path.Combine(navFrames, $"f_{n++:D4}.png"), 1280, 720);
            }
            RunFfmpeg(ffmpeg, $"-y -framerate 24 -i \"{Path.Combine(navFrames, "f_%04d.png")}\" -c:v libx264 -pix_fmt yuv420p -crf 20 -preset fast \"{Path.Combine(dir, "04_real_navigation_battle_return.mp4")}\"", log, "04_real_navigation_battle_return.mp4");
            Directory.Delete(navFrames, recursive: true);

            log.AppendLine("Status=OK");
        }
        catch (Exception ex)
        {
            Program.DiagnosticFailed = true;
            log.AppendLine("Status=ERROR");
            log.AppendLine(ex.ToString());
        }
        finally
        {
            File.WriteAllText(Path.Combine(dir, "record.log"), log.ToString(), Encoding.UTF8);
        }
    }

    private static byte[] RenderToBytes(Control control, int width, int height)
    {
        var prevW = control.Width;
        var prevH = control.Height;
        control.Width = width;
        control.Height = height;
        using var rtb = new RenderTargetBitmap(new PixelSize(width, height), new Vector(96, 96));
        control.Measure(new Size(width, height));
        control.Arrange(new Rect(0, 0, width, height));
        control.UpdateLayout();
        rtb.Render(control);
        control.Width = prevW;
        control.Height = prevH;

        using var ms = new MemoryStream();
#pragma warning disable CS0618
        rtb.Save(ms);
#pragma warning restore CS0618
        using var bmp = SKBitmap.Decode(ms.ToArray());
        return bmp.Bytes;
    }

    private static double ComputeMeanAbsDiff(byte[] a, byte[] b, int stridePx, SKRect rect)
    {
        int x0 = Math.Max(0, (int)rect.Left), x1 = Math.Min(stridePx, (int)rect.Right);
        int y0 = Math.Max(0, (int)rect.Top), y1 = Math.Min(a.Length / (stridePx * 4), (int)rect.Bottom);
        double sum = 0;
        long count = 0;
        for (var y = y0; y < y1; y++)
        {
            var row = y * stridePx * 4;
            for (var x = x0; x < x1; x++)
            {
                var idx = row + x * 4;
                sum += Math.Abs(a[idx] - b[idx]) + Math.Abs(a[idx + 1] - b[idx + 1]) + Math.Abs(a[idx + 2] - b[idx + 2]);
                count += 3;
            }
        }
        return count == 0 ? 0.0 : sum / count;
    }

    private static (double avg, double med, double p95, double p99, double std) Stats(List<double> values)
    {
        if (values.Count == 0) return (0, 0, 0, 0, 0);
        values.Sort();
        var avg = values.Average();
        var med = values[values.Count / 2];
        var p95 = values[Math.Min(values.Count - 1, (int)(values.Count * 0.95))];
        var p99 = values[Math.Min(values.Count - 1, (int)(values.Count * 0.99))];
        var variance = values.Sum(v => (v - avg) * (v - avg)) / values.Count;
        return (avg, med, p95, p99, Math.Sqrt(variance));
    }

    private static void RunFfmpeg(string ffmpeg, string args, StringBuilder log, string label)
    {
        var psi = new ProcessStartInfo(ffmpeg, args)
        {
            RedirectStandardError = true,
            RedirectStandardOutput = true,
            UseShellExecute = false,
            CreateNoWindow = true,
        };
        using var p = Process.Start(psi) ?? throw new InvalidOperationException($"Failed to start ffmpeg for {label}");
        var err = p.StandardError.ReadToEnd();
        p.WaitForExit();
        log.AppendLine($"{label}: exit={p.ExitCode}");
        if (p.ExitCode != 0)
        {
            log.AppendLine(err);
            throw new InvalidOperationException($"ffmpeg failed for {label} (exit={p.ExitCode})");
        }
    }

    private static void ResetDirectory(string dir)
    {
        if (Directory.Exists(dir))
            Directory.Delete(dir, recursive: true);
        Directory.CreateDirectory(dir);
    }

    private static async Task ResizeAndWait(Window window, int width, int height)
    {
        window.Width = width;
        window.Height = height;
        window.Arrange(new Rect(0, 0, width, height));
        window.UpdateLayout();
        await WaitFrames(3);
    }

    private static void SaveShot(Control control, string path, int width, int height)
    {
        var prevW = control.Width;
        var prevH = control.Height;
        control.Width = width;
        control.Height = height;
        using var rtb = new RenderTargetBitmap(new PixelSize(width, height), new Vector(96, 96));
        control.Measure(new Size(width, height));
        control.Arrange(new Rect(0, 0, width, height));
        control.UpdateLayout();
        rtb.Render(control);
#pragma warning disable CS0618
        rtb.Save(path);
#pragma warning restore CS0618
        control.Width = prevW;
        control.Height = prevH;
    }

    private static async Task WaitFrames(int count)
    {
        for (var i = 0; i < count; i++)
            await Dispatcher.UIThread.InvokeAsync(() => { }, DispatcherPriority.Render);
    }
}
