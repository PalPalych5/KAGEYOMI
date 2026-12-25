using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using ReactiveUI.Primitives;
using SkiaSharp;
using Kageyomi.App.ViewModels;
using Kageyomi.App.Views;
using Kageyomi.Rendering.Controls;
using Kageyomi.Rendering.Controls.Layers;
using Kageyomi.Rendering.Models;

namespace Kageyomi.App.Diagnostics;

public sealed class PerfBenchmarkOptions
{
    internal bool RunNavigation { get; init; }
    public bool RunBench { get; init; }
    public bool RunSoak { get; init; }
    public bool RunLayerProfile { get; init; }
    public bool RunAlphaScan { get; init; }
    public bool MeasureGpuFlush { get; init; }
    public bool EnableCulling { get; init; } = true;
    public bool EnableSkipEmptyInvalidation { get; init; } = true;
    public bool EnableOptE { get; init; } = true;
    public string Label { get; init; } = "default";
    public string OutputDir { get; init; } = Path.Combine(AppContext.BaseDirectory, "perf-results");
    public string? ScreenshotDir { get; init; }
    public int Runs { get; init; } = 3;
    public double ScenarioSeconds { get; init; } = 2.5;
    public int SoakCycles { get; init; } = 15;
    public double SoakMinutes { get; init; } = 0;
    public bool TrimTransparent { get; init; } = true;
    public int? MaxLayerWidth { get; init; }

    public static PerfBenchmarkOptions? Parse(string[] args)
    {
        var navigation = false;
        var runBench = false;
        var runSoak = false;
        var runLayerProfile = false;
        var runAlphaScan = false;
        var measureGpuFlush = false;
        var enableCulling = true;
        var enableSkipInv = true;
        var enableOptE = true;
        var label = "default";
        var outDir = Path.Combine(AppContext.BaseDirectory, "perf-results");
        string? shotDir = null;
        var runs = 3;
        var seconds = 2.5;
        var soakCycles = 15;
        var soakMinutes = 0.0;
        var trimTransparent = true;
        int? maxLayerWidth = null;

        for (var i = 0; i < args.Length; i++)
        {
            switch (args[i])
            {
                case "--perf-navigation":
                    navigation = true;
                    break;
                case "--perf-bench":
                    runBench = true;
                    break;
                case "--perf-soak":
                    runSoak = true;
                    break;
                case "--perf-layer-profile":
                    runLayerProfile = true;
                    break;
                case "--perf-alpha-scan":
                    runAlphaScan = true;
                    break;
                case "--perf-gpu-flush":
                    measureGpuFlush = true;
                    break;
                case "--perf-no-culling":
                    enableCulling = false;
                    break;
                case "--perf-no-skip-inv":
                    enableSkipInv = false;
                    break;
                case "--perf-no-opt-e":
                    enableOptE = false;
                    break;
                case "--perf-label" when i + 1 < args.Length:
                    label = args[++i];
                    break;
                case "--perf-out" when i + 1 < args.Length:
                    outDir = args[++i];
                    break;
                case "--perf-screenshots" when i + 1 < args.Length:
                    shotDir = args[++i];
                    break;
                case "--perf-runs" when i + 1 < args.Length && int.TryParse(args[++i], out var r):
                    runs = Math.Max(1, r);
                    break;
                case "--perf-duration" when i + 1 < args.Length && double.TryParse(args[++i], NumberStyles.Float, CultureInfo.InvariantCulture, out var s):
                    seconds = Math.Max(0.5, s);
                    break;
                case "--perf-soak-cycles" when i + 1 < args.Length && int.TryParse(args[++i], out var c):
                    soakCycles = Math.Max(1, c);
                    break;
                case "--perf-soak-minutes" when i + 1 < args.Length && double.TryParse(args[++i], NumberStyles.Float, CultureInfo.InvariantCulture, out var m):
                    soakMinutes = Math.Max(0, m);
                    break;
                case "--perf-no-trim":
                    trimTransparent = false;
                    break;
                case "--perf-max-layer-width" when i + 1 < args.Length && int.TryParse(args[++i], out var mw):
                    maxLayerWidth = Math.Max(256, mw);
                    break;
            }
        }

        if (!navigation && !runBench && !runSoak && !runLayerProfile && !runAlphaScan && shotDir is null)
            return null;

        return new PerfBenchmarkOptions
        {
            RunNavigation = navigation,
            RunBench = runBench,
            RunSoak = runSoak,
            RunLayerProfile = runLayerProfile,
            RunAlphaScan = runAlphaScan,
            MeasureGpuFlush = measureGpuFlush,
            EnableCulling = enableCulling,
            EnableSkipEmptyInvalidation = enableSkipInv,
            EnableOptE = enableOptE,
            Label = label,
            OutputDir = outDir,
            ScreenshotDir = shotDir,
            Runs = runs,
            ScenarioSeconds = seconds,
            SoakCycles = soakCycles,
            SoakMinutes = soakMinutes,
            TrimTransparent = trimTransparent,
            MaxLayerWidth = maxLayerWidth
        };
    }
}

public sealed record TimingStats(
    int SampleCount,
    double AvgFps,
    double OnePercentLowFps,
    double AvgMs,
    double P95Ms,
    double P99Ms,
    double MaxMs,
    double MinMs);

