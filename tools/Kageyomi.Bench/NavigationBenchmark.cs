using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Input;
using Avalonia.Controls;
using Avalonia.VisualTree;
using Kageyomi.App.ViewModels;
using Kageyomi.App.Views;
using Kageyomi.App.Views.MainMenu;
using Kageyomi.Rendering.Controls;

using Kageyomi.Bench;

namespace Kageyomi.App.Diagnostics;

internal static partial class BattlePerformanceBenchmark
{
    // --perf-navigation --perf-soak-cycles 30 --perf-out <каталог>
    // Обычные настройки сцен и естественный GC (без принудительной сборки Gen2).
    // FPS по перерисовкам в центре окна. Пиковая память — фоновый сэмплер 100 мс.
    private static async Task RunNavigationAsync(MainWindow window, PerfBenchmarkOptions options)
    {
        Directory.CreateDirectory(options.OutputDir);
        // Флаги профиля ресурсов должны применяться до первой (ленивой) загрузки арены.
        SakuraArena.TrimTransparentMargins = options.TrimTransparent;
        SakuraArena.RuntimeMaxLayerWidth = options.MaxLayerWidth;
        using var log = new StreamWriter(Path.Combine(options.OutputDir, "navigation.jsonl")) { AutoFlush = true };
        using var process = Process.GetCurrentProcess();
        using var peaks = new PeakMemorySampler();
        var model = (MainViewModel)window.DataContext!;
        var menu = window.GetVisualDescendants().OfType<MainMenuSceneControl>().Single();
        var probe = new RenderBackendProbe
        {
            HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Center,
            VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center
        };
        ((Grid)window.Content!).Children.Add(probe);
        var retired = new List<WeakReference>();
        int ticks = 0, draws = 0;
        void Tick(double _) => ticks++;
        void Draw(double _) => Interlocked.Increment(ref draws);

        async Task Measure(string name, int ms, bool interact = false)
        {
            var t = ticks;
            var d = Volatile.Read(ref draws);
            process.Refresh();
            var cpu = process.TotalProcessorTime;
            var gc = Counts();
            var alloc = GC.GetTotalAllocatedBytes(precise: false);
            peaks.Reset();
            var timer = Stopwatch.StartNew();
            probe.StartRecording();
            var rafCount = 0;
            if (interact)
            {
                var scene = window.BattleScreen?.FindControl<BattleSceneControl>("BattleScene")
                    ?? throw new InvalidOperationException("Battle scene not found.");
                var vm = model.Battle!;
                var actions = vm.ActionGroups.SelectMany(g => g.Options).Where(a => a.IsAvailable).ToArray();
                while (timer.ElapsedMilliseconds < ms)
                {
                    await WaitNextFrameAsync(window).WaitAsync(TimeSpan.FromSeconds(5));
                    var i = rafCount++;
                    if (i % 90 == 0)
                        ((ICommand)vm.SelectActionCommand).Execute(actions[i / 90 % actions.Length]);
                    scene.ZoomAt(i % 80 < 40 ? 0.1 : -0.1, scene.Bounds.Width / 2);
                }
            }
            else
            {
                await Task.Delay(ms);
            }

            var (intervals, ops, _, backend) = probe.StopRecording();
            timer.Stop();
            process.Refresh();
            var (peakPrivate, peakWorkingSet) = peaks.TakePeak();
            var seconds = timer.Elapsed.TotalSeconds;
            var allocatedBytes = GC.GetTotalAllocatedBytes(precise: false) - alloc;
            var timing = ComputeStats(intervals); // Сортирует интервалы для расчёта процентилей.
            log.WriteLine(JsonSerializer.Serialize(new
            {
                name, seconds, width = window.Bounds.Width, height = window.Bounds.Height, window.RenderScaling,
                interactionRafCount = interact ? (int?)rafCount : null,
                window.IsActive, windowState = window.WindowState.ToString(),
                menuTicks = ticks - t,
                menuDraws = Volatile.Read(ref draws) - d, frames = ops.Length, fps = ops.Length / seconds,
                timing, p50 = intervals.Length > 0 ? Percentile(intervals, 0.50) : 0,
                slow = intervals.Count(v => v > 33.333333),
                cpu = (process.TotalProcessorTime - cpu).TotalSeconds * 100 / seconds / Environment.ProcessorCount,
                collections = Counts().Zip(gc, (a, b) => a - b).ToArray(),
                allocatedBytes,
                allocPerFrame = ops.Length > 0 ? allocatedBytes / (double)ops.Length : 0,
                process.PrivateMemorySize64, process.WorkingSet64, peakPrivate, peakWorkingSet,
                managed = GC.GetTotalMemory(false),
                retiredAlive = retired.Count(w => w.IsAlive),
                retiredTotal = retired.Count,
                backend
            }));
        }

        async Task Switch(bool battle, int cycle)
        {
            peaks.Reset();
            var start = Stopwatch.GetTimestamp();
            var alloc0 = GC.GetTotalAllocatedBytes(precise: false);
            double? arenaReadyMs = null;
            if (battle)
            {
                await window.StartLocalAsync().WaitAsync(TimeSpan.FromSeconds(15));
                if (!model.HasBattle || !SakuraArena.IsPrepared)
                    throw new InvalidOperationException("Battle preparation failed.");
                arenaReadyMs = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
            }
            else
            {
                retired.Add(new WeakReference(model.Battle!));
                model.ReturnToMenu();
            }
            // Время до новой операции датчика после навигации. Вывод на дисплей не измеряется.
            var initialTicks = ticks;
            var initialDraws = Volatile.Read(ref draws);
            long end;
            try
            {
                end = await probe.SampleNextDrawAsync().WaitAsync(TimeSpan.FromSeconds(10));
            }
            catch (TimeoutException error)
            {
                throw new TimeoutException(
                    $"No draw after navigation (battle={battle}, cycle={cycle}, state={window.WindowState}, " +
                    $"active={window.IsActive}, menuVisible={menu.IsEffectivelyVisible}, " +
                    $"loops={menu.ActiveAnimationLoopCount}, menuTicks={ticks - initialTicks}, " +
                    $"menuDraws={Volatile.Read(ref draws) - initialDraws}).", error);
            }
            var drawMs = Stopwatch.GetElapsedTime(start, end).TotalMilliseconds;

            // Даём кадру отрисоваться и фиксируем установившуюся память уже после загрузки арены.
            await Task.Delay(300);
            process.Refresh();
            var (peakPrivate, peakWorkingSet) = peaks.TakePeak();
            var backend = probe.LatestSnapshot;
            var battleVisible = window.BattleScreen?.IsEffectivelyVisible == true;
            if (battleVisible != battle || menu.IsEffectivelyVisible == battle)
                throw new InvalidOperationException("Unexpected scene visibility");
            log.WriteLine(JsonSerializer.Serialize(new
            {
                cycle, battle, ms = drawMs, peakPrivate, peakWorkingSet,
                arenaReadyMs,
                settledPrivate = process.PrivateMemorySize64,
                settledWorkingSet = process.WorkingSet64,
                managed = GC.GetTotalMemory(false),
                allocatedBytes = GC.GetTotalAllocatedBytes(precise: false) - alloc0,
                gpuCacheBytes = backend?.ResourceCacheBytes,
                gpuCacheMb = backend is null ? 0 : backend.ResourceCacheBytes / (1024.0 * 1024.0),
                backend = backend?.BackendName
            }));
        }

        menu.AnimationTicked += Tick;
        menu.FrameRendered += Draw;
        try
        {
            window.WindowState = WindowState.Normal;
            window.Width = 1280;
            window.Height = 720;
            await probe.SampleNextDrawAsync().WaitAsync(TimeSpan.FromSeconds(15));
            process.Refresh();
            log.WriteLine(JsonSerializer.Serialize(new
            {
                coldStart = true,
                startupMs = (DateTime.Now - process.StartTime).TotalMilliseconds,
                privateBytes = process.PrivateMemorySize64,
                workingSet = process.WorkingSet64,
                managed = GC.GetTotalMemory(false)
            }));
            await Measure("warmup", 5000);
            await Measure("menu", 60000);
            await Switch(true, 0);
            await Measure("idle", 5000);
            await Measure("battle", 60000, true);
            await Switch(false, 0);
            await Measure("return", 2000);
            for (int i = 1; i <= options.SoakCycles; i++)
            {
                await Switch(true, i);
                await Measure($"fight{i}", 500, true);
                await Switch(false, i);
                await Measure($"menu{i}", 1000);
            }
            process.Refresh();
            log.WriteLine(JsonSerializer.Serialize(new
            {
                final = true,
                privateBytes = process.PrivateMemorySize64,
                workingSet = process.WorkingSet64,
                managed = GC.GetTotalMemory(false),
                retiredAlive = retired.Count(w => w.IsAlive),
                retiredTotal = retired.Count
            }));
        }
        finally
        {
            menu.AnimationTicked -= Tick;
            menu.FrameRendered -= Draw;
        }

        static int[] Counts() => [GC.CollectionCount(0), GC.CollectionCount(1), GC.CollectionCount(2)];
    }

