using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Kageyomi.App.Models;
using Kageyomi.App.ViewModels;
using Kageyomi.App.Views;
using Kageyomi.App.Views.Ui;
using SkiaSharp;

namespace Kageyomi.App.Diagnostics;

/// <summary>
/// Диагностика производительности и реальная запись окна для Issue #43.
/// Проход 1 измеряет реальные кадры RequestAnimationFrame без захвата экрана.
/// Проход 2 записывает реальное окно приложения в фоновом потоке (Win32 BitBlt) на ~30 FPS,
/// не блокируя UI-поток во время анимаций.
/// Запуск: KAGEYOMI.exe --capture-ui-animations &lt;каталог&gt;.
/// </summary>
internal static class UiAnimationsCapture
{
    public static string? OutputDirectory { get; private set; }
    public static bool IsActive => !string.IsNullOrWhiteSpace(OutputDirectory);

    public static void ParseArgs(string[] args)
    {
        for (var i = 0; i < args.Length - 1; i++)
        {
            if (string.Equals(args[i], "--capture-ui-animations", StringComparison.OrdinalIgnoreCase))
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
                File.WriteAllText(
                    Path.Combine(OutputDirectory!, "animations_report.txt"),
                    "Status=ERROR\n" + error,
                    Encoding.UTF8);
            }
            finally
            {
                UiMotion.PerfSampleRecorded = null;
                window.Close();
            }
        };
    }

    private static async Task RunAsync(MainWindow window, MainViewModel model, string dir)
    {
        Directory.CreateDirectory(dir);
        window.WindowState = WindowState.Normal;
        window.Width = 1280;
        window.Height = 720;
        window.Activate();
        await Task.Delay(350);
        await WaitFrames(5);

        void Click(string name)
        {
            var button = window.GetVisualDescendants().OfType<Button>()
                .FirstOrDefault(b => b.Name == name)
                ?? throw new InvalidOperationException($"Button '{name}' not found.");
            if (!button.IsEffectivelyEnabled)
                throw new InvalidOperationException($"Button '{name}' is disabled.");
            button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        }

        void ClickAutomation(string name)
        {
            var button = window.GetVisualDescendants().OfType<Button>()
                .FirstOrDefault(b => AutomationProperties.GetName(b) == name)
                ?? throw new InvalidOperationException($"Button with automation name '{name}' not found.");
            if (!button.IsEffectivelyEnabled)
                throw new InvalidOperationException($"Button '{name}' is disabled.");
            button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        }

        var overlay = window.FindControl<ScreenTransitionOverlay>("ScreenTransition")
            ?? throw new InvalidOperationException("ScreenTransitionOverlay not found.");

        // ------------------------------------------------------------
        // ПРОХОД 1: Профилирование реального времени (без записи экрана)
        // ------------------------------------------------------------
        var perfLines = new StringBuilder();
        var perfSamples = new List<AnimationPerfSample>();
        UiMotion.PerfSampleRecorded = sample => perfSamples.Add(sample);

        // Базовый замер главного меню (idle)
        var idleDeltas = new List<double>(120);
        void RecordIdleTick(double dtMs) => idleDeltas.Add(dtMs);
        window.MainMenu.SceneControl.AnimationTicked += RecordIdleTick;
        await Task.Delay(1200);
        window.MainMenu.SceneControl.AnimationTicked -= RecordIdleTick;
        perfLines.AppendLine(FormatIdleLine("Idle:MainMenu", idleDeltas));

        // Холодный и тёплый переход MainMenu -> LocalSetup -> MainMenu
        Click("LocalMatch");
        await Task.Delay(480);
        model.NavigateToMainMenu();
        await Task.Delay(480);
        Click("LocalMatch");
        await Task.Delay(480);
        model.NavigateToMainMenu();
        await Task.Delay(480);

        // Settings open -> close -> reopen -> close
        Click("SettingsButton");
        await Task.Delay(420);
        Click("BackFromSettings");
        await Task.Delay(360);
        Click("SettingsButton");
        await Task.Delay(420);
        Click("BackFromSettings");
        await Task.Delay(360);

        // Battle preparation + InkCurtain
        Click("LocalMatch");
        await Task.Delay(450);
        await window.StartLocalAsync(new MatchConfiguration(MatchMode.Local, "Акира", "Кэнзи"));
        await Task.Delay(520);

        // Pause open -> Confirm open -> Confirm close -> Pause close
        ClickAutomation("Пауза");
        await Task.Delay(420);
        Click("PauseMenuButton");
        await Task.Delay(420);
        Click("CancelNavigation");
        await Task.Delay(420);
        Click("ContinueBattle");
        await Task.Delay(380);

        // Возврат в меню
        ClickAutomation("Пауза");
        await Task.Delay(380);
        Click("PauseMenuButton");
        await Task.Delay(320);
        Click("AcceptNavigation");
        await Task.Delay(500);

        // Быстрое переключение экранов (стресс)
        for (var i = 0; i < 4; i++)
        {
            model.OpenMatchSetup(training: false);
            await Task.Delay(80);
            model.NavigateToMainMenu();
            await Task.Delay(80);
            model.OpenLanHost();
            await Task.Delay(80);
            model.NavigateToMainMenu();
            await Task.Delay(80);
        }
        await Task.Delay(500);

        UiMotion.PerfSampleRecorded = null;
        foreach (var s in perfSamples)
        {
            perfLines.AppendLine(
                $"{s.Label,-26} frames={s.FrameCount,3} dur={s.DurationMs,6:F1}ms fps={s.Fps,5:F1} " +
                $"first={s.FirstFrameLatencyMs,5:F1}ms avg={s.AvgFrameMs,5:F1}ms p95={s.P95FrameMs,5:F1}ms " +
                $"max={s.MaxFrameMs,5:F1}ms dropped={s.DroppedFrames}");
        }
        File.WriteAllText(Path.Combine(dir, "perf_report.txt"), perfLines.ToString(), Encoding.UTF8);

        // ------------------------------------------------------------
        // ПРОХОД 2: Реальная фоновая запись окна (~30 FPS via Win32 BitBlt)
        // ------------------------------------------------------------
        var report = new StringBuilder();
        var topLeft = window.PointToScreen(new Point(0, 0));
        var bottomRight = window.PointToScreen(new Point(window.Bounds.Width, window.Bounds.Height));
        var captureRect = new CaptureRect(
            topLeft.X,
            topLeft.Y,
            Math.Max(1, bottomRight.X - topLeft.X),
            Math.Max(1, bottomRight.Y - topLeft.Y));
        report.AppendLine($"CaptureRect={captureRect.X},{captureRect.Y} {captureRect.Width}x{captureRect.Height}");

        async Task RecordClipAsync(string folderName, Func<Task> scenario)
        {
            var clipDir = Path.Combine(dir, folderName);
            Directory.CreateDirectory(clipDir);
            using var recorder = new WindowScreenRecorder(captureRect, targetFps: 30);
            recorder.Start();
            try
            {
                await scenario();
            }
            finally
            {
                recorder.Stop();
            }
            var (total, unique) = recorder.SavePngSequence(clipDir);
            report.AppendLine($"Clip={folderName} totalFrames={total} uniqueFrames={unique}");
        }

        // Clip 1: MainMenu -> LocalSetup -> MainMenu (open + return)
        await RecordClipAsync("clip_01_washi", async () =>
        {
            await Task.Delay(120);
            Click("LocalMatch");
            await Task.Delay(520);
            model.NavigateToMainMenu();
            await Task.Delay(520);
        });

        // Clip 2: Settings open -> close -> reopen -> close
        await RecordClipAsync("clip_02_settings", async () =>
        {
            await Task.Delay(100);
            Click("SettingsButton");
            await Task.Delay(450);
            Click("BackFromSettings");
            await Task.Delay(380);
            Click("SettingsButton");
            await Task.Delay(450);
            Click("BackFromSettings");
            await Task.Delay(380);
        });

        // Clip 3: LocalSetup -> Battle (InkCurtain)
        Click("LocalMatch");
        await Task.Delay(420);
        await RecordClipAsync("clip_03_ink_curtain", async () =>
        {
            await Task.Delay(120);
            await window.StartLocalAsync(new MatchConfiguration(MatchMode.Local, "Акира", "Кэнзи"));
            await Task.Delay(620);
        });

        // Clip 8: Battle action tile sequential & rapid selection diagnostics
        var battleView = window.GetVisualDescendants().OfType<BattleView>().FirstOrDefault()
            ?? throw new InvalidOperationException("BattleView not found.");
        var battleModel = battleView.DataContext as BattleViewModel
            ?? throw new InvalidOperationException("BattleViewModel not found.");
        var actionDiag = new List<string>();
        var allTiles = battleView.GetVisualDescendants().OfType<RadioButton>()
            .Where(rb => rb.GroupName == "BattleAction")
            .ToList();
        var actionLayout = battleView.FindControl<Grid>("ActionLayout");
        void LogBattleProp(object? s, System.ComponentModel.PropertyChangedEventArgs e)
        {
            if (e.PropertyName is nameof(BattleViewModel.ActionGroups)
                or nameof(BattleViewModel.ContextActions)
                or nameof(BattleViewModel.CanEdit)
                or nameof(BattleViewModel.InspectedAction)
                or nameof(BattleViewModel.HasSelectedAction))
            {
                actionDiag.Add($"VM.{e.PropertyName}");
            }
        }
        battleModel.PropertyChanged += LogBattleProp;
        var tileOpacityChanges = new List<string>();
        var tileSubscriptions = new List<EventHandler<AvaloniaPropertyChangedEventArgs>>();
        foreach (var tile in allTiles)
        {
            EventHandler<AvaloniaPropertyChangedEventArgs> handler = (s, e) =>
            {
                if (e.Property == Visual.OpacityProperty
                    || e.Property == Avalonia.Input.InputElement.IsEnabledProperty
                    || e.Property == Avalonia.Controls.Primitives.TemplatedControl.BackgroundProperty
                    || e.Property == Avalonia.Controls.Primitives.ToggleButton.IsCheckedProperty)
                {
                    var name = AutomationProperties.GetName(tile) ?? "?";
                    tileOpacityChanges.Add($"TILE[{name}].{e.Property.Name}: {e.OldValue} -> {e.NewValue}");
                }
            };
            tile.PropertyChanged += handler;
            tileSubscriptions.Add(handler);
        }
        var targetActions = new[] { "step", "jump", "quick-strike", "high-block", "heavy-strike", "step" };
        var actionOptions = targetActions
            .Select(key => battleModel.ActionGroups.SelectMany(g => g.Options).FirstOrDefault(o => o.Key == key && o.IsAvailable))
            .Where(o => o is not null)
            .Cast<ActionOption>()
            .ToList();
        try
        {
            await RecordClipAsync("clip_08_battle_actions", async () =>
            {
                await Task.Delay(150);
                // Последовательный выбор
                for (var i = 0; i < Math.Min(3, actionOptions.Count); i++)
                {
                    actionDiag.Add($"--- SELECT {actionOptions[i].Key} ---");
                    tileOpacityChanges.Clear();
                    battleModel.SelectActionTileCommand.Execute(actionOptions[i]);
                    await Task.Delay(260);
                    actionDiag.Add($"  tileEvents={tileOpacityChanges.Count}");
                    foreach (var line in tileOpacityChanges)
                        actionDiag.Add("  " + line);
                }
                // Быстрое переключение
                foreach (var opt in actionOptions)
                {
                    actionDiag.Add($"--- FAST SELECT {opt.Key} ---");
                    tileOpacityChanges.Clear();
                    battleModel.SelectActionTileCommand.Execute(opt);
                    await Task.Delay(110);
                    actionDiag.Add($"  tileEvents={tileOpacityChanges.Count}");
                    foreach (var line in tileOpacityChanges)
                        actionDiag.Add("  " + line);
                }
                await Task.Delay(250);
            });
        }
        finally
        {
            battleModel.PropertyChanged -= LogBattleProp;
            for (var i = 0; i < allTiles.Count; i++)
                allTiles[i].PropertyChanged -= tileSubscriptions[i];
        }
        report.AppendLine($"BattleTileDiag tiles={allTiles.Count} events={string.Join(" | ", actionDiag.Take(40))}");
        File.WriteAllLines(Path.Combine(dir, "battle_tile_diag.txt"), actionDiag, Encoding.UTF8);

        // Проверка реального coordinate hit testing в 9 точках каждой доступной плитки
        // на разрешениях 1920x1080, 1280x720, 1024x768 и 800x600.
        var hitTestLines = new List<string>();
        var testResolutions = new (int W, int H)[] { (1920, 1080), (1280, 720), (1024, 768), (800, 600) };
        var savedW = window.Width;
        var savedH = window.Height;
        try
        {
            foreach (var (rw, rh) in testResolutions)
            {
                window.Width = rw;
                window.Height = rh;
                await Task.Delay(120);
                await WaitFrames(5);

                var currentTiles = battleView.GetVisualDescendants().OfType<RadioButton>()
                    .Where(rb => rb.GroupName == "BattleAction" && rb.IsVisible && rb.Bounds.Width > 4 && rb.Bounds.Height > 4)
                    .ToList();
                // Выбираем первую доступную плитку для проверки как selected, так и unselected.
                var firstAvailable = currentTiles.FirstOrDefault(rb => rb.IsEffectivelyEnabled);
                if (firstAvailable?.CommandParameter is ActionOption firstOpt)
                {
                    battleModel.SelectActionTileCommand.Execute(firstOpt);
                    await WaitFrames(3);
                }

                // Проверяем отсутствие перекрытий соседних плиток.
                var tileRects = currentTiles
                    .Select(rb => (Tile: rb, Name: AutomationProperties.GetName(rb) ?? "?", Rect: new Rect(rb.TranslatePoint(new Point(0, 0), window) ?? default, rb.Bounds.Size)))
                    .ToList();
                for (var i = 0; i < tileRects.Count; i++)
                {
                    for (var j = i + 1; j < tileRects.Count; j++)
                    {
                        var inter = tileRects[i].Rect.Intersect(tileRects[j].Rect);
                        if (inter.Width > 1.0 && inter.Height > 1.0)
                            throw new InvalidOperationException($"{rw}x{rh}: Tile overlap between '{tileRects[i].Name}' and '{tileRects[j].Name}': {inter}");
                    }
                }

                var checkedTiles = 0;
                var checkedPoints = 0;
                foreach (var (tile, name, rect) in tileRects)
                {
                    if (!tile.IsEffectivelyEnabled)
                        continue;

                    const double inset = 2.0;
                    var xs = new[] { inset, rect.Width / 2.0, Math.Max(inset, rect.Width - inset) };
                    var ys = new[] { inset, rect.Height / 2.0, Math.Max(inset, rect.Height - inset) };
                    foreach (var lx in xs)
                    {
                        foreach (var ly in ys)
                        {
                            var winPt = new Point(rect.X + lx, rect.Y + ly);
                            var hit = window.InputHitTest(winPt) as Visual;
                            var belongsToTile = hit is not null && (ReferenceEquals(hit, tile) || tile.IsVisualAncestorOf(hit));
                            if (!belongsToTile)
                            {
                                var hitDesc = hit is null ? "null" : $"{hit.GetType().Name}({(hit as Control)?.Name})";
                                throw new InvalidOperationException(
                                    $"{rw}x{rh}: HitTest FAIL on tile '{name}' (checked={tile.IsChecked}) at local ({lx:F1},{ly:F1}) size={rect.Width:F1}x{rect.Height:F1} -> hit={hitDesc}");
                            }
                            checkedPoints++;
                        }
                    }
                    checkedTiles++;
                }
                hitTestLines.Add($"{rw}x{rh}: OK tiles={checkedTiles} points={checkedPoints} overlaps=0");
            }
        }
        finally
        {
            window.Width = savedW;
            window.Height = savedH;
            await Task.Delay(120);
            await WaitFrames(4);
        }
        report.AppendLine("HitTest9Point=" + string.Join("; ", hitTestLines));
        File.WriteAllLines(Path.Combine(dir, "battle_tile_hittest.txt"), hitTestLines, Encoding.UTF8);

        // Clip 4: Pause open -> Confirm open -> Confirm close -> Pause close
        await RecordClipAsync("clip_04_pause_confirm", async () =>
        {
            await Task.Delay(100);
            ClickAutomation("Пауза");
            await Task.Delay(460);
            Click("PauseMenuButton");
            await Task.Delay(420);
            Click("CancelNavigation");
            await Task.Delay(420);
            Click("ContinueBattle");
            await Task.Delay(420);
        });

        // Возврат в меню
        ClickAutomation("Пауза");
        await Task.Delay(360);
        Click("PauseMenuButton");
        await Task.Delay(260);
        Click("AcceptNavigation");
        await Task.Delay(460);

        // Clip 5: Rapid switching across MainMenu / LocalSetup / LanHost / HowToPlay
        await RecordClipAsync("clip_05_rapid_switch", async () =>
        {
            await Task.Delay(80);
            model.OpenMatchSetup(training: false);
            await Task.Delay(140);
            model.NavigateToMainMenu();
            await Task.Delay(140);
            model.OpenLanHost();
            await Task.Delay(140);
            model.OpenHowToPlay();
            await Task.Delay(140);
            model.NavigateToMainMenu();
            await Task.Delay(450);
        });

        // Clip 6: HowToPlay smooth scroll (slow, burst, direction reversal, section switch mid-scroll)
        Click("HowToPlayButton");
        await Task.Delay(420);
        var guideView = window.GetVisualDescendants().OfType<Views.Screens.HowToPlayView>().FirstOrDefault()
            ?? throw new InvalidOperationException("HowToPlayView not found.");
        var guideScroll = guideView.FindControl<ScrollViewer>("TopicScroll")
            ?? throw new InvalidOperationException("TopicScroll not found.");
        model.HowToPlay.SelectSection(2); // длинный раздел «Атака и защита»
        await Task.Delay(320);

        void SendWheel(double deltaY)
        {
            var args = new Avalonia.Input.PointerWheelEventArgs(
                guideScroll,
                new Avalonia.Input.Pointer(Avalonia.Input.Pointer.GetNextFreeId(), Avalonia.Input.PointerType.Mouse, true),
                guideScroll,
                new Point(120, 180),
                (ulong)Environment.TickCount64,
                new Avalonia.Input.PointerPointProperties(),
                Avalonia.Input.KeyModifiers.None,
                new Vector(0, deltaY))
            {
                RoutedEvent = Avalonia.Input.InputElement.PointerWheelChangedEvent
            };
            guideScroll.RaiseEvent(args);
        }

        await RecordClipAsync("clip_06_guide_scroll", async () =>
        {
            await Task.Delay(80);
            // Медленная прокрутка вниз
            SendWheel(-1.0);
            await Task.Delay(260);
            // Быстрая серия импульсов вниз
            SendWheel(-1.0);
            await Task.Delay(45);
            SendWheel(-1.0);
            await Task.Delay(45);
            SendWheel(-1.0);
            await Task.Delay(200);
            // Резкая смена направления вверх
            SendWheel(1.0);
            await Task.Delay(45);
            SendWheel(1.0);
            await Task.Delay(180);
            // Смена раздела прямо во время прокрутки
            model.HowToPlay.SelectSection(0);
            await Task.Delay(320);
        });
        Click("BackButton");
        await Task.Delay(380);

        // Clip 7: Settings micro-animations (value clarify + scrollbar/buttons)
        await RecordClipAsync("clip_07_settings_micro", async () =>
        {
            Click("SettingsButton");
            await Task.Delay(360);
            model.Settings.ToggleArenaGrid();
            await Task.Delay(200);
            model.Settings.ToggleActionNames();
            await Task.Delay(200);
            model.Settings.ToggleArenaGrid();
            await Task.Delay(200);
            Click("BackFromSettings");
            await Task.Delay(340);
        });

        if (model.CurrentScreen != AppScreen.MainMenu || overlay.IsVisible)
            throw new InvalidOperationException($"Rapid switch left invalid state: screen={model.CurrentScreen}, overlayVisible={overlay.IsVisible}");

        // Проверка выделения сухой кистью на обоих LAN-экранах (все 5 TextBox)
        string SaveStaticShot(string fileName)
        {
            var size = new PixelSize(Math.Max(1, (int)Math.Round(window.Bounds.Width)), Math.Max(1, (int)Math.Round(window.Bounds.Height)));
            using var rtb = new Avalonia.Media.Imaging.RenderTargetBitmap(size, new Vector(96, 96));
            rtb.Render(window);
            var fullPath = Path.Combine(dir, fileName);
            rtb.Save(fullPath, Avalonia.Media.Imaging.PngBitmapEncoderOptions.Default);
            return fullPath;
        }
        void AssertDryBrushSelection(TextBox box, Avalonia.Media.Imaging.Bitmap expectedBitmap, string label)
        {
            if (box.SelectionBrush is not Avalonia.Media.IImageBrush brush)
                throw new InvalidOperationException($"{label}: SelectionBrush is {box.SelectionBrush?.GetType().Name ?? "null"}, expected IImageBrush.");
            if (Math.Abs(brush.Opacity - 0.52) > 0.01)
                throw new InvalidOperationException($"{label}: SelectionBrush.Opacity={brush.Opacity}, expected 0.52.");
            if (!ReferenceEquals(brush.Source, expectedBitmap))
                throw new InvalidOperationException($"{label}: SelectionBrush.Source is not the shared cached bitmap.");
        }

        UiMotion.InstantMode = true;
        try
        {
            model.OpenLanHost();
            await WaitFrames(6);
            var hostNameBox = window.GetVisualDescendants().OfType<TextBox>().FirstOrDefault(t => t.Name == "HostNameBox")
                ?? throw new InvalidOperationException("HostNameBox not found.");
            var hostPortBox = window.GetVisualDescendants().OfType<TextBox>().FirstOrDefault(t => t.Name == "HostPortBox")
                ?? throw new InvalidOperationException("HostPortBox not found.");
            AssertDryBrushSelection(hostNameBox, Views.Screens.MatchSetupAssets.SelectionPlayerOne, "HostNameBox");
            AssertDryBrushSelection(hostPortBox, Views.Screens.MatchSetupAssets.SelectionPlayerOne, "HostPortBox");
            hostNameBox.Text = "Акира";
            hostPortBox.Text = "7777";
            hostNameBox.Focus();
            hostNameBox.SelectAll();
            await Task.Delay(260);
            await WaitFrames(4);
            SaveStaticShot("lan_host_name_selection.png");
            hostPortBox.Focus();
            hostPortBox.SelectAll();
            await Task.Delay(260);
            await WaitFrames(4);
            SaveStaticShot("lan_host_port_selection.png");

            model.OpenLanJoin();
            await WaitFrames(6);
            var joinNameBox = window.GetVisualDescendants().OfType<TextBox>().FirstOrDefault(t => t.Name == "JoinNameBox")
                ?? throw new InvalidOperationException("JoinNameBox not found.");
            var joinAddrBox = window.GetVisualDescendants().OfType<TextBox>().FirstOrDefault(t => t.Name == "JoinAddressBox")
                ?? throw new InvalidOperationException("JoinAddressBox not found.");
            var joinPortBox = window.GetVisualDescendants().OfType<TextBox>().FirstOrDefault(t => t.Name == "JoinPortBox")
                ?? throw new InvalidOperationException("JoinPortBox not found.");
            AssertDryBrushSelection(joinNameBox, Views.Screens.MatchSetupAssets.SelectionPlayerTwo, "JoinNameBox");
            AssertDryBrushSelection(joinAddrBox, Views.Screens.MatchSetupAssets.SelectionPlayerTwo, "JoinAddressBox");
            AssertDryBrushSelection(joinPortBox, Views.Screens.MatchSetupAssets.SelectionPlayerTwo, "JoinPortBox");
            joinNameBox.Text = "Кэнзи";
            joinAddrBox.Text = "192.168.1.42";
            joinPortBox.Text = "7777";
            joinNameBox.Focus();
            joinNameBox.SelectAll();
            await Task.Delay(260);
            await WaitFrames(4);
            SaveStaticShot("lan_join_name_selection.png");
            joinAddrBox.Focus();
            joinAddrBox.SelectionStart = 4;
            joinAddrBox.SelectionEnd = 10;
            await Task.Delay(260);
            await WaitFrames(4);
            SaveStaticShot("lan_join_addr_partial_selection.png");
            joinPortBox.Focus();
            joinPortBox.SelectAll();
            await Task.Delay(260);
            await WaitFrames(4);
            SaveStaticShot("lan_join_port_selection.png");

            report.AppendLine($"LanSelectionCheck=OK decodeCount={Views.Screens.MatchSetupAssets.DecodeCount}");
            model.NavigateToMainMenu();
            await WaitFrames(4);
        }
        finally
        {
            UiMotion.InstantMode = false;
        }

        report.AppendLine($"FinalScreen={model.CurrentScreen} OverlayVisible={overlay.IsVisible}");
        report.AppendLine("Status=OK");
        File.WriteAllText(Path.Combine(dir, "animations_report.txt"), report.ToString(), Encoding.UTF8);
    }

    private static string FormatIdleLine(string label, List<double> deltas)
    {
        if (deltas.Count < 2)
            return $"{label,-26} frames={deltas.Count}";

        var sorted = new List<double>(deltas);
        sorted.Sort();
        var sum = sorted.Sum();
        var avg = sum / sorted.Count;
        var p95 = sorted[Math.Min(sorted.Count - 1, (int)Math.Ceiling(sorted.Count * 0.95) - 1)];
        var max = sorted[^1];
        var dropped = deltas.Count(d => d > 25.0);
        var fps = avg > 0 ? 1000.0 / avg : 0.0;
        return $"{label,-26} frames={deltas.Count,3} dur={sum,6:F1}ms fps={fps,5:F1} " +
               $"first=  0.0ms avg={avg,5:F1}ms p95={p95,5:F1}ms max={max,5:F1}ms dropped={dropped}";
    }

    private static async Task WaitFrames(int count)
    {
        for (var i = 0; i < count; i++)
            await Dispatcher.UIThread.InvokeAsync(() => { }, DispatcherPriority.Render);
    }

    private readonly record struct CaptureRect(int X, int Y, int Width, int Height);

    /// <summary>
    /// Фоновый рекордер области экрана (Win32 GDI BitBlt) в память с последующим сохранением PNG.
    /// Не трогает UI-поток во время записи.
    /// </summary>
    private sealed class WindowScreenRecorder : IDisposable
    {
        private readonly CaptureRect _rect;
        private readonly int _intervalMs;
        private readonly List<(long TimestampMs, byte[] Bgra, ulong Hash)> _frames = new(96);
        private CancellationTokenSource? _cts;
        private Task? _task;

        public WindowScreenRecorder(CaptureRect rect, int targetFps)
        {
            _rect = rect;
            _intervalMs = Math.Max(16, (int)Math.Round(1000.0 / Math.Max(1, targetFps)));
        }

        public void Start()
        {
            _cts = new CancellationTokenSource();
            var token = _cts.Token;
            _task = Task.Run(() => CaptureLoop(token), token);
        }

        public void Stop()
        {
            if (_cts is null)
                return;
            _cts.Cancel();
            try
            {
                _task?.Wait(TimeSpan.FromSeconds(3));
            }
            catch (AggregateException)
            {
            }
            _cts.Dispose();
            _cts = null;
            _task = null;
        }

        private void CaptureLoop(CancellationToken token)
        {
            var width = _rect.Width;
            var height = _rect.Height;
            var stride = width * 4;
            var byteCount = stride * height;

            var screenDc = GetDC(IntPtr.Zero);
            if (screenDc == IntPtr.Zero)
                return;
            var memDc = CreateCompatibleDC(screenDc);
            var hBitmap = CreateCompatibleBitmap(screenDc, width, height);
            var oldBitmap = SelectObject(memDc, hBitmap);

            var bmi = new BITMAPINFO
            {
                biSize = (uint)Marshal.SizeOf<BITMAPINFO>(),
                biWidth = width,
                biHeight = -height, // top-down
                biPlanes = 1,
                biBitCount = 32,
                biCompression = 0 // BI_RGB
            };

            var sw = Stopwatch.StartNew();
            try
            {
                while (!token.IsCancellationRequested)
                {
                    var frameStart = sw.ElapsedMilliseconds;
                    if (BitBlt(memDc, 0, 0, width, height, screenDc, _rect.X, _rect.Y, SRCCOPY))
                    {
                        var buffer = new byte[byteCount];
                        var handle = GCHandle.Alloc(buffer, GCHandleType.Pinned);
                        try
                        {
                            GetDIBits(memDc, hBitmap, 0, (uint)height, handle.AddrOfPinnedObject(), ref bmi, 0);
                        }
                        finally
                        {
                            handle.Free();
                        }

                        var hash = SampleHash(buffer);
                        _frames.Add((frameStart, buffer, hash));
                    }

                    var spent = (int)(sw.ElapsedMilliseconds - frameStart);
                    var sleep = _intervalMs - spent;
                    if (sleep > 1)
                        Thread.Sleep(sleep);
                }
            }
            finally
            {
                SelectObject(memDc, oldBitmap);
                DeleteObject(hBitmap);
                DeleteDC(memDc);
                ReleaseDC(IntPtr.Zero, screenDc);
            }
        }

        public (int Total, int Unique) SavePngSequence(string dir)
        {
            var uniqueHashes = new HashSet<ulong>();
            var info = new SKImageInfo(_rect.Width, _rect.Height, SKColorType.Bgra8888, SKAlphaType.Opaque);
            for (var i = 0; i < _frames.Count; i++)
            {
                var (_, bgra, hash) = _frames[i];
                uniqueHashes.Add(hash);

                var handle = GCHandle.Alloc(bgra, GCHandleType.Pinned);
                try
                {
                    using var pixmap = new SKPixmap(info, handle.AddrOfPinnedObject(), _rect.Width * 4);
                    using var image = SKImage.FromPixels(pixmap);
                    using var data = image.Encode(SKEncodedImageFormat.Png, 90);
                    using var fs = File.OpenWrite(Path.Combine(dir, $"frame_{i:D3}.png"));
                    data.SaveTo(fs);
                }
                finally
                {
                    handle.Free();
                }
            }

            var total = _frames.Count;
            _frames.Clear();
            return (total, uniqueHashes.Count);
        }

        private static ulong SampleHash(byte[] buffer)
        {
            // Быстрый детерминированный сэмпл по всему кадру для подсчёта уникальных кадров.
            ulong hash = 14695981039346656037UL;
            var step = Math.Max(64, buffer.Length / 2048);
            for (var i = 0; i < buffer.Length; i += step)
            {
                hash ^= buffer[i];
                hash *= 1099511628211UL;
            }
            return hash;
        }

        public void Dispose() => Stop();

        private const int SRCCOPY = 0x00CC0020;

        [StructLayout(LayoutKind.Sequential)]
        private struct BITMAPINFO
        {
            public uint biSize;
            public int biWidth;
            public int biHeight;
            public ushort biPlanes;
            public ushort biBitCount;
            public uint biCompression;
            public uint biSizeImage;
            public int biXPelsPerMeter;
            public int biYPelsPerMeter;
            public uint biClrUsed;
            public uint biClrImportant;
            public uint bmiColors;
        }

        [DllImport("user32.dll")]
        private static extern IntPtr GetDC(IntPtr hWnd);

        [DllImport("user32.dll")]
        private static extern int ReleaseDC(IntPtr hWnd, IntPtr hDC);

        [DllImport("gdi32.dll")]
        private static extern IntPtr CreateCompatibleDC(IntPtr hdc);

        [DllImport("gdi32.dll")]
        private static extern bool DeleteDC(IntPtr hdc);

        [DllImport("gdi32.dll")]
        private static extern IntPtr CreateCompatibleBitmap(IntPtr hdc, int nWidth, int nHeight);

        [DllImport("gdi32.dll")]
        private static extern IntPtr SelectObject(IntPtr hdc, IntPtr hgdiobj);

        [DllImport("gdi32.dll")]
        private static extern bool DeleteObject(IntPtr hObject);

        [DllImport("gdi32.dll")]
        private static extern bool BitBlt(
            IntPtr hdcDest, int nXDest, int nYDest, int nWidth, int nHeight,
            IntPtr hdcSrc, int nXSrc, int nYSrc, int dwRop);

        [DllImport("gdi32.dll")]
        private static extern int GetDIBits(
            IntPtr hdc, IntPtr hbmp, uint uStartScan, uint cScanLines,
            IntPtr lpvBits, ref BITMAPINFO lpbi, uint uUsage);
    }
}