public sealed record ScenarioRunResult(
    string Scenario,
    int RunIndex,
    double DurationSeconds,
    TimingStats Raf,
    TimingStats RenderThread,
    TimingStats UiWork,
    TimingStats GpuFlush,
    double RenderThreadOpAvgMs,
    double AllocatedMbPerSec,
    int Gen0Delta,
    int Gen1Delta,
    int Gen2Delta,
    double WorkingSetMb,
    double PrivateMemoryMb,
    long GrCacheUsedBytes,
    int GrCacheCount,
    long GrCacheLimitBytes,
    double SimDispatchFps);

public sealed record BenchmarkReport(
    string Label,
    string TimestampUtc,
    string BuildConfiguration,
    string DotNetVersion,
    string OsDescription,
    string ProcessorCount,
    double WindowLogicalWidth,
    double WindowLogicalHeight,
    double RenderScaling,
    bool EnableCulling,
    bool EnableSkipEmptyInvalidation,
    bool EnableOptE,
    bool MeasureGpuFlush,
    SkiaBackendSnapshot? BackendBeforeWarmup,
    SkiaBackendSnapshot? BackendAfterWarmup,
    List<ScenarioRunResult> Runs);

public sealed record LayerProfileRow(
    string Config,
    double AvgFps,
    double OnePercentLowFps,
    double AvgFrameMs,
    double P95FrameMs,
    double AvgGpuFlushMs,
    double P95GpuFlushMs,
    double GrCacheMb,
    int GrCacheCount);

public sealed record AlphaScanRow(
    string File,
    int Width,
    int Height,
    double UncompressedMb,
    double TransparentPct,
    double OpaquePct,
    int CropX,
    int CropY,
    int CropW,
    int CropH,
    double CropSavePct);

public sealed record SoakCheckpoint(
    string Label,
    double ElapsedSeconds,
    double WorkingSetMb,
    double PrivateMemoryMb,
    double GcHeapAfterCollectMb,
    long GrCacheUsedBytes,
    int GrCacheCount,
    long GrCacheLimitBytes,
    double RecentPanFps,
    double RecentPanP95Ms,
    double RecentGpuFlushAvgMs);

internal static partial class BattlePerformanceBenchmark
{
    public static PerfBenchmarkOptions? CurrentOptions { get; set; }

    public static void Attach(MainWindow window, PerfBenchmarkOptions options)
    {
        window.Opened += async (_, _) =>
        {
            try
            {
                if (options.RunNavigation)
                {
                    await RunNavigationAsync(window, options);
                    return;
                }
                await Task.Delay(400);
                await RunAsync(window, options);
            }
            catch (Exception ex)
            {
                Program.DiagnosticFailed = true;
                Directory.CreateDirectory(options.OutputDir);
                await File.WriteAllTextAsync(Path.Combine(options.OutputDir, "error.txt"), ex.ToString());
            }
            finally
            {
                window.Close();
            }
        };
    }

    private static async Task RunAsync(MainWindow window, PerfBenchmarkOptions options)
    {
        Directory.CreateDirectory(options.OutputDir);

        // Применяем флаги абляции перед входом в бой.
        SakuraArena.TrimTransparentMargins = options.TrimTransparent;
        SakuraArena.RuntimeMaxLayerWidth = options.MaxLayerWidth;
        ArenaLayer.SkipEmptyInvalidation = options.EnableSkipEmptyInvalidation;
        EffectsLayer.SkipEmptyInvalidation = options.EnableSkipEmptyInvalidation;
        BattleView.EnableInputCoalescing = false;
        BattleView.EnableResizeGuard = options.EnableOptE;

        if (options.RunAlphaScan)
        {
            await RunAlphaScanAsync(options.OutputDir);
        }

        // Фиксируем воспроизводимый размер окна для всех прогонов бенчмарка.
        window.WindowState = WindowState.Normal;
        window.Width = 1600;
        window.Height = 900;
        await PumpFramesAsync(window, 6);

        var rootGrid = window.Content as Grid;
        var probe = new RenderBackendProbe { MeasureGpuFlush = options.MeasureGpuFlush };
        if (rootGrid is not null)
        {
            Grid.SetRowSpan(probe, Math.Max(1, rootGrid.RowDefinitions.Count));
            Grid.SetColumnSpan(probe, Math.Max(1, rootGrid.ColumnDefinitions.Count));
            rootGrid.Children.Add(probe);
        }

        if (window.DataContext is not MainViewModel mainVm)
            throw new InvalidOperationException("MainViewModel not found.");

        await window.StartLocalAsync();
        await PumpFramesAsync(window, 8);

        var battleView = window.BattleScreen
            ?? throw new InvalidOperationException("BattleView not found.");
        var battleScene = battleView.FindControl<BattleSceneControl>("BattleScene")
            ?? throw new InvalidOperationException("BattleScene not found.");
        var battleVm = mainVm.Battle
            ?? throw new InvalidOperationException("BattleViewModel not found.");

        probe.RequestSample();
        await PumpFramesAsync(window, 4);
        var backendBefore = probe.LatestSnapshot;

        await RunWarmupAsync(window, battleScene, probe);
        var backendAfter = probe.LatestSnapshot;

        if (options.ScreenshotDir is not null)
        {
            await CaptureScreenshotsAsync(window, battleView, battleScene, battleVm, options.ScreenshotDir);
        }

        if (options.RunLayerProfile)
        {
            await RunLayerProfileAsync(window, battleView, battleScene, probe, options.OutputDir);
        }

        if (options.RunBench)
        {
            var results = new List<ScenarioRunResult>();
            var scenarios = new[]
            {
                "idle",
                "zoom",
                "pan",
                "pan_zoom",
                "max_zoom_pan",
                "resize",
                "deck_interact",
                "simulation"
            };

            for (var run = 1; run <= options.Runs; run++)
            {
                foreach (var scenario in scenarios)
                {
                    window.WindowState = WindowState.Normal;
                    window.Width = 1600;
                    window.Height = 900;
                    battleScene.ResetCamera();
                    battleVm.CancelCurrentSelection();
                    await PumpFramesAsync(window, 6);

                    var result = await RunScenarioAsync(window, battleView, battleScene, battleVm, probe, scenario, run, options.ScenarioSeconds);
                    results.Add(result);
                }
            }

#if DEBUG
            const string config = "Debug";
#else
            const string config = "Release";
#endif
            var report = new BenchmarkReport(
                options.Label,
                DateTime.UtcNow.ToString("O"),
                config,
                Environment.Version.ToString(),
                System.Runtime.InteropServices.RuntimeInformation.OSDescription,
                Environment.ProcessorCount.ToString(CultureInfo.InvariantCulture),
                window.Bounds.Width,
                window.Bounds.Height,
                window.RenderScaling,
                options.EnableCulling,
                options.EnableSkipEmptyInvalidation,
                options.EnableOptE,
                options.MeasureGpuFlush,
                backendBefore,
                backendAfter,
                results);

            var json = JsonSerializer.Serialize(report, new JsonSerializerOptions { WriteIndented = true });
            await File.WriteAllTextAsync(Path.Combine(options.OutputDir, "results.json"), json, Encoding.UTF8);
            await File.WriteAllTextAsync(Path.Combine(options.OutputDir, "summary.md"), FormatMarkdown(report), Encoding.UTF8);
        }

        if (options.RunSoak)
        {
            await RunSoakAsync(window, mainVm, probe, options);
        }
    }

