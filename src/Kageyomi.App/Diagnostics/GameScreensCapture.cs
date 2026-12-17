using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Kageyomi.App.Models;
using Kageyomi.App.ViewModels;
using Kageyomi.App.Views;
using Kageyomi.Core;

namespace Kageyomi.App.Diagnostics;

/// <summary>
/// Диагностический обход пользовательских экранов Issue #44: снимает экраны
/// на нескольких размерах окна и проверяет навигацию без ручного ввода.
/// Запуск: KAGEYOMI.exe --capture-game-screens &lt;каталог&gt;.
/// </summary>
internal static class GameScreensCapture
{
    public static string? OutputDirectory { get; private set; }
    public static bool IsActive => !string.IsNullOrWhiteSpace(OutputDirectory);

    public static void ParseArgs(string[] args)
    {
        for (var i = 0; i < args.Length - 1; i++)
        {
            if (string.Equals(args[i], "--capture-game-screens", StringComparison.OrdinalIgnoreCase))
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
                File.WriteAllText(Path.Combine(OutputDirectory!, "screens_report.txt"),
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

        void Click(string name)
        {
            var button = window.GetVisualDescendants().OfType<Button>()
                .FirstOrDefault(b => b.Name == name)
                ?? throw new InvalidOperationException($"Button '{name}' not found.");
            if (!button.IsEffectivelyEnabled)
                throw new InvalidOperationException($"Button '{name}' is disabled.");
            button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        }

        async Task WaitUntil(Func<bool> condition, string description, int timeoutMilliseconds = 20000)
        {
            var clock = Stopwatch.StartNew();
            while (!condition())
            {
                if (clock.ElapsedMilliseconds > timeoutMilliseconds)
                    throw new TimeoutException($"Не дождались: {description}.");
                await Task.Delay(35);
                await WaitFrames(1);
            }
        }

        string FocusedLabel()
        {
            var focused = window.FocusManager?.GetFocusedElement() as Control;
            if (focused is null) return "none";
            var automationName = AutomationProperties.GetName(focused);
            return !string.IsNullOrWhiteSpace(automationName)
                ? automationName
                : focused.Name ?? focused.GetType().Name;
        }

        try
        {
            window.WindowState = WindowState.Normal;
            await ResizeAndWait(window, 1280, 720);
            await WaitFrames(4);
            report.AppendLine($"Screen={model.CurrentScreen} MenuVisible={model.IsMainMenuVisible}");
            Shot(window, Path.Combine(dir, "menu_1280x720.png"));

            Click("LocalMatch");
            await WaitFrames(4);
            await Task.Delay(120);
            await WaitFrames(2);
            if (model.CurrentScreen != AppScreen.LocalSetup)
                throw new InvalidOperationException("Local setup did not open.");
            report.AppendLine($"Screen={model.CurrentScreen} SetupVisible={model.IsContentScreenVisible}");
            if (FocusedLabel() != "Имя первого бойца")
                throw new InvalidOperationException($"Unexpected initial focus in setup: {FocusedLabel()}.");
            report.AppendLine($"LocalSetupFocus={FocusedLabel()}");
            await SaveSizesAsync(window, dir, "local_setup");

            await ResizeAndWait(window, 1280, 720);
            model.MatchSetup.PlayerOneName = "Александр Македонский";
            model.MatchSetup.PlayerTwoName = "Самурай";
            await WaitFrames(2);
            Shot(window, Path.Combine(dir, "local_setup_names_1280x720.png"));
            report.AppendLine($"ValidationAfterLongName={model.MatchSetup.ValidationMessage ?? "none"}");

            model.MatchSetup.PlayerOneName = "Ая";
            model.MatchSetup.PlayerTwoName = "Рэн";
            await WaitFrames(3);
            Click("StartMatchButton");
            await WaitUntil(() => model.HasBattle && !window.FindControl<Grid>("BattleLoadingOverlay")!.IsVisible,
                "запуск локального матча из подготовки");
            await WaitFrames(5);
            if (model.Battle is not { } localBattle || model.CurrentScreen != AppScreen.Battle)
                throw new InvalidOperationException("Local match did not start from setup.");
            if (localBattle.PlayerOneName != "Ая" || localBattle.PlayerTwoName != "Рэн")
                throw new InvalidOperationException("Participant names were not passed to the battle.");
            report.AppendLine($"LocalBattleStarted={model.CurrentScreen} P1={localBattle.PlayerOneName} P2={localBattle.PlayerTwoName}");
            Shot(window, Path.Combine(dir, "battle_local_1280x720.png"));
            model.ReturnToMenu();
            await WaitFrames(5);
            if (model.CurrentScreen != AppScreen.MainMenu || model.HasBattle)
                throw new InvalidOperationException("Return to menu after local battle failed.");

            Click("TrainingButton");
            await WaitFrames(4);
            if (model.CurrentScreen != AppScreen.TrainingSetup)
                throw new InvalidOperationException("Training setup did not open.");
            report.AppendLine($"Screen={model.CurrentScreen} Training={model.MatchSetup.IsTraining}");
            Shot(window, Path.Combine(dir, "training_setup_1280x720.png"));

            await ResizeAndWait(window, 800, 600);
            await WaitFrames(2);
            Shot(window, Path.Combine(dir, "training_setup_800x600.png"));

            await ResizeAndWait(window, 1280, 720);
            Click("BackFromSetup");
            await WaitFrames(4);
            Click("HowToPlayButton");
            await WaitFrames(4);
            await Task.Delay(150);
            await WaitFrames(2);
            if (model.CurrentScreen != AppScreen.HowToPlay)
                throw new InvalidOperationException("How-to-play screen did not open.");
            report.AppendLine($"HowToPlayFocus={FocusedLabel()}");
            if (FocusedLabel() == "none")
                throw new InvalidOperationException("How-to-play did not receive initial keyboard focus.");
            Shot(window, Path.Combine(dir, "how_to_play_1280x720.png"));
            await ResizeAndWait(window, 800, 600);
            await WaitFrames(2);
            Shot(window, Path.Combine(dir, "how_to_play_800x600.png"));
            await ResizeAndWait(window, 1366, 768);
            await WaitFrames(2);
            Shot(window, Path.Combine(dir, "how_to_play_1366x768.png"));
            await ResizeAndWait(window, 1280, 720);
            Click("NextSectionButton");
            await WaitFrames(3);
            // Синтетический ClickEvent не перемещает фокус; для приёмочного снимка
            // ставим его на активный раздел так, как это сделал бы Tab/стрелки.
            window.GetVisualDescendants().OfType<Button>()
                .FirstOrDefault(button => AutomationProperties.GetName(button) == "Движение")
                ?.Focus(NavigationMethod.Tab);
            await WaitFrames(2);
            report.AppendLine($"HowToPlaySection={model.HowToPlay.SelectedIndex}");
            Shot(window, Path.Combine(dir, "how_to_play_section2_1280x720.png"));
            Click("BackFromHowToPlay");
            await WaitFrames(4);
            if (model.CurrentScreen != AppScreen.MainMenu)
                throw new InvalidOperationException("Back from how-to-play did not return to menu.");

            Click("HostMatchButton");
            await WaitFrames(4);
            await Task.Delay(150);
            await WaitFrames(2);
            if (model.CurrentScreen != AppScreen.LanHost || model.LanHostSetup.IsTransportAvailable)
                throw new InvalidOperationException("LAN host screen did not open in dependency-gated state.");
            if (FocusedLabel() != "Имя бойца")
                throw new InvalidOperationException($"Unexpected LAN host focus: {FocusedLabel()}.");
            var startLan = window.GetVisualDescendants().OfType<Button>()
                .FirstOrDefault(button => button.Name == "StartLanButton");
            if (startLan is not { IsEffectivelyEnabled: false })
                throw new InvalidOperationException("LAN start must be disabled while the transport is unavailable.");
            report.AppendLine($"LanHost=OK LocalAddresses={model.LanHostSetup.LocalAddresses.Count} CanStart={model.LanHostSetup.CanStart}");
            Shot(window, Path.Combine(dir, "lan_host_1280x720.png"));
            await ResizeAndWait(window, 800, 600);
            await WaitFrames(2);
            Shot(window, Path.Combine(dir, "lan_host_800x600.png"));
            await ResizeAndWait(window, 1280, 720);
            Click("BackFromLan");
            await WaitFrames(4);

            Click("JoinMatchButton");
            await WaitFrames(4);
            await Task.Delay(150);
            await WaitFrames(2);
            if (model.CurrentScreen != AppScreen.LanJoin || model.LanJoinSetup.IsTransportAvailable)
                throw new InvalidOperationException("LAN join screen did not open in dependency-gated state.");
            if (FocusedLabel() != "Имя бойца")
                throw new InvalidOperationException($"Unexpected LAN join focus: {FocusedLabel()}.");
            Shot(window, Path.Combine(dir, "lan_join_1280x720.png"));
            model.LanJoinSetup.HostAddress = "999.1.1.1";
            await WaitFrames(3);
            if (!model.LanJoinSetup.HasAddressError || model.LanJoinSetup.CanStart)
                throw new InvalidOperationException("LAN join did not validate the IPv4 address.");
            report.AppendLine($"LanJoinValidation={model.LanJoinSetup.AddressError}");
            Shot(window, Path.Combine(dir, "lan_join_invalid_1280x720.png"));
            Click("BackFromLan");
            await WaitFrames(4);
            if (model.CurrentScreen != AppScreen.MainMenu)
                throw new InvalidOperationException("LAN screen back navigation failed.");

            Click("ExitButton");
            await WaitFrames(3);
            var confirm = window.FindControl<Control>("ConfirmNavigation");
            if (confirm is not { IsVisible: true } || model.CurrentScreen != AppScreen.MainMenu)
                throw new InvalidOperationException("Exit confirmation did not open over the main menu.");
            Shot(window, Path.Combine(dir, "menu_exit_confirm_1280x720.png"));
            Click("CancelNavigation");
            await WaitFrames(3);
            if (confirm.IsVisible)
                throw new InvalidOperationException("Exit confirmation did not close.");
            report.AppendLine("MenuExitConfirm=OK");

            // Короткая тренировка: проверяем автоматический переход к результатам,
            // реванш на той же сессии и отсутствие экрана передачи управления.
            Click("TrainingButton");
            await WaitFrames(4);
            model.MatchSetup.PlayerOneName = "Ая";
            model.MatchSetup.PlayerTwoName = "Рэн";
            await window.StartLocalAsync(model.MatchSetup.BuildConfiguration(), timeLimitFrames: 6);
            await WaitFrames(4);
            if (model.Battle is not { IsTraining: true } trainingBattle || model.CurrentScreen != AppScreen.Battle)
                throw new InvalidOperationException("Short training battle did not start.");
            await SubmitWaitAsync(trainingBattle);
            await SubmitWaitAsync(trainingBattle);
            await WaitUntil(() => model.CurrentScreen == AppScreen.Results, "автоматический экран результатов");
            await WaitFrames(4);
            await Task.Delay(150);
            await WaitFrames(2);
            if (model.Results is not { } drawResults || !drawResults.IsDraw)
                throw new InvalidOperationException("Expected draw results after timeout.");
            if (FocusedLabel() != "Реванш")
                throw new InvalidOperationException($"Unexpected results focus: {FocusedLabel()}.");
            report.AppendLine($"ResultsFocus={FocusedLabel()}");
            var replayButton = window.GetVisualDescendants().OfType<Button>()
                .FirstOrDefault(button => button.Name == "ReplayButton");
            if (replayButton is { IsVisible: true })
                throw new InvalidOperationException("Replay must stay hidden until PR #53 is integrated.");
            report.AppendLine($"AutoResults={model.CurrentScreen} Draw={drawResults.IsDraw} Training={drawResults.IsTraining}");
            Shot(window, Path.Combine(dir, "results_training_draw_1280x720.png"));
            await SaveSizesAsync(window, dir, "results_training_draw");
            await ResizeAndWait(window, 1280, 720);

            Click("MainMenuButton");
            await WaitFrames(5);
            if (model.CurrentScreen != AppScreen.MainMenu || model.HasBattle)
                throw new InvalidOperationException("Results -> main menu failed.");
            Shot(window, Path.Combine(dir, "menu_after_results_1280x720.png"));

            // Второй короткий матч нужен только для визуальной проверки победного экрана:
            // на текущей develop атаки ещё не подключены, поэтому бой заканчивается по времени.
            Click("TrainingButton");
            await WaitFrames(4);
            await window.StartLocalAsync(model.MatchSetup.BuildConfiguration(), timeLimitFrames: 6);
            await WaitFrames(4);
            await SubmitWaitAsync(model.Battle!);
            await SubmitWaitAsync(model.Battle!);
            await WaitUntil(() => model.CurrentScreen == AppScreen.Results, "результаты перед проверкой победы");
            await WaitFrames(4);
            var finalSnapshot = model.Battle!.Snapshot;
            var victorySnapshot = finalSnapshot with
            {
                Outcome = MatchOutcome.Knockout(PlayerId.Player1),
                Player1 = finalSnapshot.Player1 with { Health = 42 },
                Player2 = finalSnapshot.Player2 with { Health = 0 }
            };
            model.ShowResults(new ResultsViewModel(victorySnapshot, "Ая", "Рэн", isTraining: false));
            await WaitFrames(4);
            var victory = model.Results!;
            if (!victory.PlayerOneWon || victory.OutcomeTitle != "Победа")
                throw new InvalidOperationException("Synthetic victory results are not formatted as a win.");
            report.AppendLine($"VictoryResults={victory.OutcomeTitle} Winner={victory.WinnerName} Reason={victory.ReasonText}");
            Shot(window, Path.Combine(dir, "results_victory_1280x720.png"));
            await ResizeAndWait(window, 800, 600);
            await WaitFrames(2);
            Shot(window, Path.Combine(dir, "results_victory_800x600.png"));
            await ResizeAndWait(window, 1366, 768);
            await WaitFrames(2);
            Shot(window, Path.Combine(dir, "results_victory_1366x768.png"));
            await ResizeAndWait(window, 1280, 720);

            Click("RematchButton");
            await WaitFrames(6);
            if (model.CurrentScreen != AppScreen.Battle || model.Battle is not { Frame: 0, IsTraining: true } rematch ||
                rematch.PlayerOneName != "Ая" || rematch.PlayerTwoName != "Рэн")
                throw new InvalidOperationException("Rematch did not restart the training session.");
            report.AppendLine($"Rematch=OK Frame={rematch.Frame} Training={rematch.IsTraining}");
            Shot(window, Path.Combine(dir, "training_battle_rematch_1280x720.png"));

            await SubmitWaitAsync(rematch);
            await WaitFrames(4);
            if (rematch.IsHandoff || !rematch.IsRedActive || rematch.HandoffMessage is not null ||
                !rematch.ActivePlayerLabel.StartsWith("Тренировка", StringComparison.Ordinal))
                throw new InvalidOperationException("Training did not auto-advance to the second fighter.");
            report.AppendLine($"TrainingAutoAdvance=OK Active={rematch.ActivePlayerLabel}");
            Shot(window, Path.Combine(dir, "training_battle_second_choice_1280x720.png"));
            model.ReturnToMenu();
            await WaitFrames(5);

            report.AppendLine("Status=OK");
        }
        finally
        {
            File.WriteAllText(Path.Combine(dir, "screens_report.txt"), report.ToString(), Encoding.UTF8);
        }
    }

    private static async Task SubmitWaitAsync(BattleViewModel battle)
    {
        var wait = battle.ActionGroups.SelectMany(group => group.Options)
            .Single(option => option.Key == "wait");
        battle.SelectAction(wait);
        if (!battle.CanLockIn)
            throw new InvalidOperationException("Wait action cannot be confirmed.");
        await battle.LockInAsync();
    }

    private static async Task SaveSizesAsync(Window window, string dir, string prefix)
    {
        (int Width, int Height, string Label)[] sizes =
        [
            (1280, 720, "1280x720"),
            (1024, 768, "1024x768"),
            (800, 600, "800x600"),
            (1366, 768, "1366x768")
        ];

        foreach (var (width, height, label) in sizes)
        {
            await ResizeAndWait(window, width, height);
            await WaitFrames(2);
            Shot(window, Path.Combine(dir, $"{prefix}_{label}.png"));
        }
    }

    private static async Task ResizeAndWait(Window window, int width, int height)
    {
        window.Width = width;
        window.Height = height;
        window.Arrange(new Rect(0, 0, width, height));
        window.UpdateLayout();
        await WaitFrames(3);
    }

    private static void Shot(Control control, string path)
    {
        var width = Math.Max(1, (int)Math.Round(control.Bounds.Width));
        var height = Math.Max(1, (int)Math.Round(control.Bounds.Height));
        using var bitmap = new RenderTargetBitmap(new PixelSize(width, height), new Vector(96, 96));
        bitmap.Render(control);
#pragma warning disable CS0618
        bitmap.Save(path);
#pragma warning restore CS0618
    }

    private static async Task WaitFrames(int count)
    {
        for (var i = 0; i < count; i++)
            await Dispatcher.UIThread.InvokeAsync(() => { }, DispatcherPriority.Render);
    }
}
