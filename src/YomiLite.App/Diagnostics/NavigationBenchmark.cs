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
using YomiLite.App.ViewModels;
using YomiLite.App.Views;
using YomiLite.App.Views.MainMenu;
using YomiLite.Rendering.Controls;

namespace YomiLite.App.Diagnostics;

internal static partial class BattlePerformanceBenchmark
{
    // --perf-navigation --perf-soak-cycles 30 --perf-out <каталог>
    // Обычные настройки сцен и естественный GC. FPS по перерисовкам в центре окна.
    private static async Task RunNavigationAsync(MainWindow window, PerfBenchmarkOptions options)
    {
        Directory.CreateDirectory(options.OutputDir);
        using var log = new StreamWriter(Path.Combine(options.OutputDir, "navigation.jsonl")) { AutoFlush = true };
        using var process = Process.GetCurrentProcess();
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
            var timer = Stopwatch.StartNew();
            probe.StartRecording();
            if (interact)
            {
                var scene = window.BattleScreen?.FindControl<BattleSceneControl>("BattleScene")
                    ?? throw new InvalidOperationException("Battle scene not found.");
                var vm = model.Battle!;
                var actions = vm.ActionGroups.SelectMany(g => g.Options).Where(a => a.IsAvailable).ToArray();
                var i = 0;
                while (timer.ElapsedMilliseconds < ms)
                {
                    await WaitNextFrameAsync(window).WaitAsync(TimeSpan.FromSeconds(5));
                    if (i % 90 == 0)
                        ((ICommand)vm.SelectActionCommand).Execute(actions[i / 90 % actions.Length]);
                    scene.ZoomAt(i++ % 80 < 40 ? 0.1 : -0.1, scene.Bounds.Width / 2);
                }
            }
            else
            {
                await Task.Delay(ms);
            }

            var (intervals, ops, _, backend) = probe.StopRecording();
            timer.Stop();
            process.Refresh();
            var seconds = timer.Elapsed.TotalSeconds;
            log.WriteLine(JsonSerializer.Serialize(new
            {
                name, seconds, width = window.Bounds.Width, height = window.Bounds.Height, window.RenderScaling,
                menuTicks = ticks - t,
                menuDraws = Volatile.Read(ref draws) - d, frames = ops.Length, fps = ops.Length / seconds,
                timing = ComputeStats(intervals), slow = intervals.Count(v => v > 33.333333),
                cpu = (process.TotalProcessorTime - cpu).TotalSeconds * 100 / seconds / Environment.ProcessorCount,
                collections = Counts().Zip(gc, (a, b) => a - b).ToArray(),
                process.PrivateMemorySize64, process.WorkingSet64, managed = GC.GetTotalMemory(false),
                retiredAlive = retired.Count(w => w.IsAlive), backend
            }));
        }

        async Task Switch(bool battle, int cycle)
        {
            var start = Stopwatch.GetTimestamp();
            if (battle) await window.StartLocalAsync();
            else
            {
                retired.Add(new WeakReference(model.Battle!));
                model.ReturnToMenu();
            }
            // Время до новой операции датчика после навигации. Вывод на дисплей не измеряется.
            var end = await probe.SampleNextDrawAsync().WaitAsync(TimeSpan.FromSeconds(10));
            if ((window.BattleScreen?.IsEffectivelyVisible == true) != battle || menu.IsEffectivelyVisible == battle)
                throw new InvalidOperationException("Unexpected scene visibility");
            log.WriteLine(JsonSerializer.Serialize(new { cycle, battle, ms = Stopwatch.GetElapsedTime(start, end).TotalMilliseconds }));
        }

        menu.AnimationTicked += Tick;
        menu.FrameRendered += Draw;
        try
        {
            window.WindowState = WindowState.Normal;
            window.Width = 1280;
            window.Height = 720;
            await probe.SampleNextDrawAsync().WaitAsync(TimeSpan.FromSeconds(15));
            log.WriteLine(JsonSerializer.Serialize(new { startupMs = (DateTime.Now - process.StartTime).TotalMilliseconds }));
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
        }
        finally
        {
            menu.AnimationTicked -= Tick;
            menu.FrameRendered -= Draw;
        }

        static int[] Counts() => [GC.CollectionCount(0), GC.CollectionCount(1), GC.CollectionCount(2)];
    }
}