    private static async Task RunAlphaScanAsync(string outDir)
    {
        var files = new[]
        {
            "01_sky.jpg",
            "02_fuji.png",
            "03_hills.png",
            "04_cliffs_temples.png",
            "05_lake.png",
            "06_foreground.png"
        };

        var rows = new List<AlphaScanRow>();
        foreach (var file in files)
        {
            using var stream = AssetLoader.Open(new Uri($"avares://KAGEYOMI/Assets/Arenas/Sakura/{file}"));
            using var ms = new MemoryStream();
            stream.CopyTo(ms);
            ms.Position = 0;
            using var bmp = SKBitmap.Decode(ms);
            var w = bmp.Width;
            var h = bmp.Height;
            var bpp = bmp.BytesPerPixel;
            var stride = bmp.RowBytes;
            var span = bmp.GetPixelSpan();
            int minX = w, minY = h, maxX = -1, maxY = -1;
            long trans = 0, opaque = 0;

            for (var y = 0; y < h; y++)
            {
                var row = y * stride;
                for (var x = 0; x < w; x++)
                {
                    var a = bpp == 4 ? span[row + x * 4 + 3] : (byte)255;
                    if (a == 0) trans++;
                    else
                    {
                        if (a == 255) opaque++;
                        if (x < minX) minX = x;
                        if (x > maxX) maxX = x;
                        if (y < minY) minY = y;
                        if (y > maxY) maxY = y;
                    }
                }
            }

            var total = (long)w * h;
            var cw = maxX >= minX ? maxX - minX + 1 : 0;
            var ch = maxY >= minY ? maxY - minY + 1 : 0;
            var save = 100.0 * (1.0 - (double)cw * ch / total);
            rows.Add(new AlphaScanRow(
                file, w, h, total * 4.0 / (1024 * 1024),
                100.0 * trans / total,
                100.0 * opaque / total,
                minX, minY, cw, ch, save));
        }

        await File.WriteAllTextAsync(
            Path.Combine(outDir, "alpha_scan.json"),
            JsonSerializer.Serialize(rows, new JsonSerializerOptions { WriteIndented = true }),
            Encoding.UTF8);

        var sb = new StringBuilder();
        sb.AppendLine("# Sakura Texture Transparency & Crop Bounds Scan");
        sb.AppendLine();
        sb.AppendLine("| File | Size | Uncomp MB | Trans % | Opaque % | Tight Crop (x,y w×h) | Area Saved % |");
        sb.AppendLine("|---|---|---:|---:|---:|---|---:|");
        foreach (var r in rows)
        {
            sb.AppendLine(CultureInfo.InvariantCulture,
                $"| {r.File} | {r.Width}×{r.Height} | {r.UncompressedMb:F2} | {r.TransparentPct:F1}% | {r.OpaquePct:F1}% | ({r.CropX},{r.CropY}) {r.CropW}×{r.CropH} | {r.CropSavePct:F1}% |");
        }
        await File.WriteAllTextAsync(Path.Combine(outDir, "alpha_scan.md"), sb.ToString(), Encoding.UTF8);
    }