    /// <summary>
    /// Фоновый сэмплер пикового Private Bytes / Working Set. Нужен потому, что у Process
    /// нет публичного счётчика пикового Private Bytes, а разовые замеры пропускают пики загрузки.
    /// </summary>
    private sealed class PeakMemorySampler : IDisposable
    {
        private readonly Lock _sync = new();
        private readonly CancellationTokenSource _cts = new();
        private readonly Task _task;
        private long _private;
        private long _workingSet;

        public PeakMemorySampler()
        {
            _task = Task.Run(async () =>
            {
                using var process = Process.GetCurrentProcess();
                while (!_cts.IsCancellationRequested)
                {
                    try
                    {
                        lock (_sync)
                        {
                            process.Refresh();
                            var privateBytes = process.PrivateMemorySize64;
                            var workingSet = process.WorkingSet64;
                            if (privateBytes > _private) _private = privateBytes;
                            if (workingSet > _workingSet) _workingSet = workingSet;
                        }
                    }
                    catch (InvalidOperationException)
                    {
                        break;
                    }

                    try
                    {
                        await Task.Delay(100, _cts.Token);
                    }
                    catch (OperationCanceledException)
                    {
                        break;
                    }
                }
            });
        }

        public void Reset()
        {
            lock (_sync)
            {
                _private = 0;
                _workingSet = 0;
            }
        }

        public (long PrivateBytes, long WorkingSet) TakePeak()
        {
            lock (_sync)
            {
                var result = (_private, _workingSet);
                _private = 0;
                _workingSet = 0;
                return result;
            }
        }

        public void Dispose()
        {
            _cts.Cancel();
            try
            {
                _task.Wait(TimeSpan.FromSeconds(1));
            }
            catch (AggregateException)
            {
            }

            _cts.Dispose();
        }
    }
}