    private static async Task RunLayerProfileAsync(
        MainWindow window,
        BattleView battleView,
        BattleSceneControl scene,
        RenderBackendProbe probe,
        string outDir)
    {
        var originalLayers = scene.EnvironmentLayers;
        var hudBar = battleView.FindControl<Grid>("HudBar");
        var decisionDeck = battleView.FindControl<Panel>("DecisionDeck");
        var deckBgBorder = decisionDeck?.Children.OfType<Border>().FirstOrDefault();
        var originalMask = deckBgBorder?.OpacityMask;
        var prevFlush = probe.MeasureGpuFlush;
        probe.MeasureGpuFlush = true;

        var rows = new List<LayerProfileRow>();

        async Task MeasureConfigAsync(string name, int layerCount, bool hudVisible, bool deckMaskVisible, bool cacheHud, bool cacheDeck)
        {
            scene.EnvironmentLayers = layerCount == 0 ? [] : originalLayers.Take(layerCount).ToArray();
            if (hudBar is not null)
            {
                hudBar.IsVisible = hudVisible;
                hudBar.CacheMode = cacheHud ? new BitmapCache() : null;
            }
            if (deckBgBorder is not null)
                deckBgBorder.OpacityMask = deckMaskVisible ? originalMask : null;
            if (decisionDeck is not null)
                decisionDeck.CacheMode = cacheDeck ? new BitmapCache() : null;

            scene.ResetCamera();
            await PumpFramesAsync(window, 6);

            var rafIntervals = new List<double>(256);
            var lastTs = 0L;
            probe.StartRecording();
            var sw = Stopwatch.StartNew();
            var step = 0;
            while (sw.Elapsed.TotalSeconds < 2.5)
            {
                await WaitNextFrameAsync(window);
                var now = Stopwatch.GetTimestamp();
                if (lastTs != 0)
                    rafIntervals.Add((now - lastTs) * 1000.0 / Stopwatch.Frequency);
                lastTs = now;
                scene.PanBy(Math.Cos(step * 0.14) * 28.0);
                probe.RequestSample();
                step++;
            }
            var (_, _, flushMs, snap) = probe.StopRecording();
            var rafStats = ComputeStats(rafIntervals.ToArray());
            var flushStats = ComputeStats(flushMs);
            rows.Add(new LayerProfileRow(
                name,
                rafStats.AvgFps,
                rafStats.OnePercentLowFps,
                rafStats.AvgMs,
                rafStats.P95Ms,
                flushStats.AvgMs,
                flushStats.P95Ms,
                (snap?.ResourceCacheBytes ?? 0) / (1024.0 * 1024.0),
                snap?.ResourceCacheCount ?? 0));
        }

        // Пошаговая стоимость слоёв (при видимом HUD).
        for (var n = 0; n <= originalLayers.Count; n++)
        {
            await MeasureConfigAsync($"layers_{n}_hud_on", n, hudVisible: true, deckMaskVisible: true, cacheHud: false, cacheDeck: false);
        }

        // Все 6 слоёв, HUD скрыт.
        await MeasureConfigAsync("layers_6_hud_off", originalLayers.Count, hudVisible: false, deckMaskVisible: true, cacheHud: false, cacheDeck: false);

        // Все 6 слоёв, OpacityMask панели выбора действий отключена.
        await MeasureConfigAsync("layers_6_no_deck_mask", originalLayers.Count, hudVisible: true, deckMaskVisible: false, cacheHud: false, cacheDeck: false);

        // Все 6 слоёв, BitmapCache на HUD и панели действий.
        await MeasureConfigAsync("layers_6_hud_cache", originalLayers.Count, hudVisible: true, deckMaskVisible: true, cacheHud: true, cacheDeck: false);
        await MeasureConfigAsync("layers_6_deck_cache", originalLayers.Count, hudVisible: true, deckMaskVisible: true, cacheHud: false, cacheDeck: true);
        await MeasureConfigAsync("layers_6_both_cache", originalLayers.Count, hudVisible: true, deckMaskVisible: true, cacheHud: true, cacheDeck: true);

        // Восстанавливаем исходное состояние.
        scene.EnvironmentLayers = originalLayers;
        if (hudBar is not null) { hudBar.IsVisible = true; hudBar.CacheMode = null; }
        if (deckBgBorder is not null) deckBgBorder.OpacityMask = originalMask;
        if (decisionDeck is not null) decisionDeck.CacheMode = null;
        probe.MeasureGpuFlush = prevFlush;

        await File.WriteAllTextAsync(
            Path.Combine(outDir, "layer_profile.json"),
            JsonSerializer.Serialize(rows, new JsonSerializerOptions { WriteIndented = true }),
            Encoding.UTF8);

        var sb = new StringBuilder();
        sb.AppendLine("# Per-Layer Parallax & Composition Profile (pan scenario, 256 MiB cache)");
        sb.AppendLine();
        sb.AppendLine("| Config | RAF FPS | 1% Low | Avg ms | P95 ms | GPU Flush Avg ms | GPU Flush P95 ms | GrCache MB | Resources |");
        sb.AppendLine("|---|---:|---:|---:|---:|---:|---:|---:|---:|");
        foreach (var r in rows)
        {
            sb.AppendLine(CultureInfo.InvariantCulture,
                $"| {r.Config} | {r.AvgFps:F1} | {r.OnePercentLowFps:F1} | {r.AvgFrameMs:F2} | {r.P95FrameMs:F2} | {r.AvgGpuFlushMs:F2} | {r.P95GpuFlushMs:F2} | {r.GrCacheMb:F1} | {r.GrCacheCount} |");
        }
        await File.WriteAllTextAsync(Path.Combine(outDir, "layer_profile.md"), sb.ToString(), Encoding.UTF8);
    }

    private static async Task RunWarmupAsync(MainWindow window, BattleSceneControl scene, RenderBackendProbe probe)
    {
        var sw = Stopwatch.StartNew();
        var step = 0;
        while (sw.Elapsed.TotalSeconds < 2.0)
        {
            var t = step * 0.12;
            scene.ZoomAt(Math.Sin(t) * 0.8, scene.Bounds.Width / 2);
            scene.PanBy(Math.Cos(t) * 18);
            probe.RequestSample();
            await WaitNextFrameAsync(window);
            step++;
        }
        scene.ResetCamera();
        await PumpFramesAsync(window, 4);
    }

    private static async Task<ScenarioRunResult> RunScenarioAsync(
        MainWindow window,
        BattleView battleView,
        BattleSceneControl scene,
        BattleViewModel battleVm,
        RenderBackendProbe probe,
        string scenario,
        int runIndex,
        double durationSeconds)
    {
        var process = Process.GetCurrentProcess();
        var allActions = battleVm.ActionGroups.SelectMany(g => g.Options).ToList();

        if (scenario == "max_zoom_pan")
        {
            for (var i = 0; i < 12; i++)
                scene.ZoomAt(1.0, scene.Bounds.Width / 2);
            await PumpFramesAsync(window, 4);
        }

        var rafIntervals = new List<double>(512);
        var uiDurations = new List<double>(512);
        var lastRafTs = 0L;
        var simDispatches = 0;

        var g0Start = GC.CollectionCount(0);
        var g1Start = GC.CollectionCount(1);
        var g2Start = GC.CollectionCount(2);
        var allocStart = GC.GetTotalAllocatedBytes(precise: false);
        var originalFrame = scene.Frame;

        probe.StartRecording();
        var sw = Stopwatch.StartNew();
        var tick = 0;
        var actionIdx = 0;

        while (sw.Elapsed.TotalSeconds < durationSeconds)
        {
            await WaitNextFrameAsync(window);
            var nowTs = Stopwatch.GetTimestamp();
            if (lastRafTs != 0)
            {
                var dtMs = (nowTs - lastRafTs) * 1000.0 / Stopwatch.Frequency;
                if (dtMs > 0 && dtMs < 5000)
                    rafIntervals.Add(dtMs);
            }
            lastRafTs = nowTs;

            var uiStart = Stopwatch.GetTimestamp();
            var elapsed = sw.Elapsed.TotalSeconds;
            var phase = elapsed * 2.0 * Math.PI / Math.Max(0.5, durationSeconds);

            switch (scenario)
            {
                case "idle":
                    break;
                case "zoom":
                    scene.ZoomAt(Math.Sin(phase * 2.0) * 0.45, scene.Bounds.Width * (0.5 + 0.15 * Math.Cos(phase)));
                    break;
                case "pan":
                    scene.PanBy(Math.Cos(phase * 2.0) * 28.0);
                    break;
                case "pan_zoom":
                    scene.PanBy(Math.Cos(phase * 2.0) * 22.0);
                    scene.ZoomAt(Math.Sin(phase * 3.0) * 0.35, scene.Bounds.Width * 0.5);
                    break;
                case "max_zoom_pan":
                    scene.PanBy(Math.Cos(phase * 2.0) * 32.0);
                    break;
                case "resize":
                    var targetW = 960 + (1600 - 960) * (0.5 + 0.5 * Math.Sin(phase * 2.0));
                    var targetH = 600 + (900 - 600) * (0.5 + 0.5 * Math.Sin(phase * 2.0));
                    window.Width = Math.Round(targetW);
                    window.Height = Math.Round(targetH);
                    break;
                case "deck_interact":
                    if (tick % 6 == 0 && allActions.Count > 0)
                    {
                        var act = allActions[actionIdx % allActions.Count];
                        actionIdx++;
                        battleVm.SelectActionCommand.Execute(act).SubscribeSafe(_ => { });
                    }
                    else if (tick % 6 == 2 && battleVm.ShowParameters && battleVm.MovementPositions.Count > 0)
                    {
                        battleVm.SelectedPosition = battleVm.MovementPositions[tick % battleVm.MovementPositions.Count];
                    }
                    else if (tick % 6 == 4 && battleVm.CanArmCancel)
                    {
                        battleVm.ArmCancel = !battleVm.ArmCancel;
                    }
                    break;
                case "simulation":
                    simDispatches++;
                    var walkPhase = tick * 0.25;
                    var p1x = -2.0 + Math.Sin(walkPhase * 0.3) * 2.5;
                    var p2x = 2.0 - Math.Sin(walkPhase * 0.3) * 2.5;
                    var showImpact = (tick % 20) < 6;
                    var impact = showImpact
                        ? new RenderImpact((p1x + p2x) / 2, 1.1, tick % RenderImpact.DurationFrames)
                        : (RenderImpact?)null;
                    var nextFrame = new RenderFrame(
                        FrameIndex: tick,
                        WorldLeft: originalFrame.WorldLeft,
                        WorldRight: originalFrame.WorldRight,
                        WorldFloorY: originalFrame.WorldFloorY,
                        ArenaHeight: originalFrame.ArenaHeight,
                        Player1: new RenderFighter(p1x, 0, 1, FighterPoseKind.Idle, FighterPoseKind.Move, (tick % 10) / 10.0, tick % 6, (tick % 12) / 12.0),
                        Player2: new RenderFighter(p2x, 0, -1, FighterPoseKind.Idle, FighterPoseKind.Attack, (tick % 10) / 10.0, tick % 6, (tick % 12) / 12.0),
                        Impact: impact);
                    scene.SetCurrentValue(BattleSceneControl.FrameProperty, nextFrame);
                    break;
            }

            probe.RequestSample();
            var uiEnd = Stopwatch.GetTimestamp();
            uiDurations.Add((uiEnd - uiStart) * 1000.0 / Stopwatch.Frequency);
            tick++;
        }

        sw.Stop();
        var actualSeconds = Math.Max(0.001, sw.Elapsed.TotalSeconds);
        await PumpFramesAsync(window, 2);
        var (renderIntervals, renderOpDurations, gpuFlushMs, snap) = probe.StopRecording();

        if (scenario == "simulation")
        {
            scene.SetCurrentValue(BattleSceneControl.FrameProperty, originalFrame);
        }

        var allocDelta = GC.GetTotalAllocatedBytes(precise: false) - allocStart;
        var g0Delta = GC.CollectionCount(0) - g0Start;
        var g1Delta = GC.CollectionCount(1) - g1Start;
        var g2Delta = GC.CollectionCount(2) - g2Start;
        process.Refresh();

        return new ScenarioRunResult(
            scenario,
            runIndex,
            actualSeconds,
            ComputeStats(rafIntervals.ToArray()),
            ComputeStats(renderIntervals),
            ComputeStats(uiDurations.ToArray()),
            ComputeStats(gpuFlushMs),
            renderOpDurations.Length > 0 ? renderOpDurations.Average() : 0,
            allocDelta / (1024.0 * 1024.0) / actualSeconds,
            g0Delta,
            g1Delta,
            g2Delta,
            process.WorkingSet64 / (1024.0 * 1024.0),
            process.PrivateMemorySize64 / (1024.0 * 1024.0),
            snap?.ResourceCacheBytes ?? 0,
            snap?.ResourceCacheCount ?? 0,
            snap?.ResourceCacheLimitBytes ?? 0,
            simDispatches / actualSeconds);
    }

    private static async Task RunSoakAsync(MainWindow window, MainViewModel mainVm, RenderBackendProbe probe, PerfBenchmarkOptions options)
    {
        var checkpoints = new List<SoakCheckpoint>();
        var process = Process.GetCurrentProcess();
        var sw = Stopwatch.StartNew();
        var totalSeconds = options.SoakMinutes > 0 ? options.SoakMinutes * 60.0 : 0;

        SoakCheckpoint Take(string label, double fps = 0, double p95 = 0, double flushAvg = 0)
        {
            GC.Collect();
            GC.WaitForPendingFinalizers();
            GC.Collect();
            process.Refresh();
            var snap = probe.LatestSnapshot;
            return new SoakCheckpoint(
                label,
                sw.Elapsed.TotalSeconds,
                process.WorkingSet64 / (1024.0 * 1024.0),
                process.PrivateMemorySize64 / (1024.0 * 1024.0),
                GC.GetTotalMemory(forceFullCollection: false) / (1024.0 * 1024.0),
                snap?.ResourceCacheBytes ?? 0,
                snap?.ResourceCacheCount ?? 0,
                snap?.ResourceCacheLimitBytes ?? 0,
                fps,
                p95,
                flushAvg);
        }

        probe.RequestSample();
        await PumpFramesAsync(window, 4);
        checkpoints.Add(Take("baseline_in_battle"));

        if (totalSeconds > 0)
        {
            var nextReportAt = 60.0;
            var cycle = 0;
            while (sw.Elapsed.TotalSeconds < totalSeconds)
            {
                cycle++;
                mainVm.ReturnToMenu();
                await PumpFramesAsync(window, 4);
                await window.StartLocalAsync();
                await PumpFramesAsync(window, 4);

                var bv = window.BattleScreen;
                var sc = bv?.FindControl<BattleSceneControl>("BattleScene");
                if (sc is null)
                    throw new InvalidOperationException("Battle scene not found during soak cycle.");

                // Панорамирование/масштабирование, изменение размера окна и серия шагов симуляции.
                var intervals = new List<double>(256);
                var lastTs = 0L;
                var origFrame = sc.Frame;
                probe.StartRecording();
                for (var s = 0; s < 180; s++)
                {
                    await WaitNextFrameAsync(window);
                    var now = Stopwatch.GetTimestamp();
                    if (lastTs != 0) intervals.Add((now - lastTs) * 1000.0 / Stopwatch.Frequency);
                    lastTs = now;

                    sc.ZoomAt(Math.Sin(s * 0.12) * 0.4, sc.Bounds.Width / 2);
                    sc.PanBy(Math.Cos(s * 0.12) * 24);
                    if (s % 60 == 0)
                    {
                        window.Width = (cycle % 2 == 0) ? 1280 : 1600;
                        window.Height = (cycle % 2 == 0) ? 720 : 900;
                    }
                    if (s % 2 == 0)
                    {
                        var impact = (s % 24 < 6) ? new RenderImpact(0, 1.1, s % RenderImpact.DurationFrames) : (RenderImpact?)null;
                        sc.SetCurrentValue(BattleSceneControl.FrameProperty, origFrame with
                        {
                            FrameIndex = s,
                            Player1 = origFrame.Player1 with { X = -2 + Math.Sin(s * 0.08) },
                            Impact = impact
                        });
                    }
                    probe.RequestSample();
                }
                var (_, _, flushMs, _) = probe.StopRecording();
                sc.SetCurrentValue(BattleSceneControl.FrameProperty, origFrame);
                window.Width = 1600;
                window.Height = 900;

                if (sw.Elapsed.TotalSeconds >= nextReportAt || sw.Elapsed.TotalSeconds >= totalSeconds)
                {
                    var st = ComputeStats(intervals.ToArray());
                    var fl = ComputeStats(flushMs);
                    var minute = (int)Math.Round(sw.Elapsed.TotalSeconds / 60.0);
                    checkpoints.Add(Take($"min_{minute}_cycle_{cycle}", st.AvgFps, st.P95Ms, fl.AvgMs));
                    nextReportAt += 60.0;
                }
            }
        }
        else
        {
            for (var i = 1; i <= options.SoakCycles; i++)
            {
                mainVm.ReturnToMenu();
                await PumpFramesAsync(window, 4);
                await window.StartLocalAsync();
                await PumpFramesAsync(window, 4);

                var bv = window.BattleScreen;
                var sc = bv?.FindControl<BattleSceneControl>("BattleScene");
                if (sc is null)
                    throw new InvalidOperationException("Battle scene not found during soak cycle.");

                for (var s = 0; s < 10; s++)
                {
                    sc.ZoomAt(s < 5 ? 0.4 : -0.4, sc.Bounds.Width / 2);
                    sc.PanBy(s < 5 ? 25 : -25);
                    probe.RequestSample();
                    await WaitNextFrameAsync(window);
                }

                if (i % 5 == 0 || i == 1)
                    checkpoints.Add(Take($"cycle_{i}"));
            }

            var soakStart = sw.Elapsed.TotalSeconds;
            var bv2 = window.BattleScreen;
            var sc2 = bv2?.FindControl<BattleSceneControl>("BattleScene");
            if (sc2 is null)
                throw new InvalidOperationException("Battle scene not found for sustained soak.");

            var k = 0;
            while (sw.Elapsed.TotalSeconds - soakStart < 15.0)
            {
                sc2.ZoomAt(Math.Sin(k * 0.1) * 0.35, sc2.Bounds.Width / 2);
                sc2.PanBy(Math.Cos(k * 0.1) * 20);
                probe.RequestSample();
                await WaitNextFrameAsync(window);
                k++;
            }

            probe.RequestSample();
            await PumpFramesAsync(window, 4);
            checkpoints.Add(Take("after_15s_sustained"));
        }

        var json = JsonSerializer.Serialize(checkpoints, new JsonSerializerOptions { WriteIndented = true });
        await File.WriteAllTextAsync(Path.Combine(options.OutputDir, "soak.json"), json, Encoding.UTF8);

        var sb = new StringBuilder();
        sb.AppendLine("# KAGEYOMI Soak & Leak Test");
        sb.AppendLine();
        sb.AppendLine("| Checkpoint | Elapsed (s) | WorkingSet (MB) | Private (MB) | GC Heap (MB) | Skia GPU Cache (MB) | Cache Count | Recent FPS | P95 ms | GPU Flush ms |");
        sb.AppendLine("|---|---:|---:|---:|---:|---:|---:|---:|---:|---:|");
        foreach (var cp in checkpoints)
        {
            sb.AppendLine(CultureInfo.InvariantCulture,
                $"| {cp.Label} | {cp.ElapsedSeconds:F1} | {cp.WorkingSetMb:F1} | {cp.PrivateMemoryMb:F1} | {cp.GcHeapAfterCollectMb:F2} | {cp.GrCacheUsedBytes / (1024.0 * 1024.0):F2} | {cp.GrCacheCount} | {cp.RecentPanFps:F1} | {cp.RecentPanP95Ms:F2} | {cp.RecentGpuFlushAvgMs:F2} |");
        }
        await File.WriteAllTextAsync(Path.Combine(options.OutputDir, "soak.md"), sb.ToString(), Encoding.UTF8);
    }

    private static async Task CaptureScreenshotsAsync(
        MainWindow window,
        BattleView battleView,
        BattleSceneControl scene,
        BattleViewModel battleVm,
        string dir)
    {
        Directory.CreateDirectory(dir);
        window.WindowState = WindowState.Normal;
        window.Width = 1600;
        window.Height = 900;
        scene.ResetCamera();
        battleVm.CancelCurrentSelection();
        await PumpFramesAsync(window, 6);
        SaveShot(window, Path.Combine(dir, "01_overview.png"));

        for (var i = 0; i < 12; i++)
            scene.ZoomAt(1.0, scene.Bounds.Width / 2);
        await PumpFramesAsync(window, 5);
        SaveShot(window, Path.Combine(dir, "02_max_zoom.png"));

        for (var i = 0; i < 30; i++)
            scene.PanBy(40);
        await PumpFramesAsync(window, 5);
        SaveShot(window, Path.Combine(dir, "03_pan_left.png"));

        for (var i = 0; i < 60; i++)
            scene.PanBy(-40);
        await PumpFramesAsync(window, 5);
        SaveShot(window, Path.Combine(dir, "04_pan_right.png"));

        scene.ResetCamera();
        var firstAction = battleVm.ActionGroups.SelectMany(g => g.Options).FirstOrDefault();
        if (firstAction is not null)
            battleVm.SelectActionCommand.Execute(firstAction).SubscribeSafe(_ => { });
        await PumpFramesAsync(window, 5);
        SaveShot(window, Path.Combine(dir, "05_action_selected.png"));

        battleVm.CancelCurrentSelection();
        window.Width = 800;
        window.Height = 600;
        await PumpFramesAsync(window, 6);
        SaveShot(window, Path.Combine(dir, "06_minimal_800x600.png"));

        window.Width = 1920;
        window.Height = 1080;
        scene.ResetCamera();
        await PumpFramesAsync(window, 6);
        SaveShot(window, Path.Combine(dir, "07_wide_1920x1080.png"));

        for (var i = 0; i < 12; i++)
            scene.ZoomAt(1.0, scene.Bounds.Width / 2);
        await PumpFramesAsync(window, 5);
        SaveShot(window, Path.Combine(dir, "08_max_zoom_1920x1080.png"));

        window.Width = 1600;
        window.Height = 900;
        scene.ResetCamera();
        await PumpFramesAsync(window, 4);
    }

    private static void SaveShot(Control control, string path)
    {
        var topLevel = TopLevel.GetTopLevel(control);
        var scale = topLevel?.RenderScaling ?? 1.0;
        var w = Math.Max(1, (int)Math.Ceiling(control.Bounds.Width * scale));
        var h = Math.Max(1, (int)Math.Ceiling(control.Bounds.Height * scale));
        var dpi = new Vector(96 * scale, 96 * scale);
        using var rtb = new RenderTargetBitmap(new PixelSize(w, h), dpi);
        rtb.Render(control);
        rtb.Save(path, new PngBitmapEncoderOptions());
    }

    private static TimingStats ComputeStats(double[] values)
    {
        if (values.Length == 0)
            return new TimingStats(0, 0, 0, 0, 0, 0, 0, 0);

        Array.Sort(values);
        var avg = values.Average();
        var p95 = Percentile(values, 0.95);
        var p99 = Percentile(values, 0.99);
        var max = values[^1];
        var min = values[0];

        var slowCount = Math.Max(1, (int)Math.Ceiling(values.Length * 0.01));
        var slowAvg = values.Skip(values.Length - slowCount).Average();
        var onePctLow = slowAvg > 0 ? 1000.0 / slowAvg : 0;
        var avgFps = avg > 0 ? 1000.0 / avg : 0;

        return new TimingStats(values.Length, avgFps, onePctLow, avg, p95, p99, max, min);
    }

    private static double Percentile(double[] sorted, double p)
    {
        if (sorted.Length == 1) return sorted[0];
        var idx = p * (sorted.Length - 1);
        var lo = (int)Math.Floor(idx);
        var hi = (int)Math.Ceiling(idx);
        return sorted[lo] + (sorted[hi] - sorted[lo]) * (idx - lo);
    }

    private static Task WaitNextFrameAsync(TopLevel topLevel)
    {
        var tcs = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        topLevel.RequestAnimationFrame(_ => tcs.TrySetResult());
        return tcs.Task;
    }

    private static async Task PumpFramesAsync(TopLevel topLevel, int count)
    {
        for (var i = 0; i < count; i++)
            await WaitNextFrameAsync(topLevel);
    }

    private static string FormatMarkdown(BenchmarkReport report)
    {
        var sb = new StringBuilder();
        sb.AppendLine(CultureInfo.InvariantCulture, $"# KAGEYOMI Performance Benchmark Report ({report.Label})");
        sb.AppendLine();
        sb.AppendLine(CultureInfo.InvariantCulture, $"- **Timestamp:** {report.TimestampUtc}");
        sb.AppendLine(CultureInfo.InvariantCulture, $"- **Build:** {report.BuildConfiguration} (.NET {report.DotNetVersion})");
        sb.AppendLine(CultureInfo.InvariantCulture, $"- **Flags:** TrimTransparent={report.EnableCulling}, SkipInv={report.EnableSkipEmptyInvalidation}, ResizeGuard={report.EnableOptE}, GpuFlush={report.MeasureGpuFlush}");
        sb.AppendLine(CultureInfo.InvariantCulture, $"- **Window:** {report.WindowLogicalWidth:F0}×{report.WindowLogicalHeight:F0} @ {report.RenderScaling:F2}x DPI");
        if (report.BackendAfterWarmup is { } b)
        {
            sb.AppendLine(CultureInfo.InvariantCulture, $"- **Hardware Accelerated:** {b.IsHardwareAccelerated} ({b.BackendName})");
            sb.AppendLine(CultureInfo.InvariantCulture, $"- **Skia GPU Cache Limit:** {b.ResourceCacheLimitBytes / (1024.0 * 1024.0):F2} MB");
            sb.AppendLine(CultureInfo.InvariantCulture, $"- **Skia GPU Cache After Warmup:** {b.ResourceCacheBytes / (1024.0 * 1024.0):F2} MB ({b.ResourceCacheCount} resources)");
        }
        sb.AppendLine();
        sb.AppendLine("| Scenario | RAF FPS | 1% Low | Avg ms | P95 ms | P99 ms | Max ms | RT FPS | GPU Flush ms | Alloc MB/s | WS MB | GrCache MB |");
        sb.AppendLine("|---|---:|---:|---:|---:|---:|---:|---:|---:|---:|---:|---:|");

        foreach (var group in report.Runs.GroupBy(r => r.Scenario))
        {
            var rafFps = group.Average(r => r.Raf.AvgFps);
            var low1 = group.Average(r => r.Raf.OnePercentLowFps);
            var avgMs = group.Average(r => r.Raf.AvgMs);
            var p95 = group.Average(r => r.Raf.P95Ms);
            var p99 = group.Average(r => r.Raf.P99Ms);
            var max = group.Max(r => r.Raf.MaxMs);
            var rtFps = group.Average(r => r.RenderThread.AvgFps);
            var flushMs = group.Average(r => r.GpuFlush.AvgMs);
            var alloc = group.Average(r => r.AllocatedMbPerSec);
            var ws = group.Average(r => r.WorkingSetMb);
            var gr = group.Average(r => r.GrCacheUsedBytes) / (1024.0 * 1024.0);

            sb.AppendLine(CultureInfo.InvariantCulture,
                $"| {group.Key} | {rafFps:F1} | {low1:F1} | {avgMs:F2} | {p95:F2} | {p99:F2} | {max:F2} | {rtFps:F1} | {flushMs:F2} | {alloc:F2} | {ws:F0} | {gr:F1} |");
        }

        return sb.ToString();
    }
}
