using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media.Imaging;
using Avalonia.Styling;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Kageyomi.App.Models;
using Kageyomi.App.ViewModels;
using Kageyomi.App.Views;
using Kageyomi.App.Views.MainMenu;
using Kageyomi.App.Views.Screens;
using Kageyomi.Core;

namespace Kageyomi.App.Diagnostics;

/// <summary>
/// Диагностический обход пользовательских экранов Issue #44: снимает экраны
/// на нескольких размерах окна и проверяет навигацию без ручного ввода.
/// Запуск: KAGEYOMI.exe --capture-game-screens &lt;каталог&gt;.
/// </summary>
internal static class GameScreensCapture
{
    private const string LongOne = "Александр Македонский Великий Полководец";
    private const string LongTwo = "Великий Красный Самурай из Киото и Эдо";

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
                Views.Ui.UiMotion.InstantMode = false;
                window.Close();
            }
        };
    }

    private static async Task RunAsync(MainWindow window, MainViewModel model, string dir)
    {
        Views.Ui.UiMotion.InstantMode = true;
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

        Button FindAutomationButton(string automationName)
        {
            var button = window.GetVisualDescendants().OfType<Button>()
                .FirstOrDefault(b => AutomationProperties.GetName(b) == automationName);
            return button ?? throw new InvalidOperationException($"Button '{automationName}' not found.");
        }

        void ClickAutomation(string automationName)
        {
            var button = FindAutomationButton(automationName);
            if (!button.IsEffectivelyEnabled)
                throw new InvalidOperationException($"Button '{automationName}' is disabled.");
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

        async Task OpenLocalSetupAsync()
        {
            Click("LocalMatch");
            await WaitFrames(4);
            await Task.Delay(120);
            await WaitFrames(2);
            if (model.CurrentScreen != AppScreen.LocalSetup)
                throw new InvalidOperationException("Local setup did not open.");
        }

        async Task StartShortLocalAsync()
        {
            await OpenLocalSetupAsync();
            model.MatchSetup.PlayerOneName = "Ая";
            model.MatchSetup.PlayerTwoName = "Рэн";
            await WaitFrames(2);
            await window.StartLocalAsync(model.MatchSetup.BuildConfiguration(), timeLimitFrames: 6);
            await WaitFrames(4);
            if (model.Battle is not { } battle || model.CurrentScreen != AppScreen.Battle)
                throw new InvalidOperationException("Short local battle did not start.");
            await SubmitWaitAsync(battle);
            await WaitUntil(() => battle.IsHandoff, "передача управления второму бойцу");
            var handoffButton = window.GetVisualDescendants().OfType<Button>()
                .FirstOrDefault(button => button.Name == "HandoffButton");
            if (handoffButton is not { IsEffectivelyEnabled: true })
                throw new InvalidOperationException("Handoff button must be enabled for the local match.");
            battle.AcceptHandoff();
            await WaitFrames(3);
            if (!battle.IsRedActive || battle.CurrentPlayer != "Рэн")
                throw new InvalidOperationException("Local handoff did not switch to the second fighter.");
            await SubmitWaitAsync(battle);
        }

        try
        {
            window.WindowState = WindowState.Normal;
            await ResizeAndWait(window, 1280, 720);
            await WaitFrames(4);
            var menuButtons = window.GetVisualDescendants().OfType<Button>()
                .Where(button => button.Classes.Contains("ink-item")).ToList();
            var trainingInMenu = menuButtons.Any(button => button.Name == "TrainingButton");
            if (menuButtons.Count != 6 || trainingInMenu)
                throw new InvalidOperationException($"Expected 6 menu items without training; got {menuButtons.Count}, training={trainingInMenu}.");
            report.AppendLine($"Screen={model.CurrentScreen} MenuVisible={model.IsMainMenuVisible} MenuItems={menuButtons.Count} TrainingInMenu={trainingInMenu}");
            await SaveSizesAsync(window, dir, "menu");
            var mainMenu = window.FindControl<MainMenuView>("MainMenu")!;
            mainMenu.SetHoverForDiagnostics(menuButtons.Single(b => b.Name == "SettingsButton"));
            await WaitFrames(2);
            Shot(window, Path.Combine(dir, "menu_hover_1280x720.png"));
            mainMenu.SetHoverForDiagnostics(null);
            mainMenu.SetPressedForDiagnostics(menuButtons.Single(b => b.Name == "HostMatchButton"));
            await WaitFrames(2);
            Shot(window, Path.Combine(dir, "menu_pressed_1280x720.png"));
            mainMenu.ClearPointerForDiagnostics();
            await WaitFrames(2);

            await OpenLocalSetupAsync();
            report.AppendLine($"Screen={model.CurrentScreen} SetupVisible={model.IsContentScreenVisible}");
            if (FocusedLabel() != "Подготовка к бою")
                throw new InvalidOperationException($"Unexpected initial focus in setup: {FocusedLabel()}.");
            report.AppendLine($"LocalSetupFocus={FocusedLabel()}");
            await SaveSizesAsync(window, dir, "local_setup");

            // Стресс-проверка нестандартных пропорций: широкое короткое и квадратное окно.
            await ResizeAndWait(window, 1200, 600);
            await WaitFrames(2);
            Shot(window, Path.Combine(dir, "local_setup_1200x600.png"));
            await ResizeAndWait(window, 800, 800);
            await WaitFrames(2);
            Shot(window, Path.Combine(dir, "local_setup_800x800.png"));
            await ResizeAndWait(window, 1280, 720);

            // Дополнительные размеры: типовое окно 1120×760 и реальное maximized-окно среды.
            await ResizeAndWait(window, 1120, 760);
            await WaitFrames(2);
            Shot(window, Path.Combine(dir, "local_setup_1120x760.png"));
            window.WindowState = WindowState.Maximized;
            await WaitFrames(5);
            Shot(window, Path.Combine(dir, "local_setup_maximized.png"));
            report.AppendLine($"LocalSetupMaximized={window.ClientSize.Width:F0}x{window.ClientSize.Height:F0}");
            window.WindowState = WindowState.Normal;
            await ResizeAndWait(window, 1280, 720);

            // Проверяем клавиатурный фокус кнопки, наведение и нажатие (псевдоклассы
            // выставляются диагностикой без реального указателя; на обычном запуске
            // их ведёт сам Avalonia).
            var startButton = window.GetVisualDescendants().OfType<Button>()
                .Single(button => button.Name == "StartMatchButton");
            if (!startButton.Focus(NavigationMethod.Tab))
                throw new InvalidOperationException("Start button did not accept keyboard focus.");
            await WaitFrames(3);
            Shot(window, Path.Combine(dir, "local_setup_start_focus_1280x720.png"));

            // Возвращаем фокус в первое поле, чтобы hover/pressed кнопки были сняты
            // без наложенной рамки focus-visible.
            var oneInput = window.GetVisualDescendants().OfType<TextBox>()
                .Single(textBox => textBox.Name == "PlayerOneInput");
            oneInput.Focus(NavigationMethod.Tab);
            oneInput.SelectAll();
            await WaitFrames(3);

            var hoverSet = TrySetPseudoClass(startButton, ":pointerover", true);
            if (hoverSet)
            {
                await WaitFrames(2);
                Shot(window, Path.Combine(dir, "local_setup_start_hover_1280x720.png"));
                TrySetPseudoClass(startButton, ":pressed", true);
                await WaitFrames(2);
                Shot(window, Path.Combine(dir, "local_setup_start_pressed_1280x720.png"));
                TrySetPseudoClass(startButton, ":pressed", false);
                TrySetPseudoClass(startButton, ":pointerover", false);
                await WaitFrames(2);
            }

            var twoField = window.GetVisualDescendants().OfType<Grid>()
                .Single(grid => grid.Name == "PlayerTwoField");
            if (TrySetPseudoClass(twoField, ":pointerover", true))
            {
                await WaitFrames(2);
                Shot(window, Path.Combine(dir, "local_setup_field_hover_1280x720.png"));
                TrySetPseudoClass(twoField, ":pointerover", false);
            }

            oneInput.Focus(NavigationMethod.Tab);
            oneInput.SelectAll();
            await WaitFrames(3);
            report.AppendLine($"LocalSetupStates=Focus,Hover,Pressed,FieldHover; PseudoSupported={hoverSet}");

            await ResizeAndWait(window, 1280, 720);
            model.MatchSetup.PlayerOneName = "Александр Македонский";
            model.MatchSetup.PlayerTwoName = "Самурай";
            await WaitFrames(2);
            if (model.MatchSetup.PlayerOneName.Length <= 20)
                throw new InvalidOperationException("Имя длиннее 20 символов получило искусственное ограничение.");
            Shot(window, Path.Combine(dir, "local_setup_long_name_21_1280x720.png"));
            report.AppendLine($"LongName21Accepted=OK Length={model.MatchSetup.PlayerOneName.Length}");
            await ResizeAndWait(window, 800, 600);
            await WaitFrames(2);
            Shot(window, Path.Combine(dir, "local_setup_long_name_21_800x600.png"));
            await ResizeAndWait(window, 1280, 720);

            model.MatchSetup.PlayerOneName = LongOne;
            model.MatchSetup.PlayerTwoName = LongTwo;
            await WaitFrames(2);
            Shot(window, Path.Combine(dir, "local_setup_long_names_1280x720.png"));
            await ResizeAndWait(window, 800, 600);
            await WaitFrames(2);
            Shot(window, Path.Combine(dir, "local_setup_long_names_800x600.png"));
            await ResizeAndWait(window, 1280, 720);

            model.MatchSetup.PlayerOneName = "Ая";
            model.MatchSetup.PlayerTwoName = "Рэн";
            await WaitFrames(3);
            Click("StartMatchButton");
            await WaitUntil(() => model.HasBattle && !window.FindControl<Grid>("BattleLoadingOverlay")!.IsVisible,
                "запуск локального матча из подготовки");
            await WaitFrames(5);
            if (model.Battle is not { } localBattle || model.CurrentScreen != AppScreen.Battle)
                throw new InvalidOperationException("Local match did not start from setup.");
            if (localBattle.PlayerOneName != "Ая" || localBattle.PlayerTwoName != "Рэн" ||
                localBattle.BlueFighter.Name != "Ая" || localBattle.RedFighter.Name != "Рэн")
                throw new InvalidOperationException("Participant names were not passed consistently to the battle HUD.");
            report.AppendLine($"LocalBattleStarted={model.CurrentScreen} P1={localBattle.PlayerOneName} P2={localBattle.PlayerTwoName} HUD={localBattle.BlueFighter.Name}/{localBattle.RedFighter.Name}");
            await SaveSizesAsync(window, dir, "battle_local");

            // Интерактивный прогноз строится автоматически для выбранного действия и публичной гипотезы соперника.
            var predictionAction = localBattle.ActionGroups.SelectMany(group => group.Options)
                .Single(option => option.Key == "quick-strike");
            localBattle.SelectAction(predictionAction);
            await WaitFrames(4);
            if (!localBattle.PredictionPanel.HasForecast)
                throw new InvalidOperationException("Prediction did not build for a selected local action.");
            report.AppendLine(
                $"Prediction=OK Action={localBattle.PredictionPanel.Forecast.PlayerActionName} " +
                $"Opponent={localBattle.PredictionPanel.Forecast.OpponentActionName} " +
                $"Frames={localBattle.PredictionPanel.Forecast.FrameCount}");
            await SaveSizesAsync(window, dir, "battle_prediction");
            localBattle.SelectAction(null);
            await WaitFrames(2);

            // Esc без выбранного действия открывает паузу; клавиатурный маршрут не должен
            // одновременно открывать и закрывать меню.
            var escapeArgs = new KeyEventArgs
            {
                RoutedEvent = InputElement.KeyDownEvent,
                Key = Key.Escape
            };
            window.BattleScreen!.RaiseEvent(escapeArgs);
            await WaitFrames(4);
            if (!model.IsBattleMenuOpen || !model.IsPauseVisible)
                throw new InvalidOperationException("Escape did not open the pause menu.");
            report.AppendLine("BattleEscapeToPause=OK");
            escapeArgs = new KeyEventArgs
            {
                RoutedEvent = InputElement.KeyDownEvent,
                Key = Key.Escape
            };
            window.RaiseEvent(escapeArgs);
            await WaitFrames(4);
            if (model.IsBattleMenuOpen || !model.IsBattleVisible)
                throw new InvalidOperationException("Escape did not close the pause menu.");
            report.AppendLine("PauseEscapeToBattle=OK");

            // Пауза и диалог подтверждения поверх боя.
            ClickAutomation("Пауза");
            await WaitFrames(4);
            if (!model.IsPauseVisible)
                throw new InvalidOperationException("Pause menu did not open from the battle screen.");
            await SaveSizesAsync(window, dir, "pause_menu");
            // Навигация стрелками в паузе должна показывать кистевой индикатор фокуса.
            var downArgs = new KeyEventArgs
            {
                RoutedEvent = InputElement.KeyDownEvent,
                Key = Key.Down
            };
            window.RaiseEvent(downArgs);
            await WaitFrames(2);
            if (FocusedLabel() != "Настройки")
                throw new InvalidOperationException($"Pause keyboard navigation did not move focus to Settings (got '{FocusedLabel()}').");
            Shot(window, Path.Combine(dir, "pause_menu_focus_1280x720.png"));
            Click("PauseRestartButton");
            await WaitFrames(3);
            var restartConfirm = window.FindControl<Control>("ConfirmNavigation");
            if (restartConfirm is not { IsVisible: true })
                throw new InvalidOperationException("Restart confirmation did not open.");
            await SaveSizesAsync(window, dir, "confirm_restart");
            Click("CancelNavigation");
            await WaitFrames(3);
            if (!model.IsPauseVisible || restartConfirm.IsVisible)
                throw new InvalidOperationException("Restart confirmation cancel did not return to pause.");
            Click("ContinueBattle");
            await WaitFrames(4);
            if (model.IsBattleMenuOpen || !model.IsBattleVisible)
                throw new InvalidOperationException("Resume did not return to the battle screen.");
            report.AppendLine("PauseMenu=OK States=Normal,Focus,Confirm");

            await SubmitWaitAsync(localBattle);
            await WaitUntil(() => localBattle.IsHandoff, "передача управления в локальном матче");
            await WaitFrames(4);
            await Task.Delay(100);
            if (localBattle.HandoffMessage != "Передайте управление: Рэн")
                throw new InvalidOperationException($"Unexpected handoff message: {localBattle.HandoffMessage}");
            report.AppendLine($"LocalHandoff={localBattle.HandoffMessage}");
            await SaveSizesAsync(window, dir, "battle_local_handoff");
            localBattle.AcceptHandoff();
            await WaitFrames(4);
            if (!localBattle.IsRedActive || localBattle.CurrentPlayer != "Рэн" ||
                localBattle.ActivePlayerLabel != "Рэн выбирает")
                throw new InvalidOperationException("Local handoff did not show the second participant's name.");
            report.AppendLine($"LocalHandoffActive={localBattle.ActivePlayerLabel}");
            model.ReturnToMenu();
            await WaitFrames(5);
            if (model.CurrentScreen != AppScreen.MainMenu || model.HasBattle)
                throw new InvalidOperationException("Return to menu after local battle failed.");

            // Короткий локальный матч: проверяем автоматический переход к результатам,
            // реванш на той же сессии и отсутствие экрана передачи управления.
            await StartShortLocalAsync();
            await WaitUntil(() => model.CurrentScreen == AppScreen.Results, "автоматический экран результатов");
            await WaitFrames(4);
            await Task.Delay(150);
            await WaitFrames(2);
            if (model.Results is not { } drawResults || !drawResults.IsDraw || drawResults.IsTraining)
                throw new InvalidOperationException("Expected local draw results after timeout.");
            if (FocusedLabel() != "Реванш")
                throw new InvalidOperationException($"Unexpected results focus: {FocusedLabel()}.");
            report.AppendLine($"ResultsFocus={FocusedLabel()}");
            var replayButton = window.GetVisualDescendants().OfType<Button>()
                .FirstOrDefault(button => button.Name == "ReplayButton");
            if (replayButton is not { IsVisible: true } || !drawResults.CanReplay)
                throw new InvalidOperationException("Replay must be available for a complete local match recording.");
            report.AppendLine($"AutoResults={model.CurrentScreen} Draw={drawResults.IsDraw} Training={drawResults.IsTraining} CanReplay={drawResults.CanReplay}");
            await SaveSizesAsync(window, dir, "results_draw");

            Click("ReplayButton");
            await WaitFrames(4);
            await WaitUntil(() => model.CurrentScreen == AppScreen.Replay && model.Replay is not null, "открытие экрана повтора");
            if (model.Replay is not { } replay || replay.FrameCount <= 0)
                throw new InvalidOperationException("Replay did not open a recorded match.");
            report.AppendLine($"ReplayOpened=OK Frames={replay.FrameCount}");
            await SaveSizesAsync(window, dir, "replay");
            var playPause = window.GetVisualDescendants().OfType<Button>()
                .FirstOrDefault(button => button.Name == "PlayPauseButton");
            if (playPause is not { IsEffectivelyEnabled: true })
                throw new InvalidOperationException("Replay play/pause button is unavailable.");
            int replayStartFrame = replay.Frame;
            playPause.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            await Task.Delay(40);
            await WaitFrames(2);
            if (replay.Frame == replayStartFrame && replay.CanPlay)
                throw new InvalidOperationException("Replay did not start playing.");
            if (replay.IsPlaying)
            {
                playPause.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                await WaitFrames(2);
                if (replay.IsPlaying)
                    throw new InvalidOperationException("Replay did not pause.");
            }
            report.AppendLine($"ReplayPlayback=OK Frame={replay.Frame} Frames={replay.FrameCount} Speed={replay.SpeedIndex}");
            Click("BackButton");
            await WaitFrames(4);
            if (model.CurrentScreen != AppScreen.Results || model.Replay is not null)
                throw new InvalidOperationException("Replay did not return to results.");

            Click("MainMenuButton");
            await WaitFrames(5);
            if (model.CurrentScreen != AppScreen.MainMenu || model.HasBattle)
                throw new InvalidOperationException("Results -> main menu failed.");
            Shot(window, Path.Combine(dir, "menu_after_results_1280x720.png"));

            // Второй короткий матч нужен для визуальной проверки победного экрана:
            // бой заканчивается по времени, после чего подставляется снимок победы нокаутом.
            await StartShortLocalAsync();
            await WaitUntil(() => model.CurrentScreen == AppScreen.Results, "результаты перед проверкой победы");
            await WaitFrames(4);
            var finalSnapshot = model.Battle!.Snapshot;
            var victorySnapshot = finalSnapshot with
            {
                FrameIndex = 600,
                TurnIndex = 14,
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
            await SaveSizesAsync(window, dir, "results_victory");

            Click("RematchButton");
            await WaitFrames(6);
            if (model.CurrentScreen != AppScreen.Battle || model.Battle is not { Frame: 0, IsTraining: false } rematch ||
                rematch.PlayerOneName != "Ая" || rematch.PlayerTwoName != "Рэн" ||
                rematch.BlueFighter.Name != "Ая" || rematch.RedFighter.Name != "Рэн")
                throw new InvalidOperationException("Rematch did not restart the local session with consistent names.");
            report.AppendLine($"Rematch=OK Frame={rematch.Frame} Training={rematch.IsTraining} HUD={rematch.BlueFighter.Name}/{rematch.RedFighter.Name}");
            Shot(window, Path.Combine(dir, "battle_rematch_1280x720.png"));
            await SubmitWaitAsync(rematch);
            await WaitUntil(() => rematch.IsHandoff, "передача управления после реванша");
            if (rematch.HandoffMessage != "Передайте управление: Рэн")
                throw new InvalidOperationException("Rematch handoff lost participant names.");
            report.AppendLine($"RematchHandoff={rematch.HandoffMessage}");
            model.ReturnToMenu();
            await WaitFrames(5);

            // Длинные имена в HUD: проверяем и читаемость, и отсутствие переполнения на 1280 и 800.
            await OpenLocalSetupAsync();
            model.MatchSetup.PlayerOneName = LongOne;
            model.MatchSetup.PlayerTwoName = LongTwo;
            await WaitFrames(2);
            await window.StartLocalAsync(model.MatchSetup.BuildConfiguration(), timeLimitFrames: 6);
            await WaitFrames(5);
            if (model.Battle is not { } longBattle || longBattle.BlueFighter.Name != LongOne || longBattle.RedFighter.Name != LongTwo)
                throw new InvalidOperationException("Long participant names were not preserved in the HUD.");
            report.AppendLine($"LongNamesHud={longBattle.BlueFighter.Name}/{longBattle.RedFighter.Name}");
            await SaveSizesAsync(window, dir, "battle_long_names");
            await SubmitWaitAsync(longBattle);
            await WaitUntil(() => longBattle.IsHandoff, "передача управления с длинными именами");
            await WaitFrames(4);
            await Task.Delay(80);
            if (longBattle.HandoffMessage != $"Передайте управление: {LongTwo}")
                throw new InvalidOperationException("Long-name handoff message lost participant names.");
            report.AppendLine($"LongNamesHandoff={longBattle.HandoffMessage}");
            Shot(window, Path.Combine(dir, "battle_long_names_handoff_1280x720.png"));
            longBattle.AcceptHandoff();
            await WaitFrames(3);
            await SubmitWaitAsync(longBattle);
            await WaitUntil(() => model.CurrentScreen == AppScreen.Results, "результаты с длинными именами");
            await WaitFrames(4);
            await Task.Delay(100);
            if (model.Results is not { } longResults || longResults.PlayerOneName != LongOne || longResults.PlayerTwoName != LongTwo)
                throw new InvalidOperationException("Long participant names were not preserved in the results.");
            report.AppendLine($"LongNamesResults={longResults.PlayerOneName}/{longResults.PlayerTwoName}");
            await SaveSizesAsync(window, dir, "results_long_names");
            Click("RematchButton");
            await WaitFrames(6);
            if (model.CurrentScreen != AppScreen.Battle || model.Battle is not { Frame: 0, IsTraining: false } longRematch ||
                longRematch.PlayerOneName != LongOne || longRematch.PlayerTwoName != LongTwo ||
                longRematch.BlueFighter.Name != LongOne || longRematch.RedFighter.Name != LongTwo)
                throw new InvalidOperationException("Long participant names were not preserved after rematch.");
            report.AppendLine($"LongNamesRematch=OK Frame={longRematch.Frame} HUD={longRematch.BlueFighter.Name}/{longRematch.RedFighter.Name}");
            Shot(window, Path.Combine(dir, "battle_long_names_rematch_1280x720.png"));
            model.ReturnToMenu();
            await WaitFrames(5);

            Click("HowToPlayButton");
            await WaitFrames(4);
            await Task.Delay(150);
            await WaitFrames(2);
            if (model.CurrentScreen != AppScreen.HowToPlay)
                throw new InvalidOperationException("How-to-play screen did not open.");
            report.AppendLine($"HowToPlayFocus={FocusedLabel()}");
            if (FocusedLabel() == "none")
                throw new InvalidOperationException("How-to-play did not receive initial keyboard focus.");

            string[] sectionTitles =
            [
                "Основы", "Движение", "Атака и защита",
                "Ресурсы и механики", "Прогноз и повтор", "Управление"
            ];
            for (var index = 0; index < sectionTitles.Length; index++)
            {
                var title = sectionTitles[index];
                var sectionButton = FindAutomationButton(title);
                if (index > 0)
                {
                    sectionButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    await WaitFrames(3);
                }
                sectionButton.Focus(NavigationMethod.Tab);
                await WaitFrames(2);
                if (model.HowToPlay.SelectedIndex != index ||
                    model.HowToPlay.SelectedSectionHeading != title)
                    throw new InvalidOperationException($"Guide section '{title}' did not open (index={model.HowToPlay.SelectedIndex}).");
                await SaveSizesAsync(window, dir, $"how_to_play_section{index + 1}");
            }

            ClickAutomation("Ресурсы и механики");
            await WaitFrames(4);
            var topicScroll = window.GetVisualDescendants().OfType<ScrollViewer>()
                .FirstOrDefault(scroll => scroll.Name == "TopicScroll");
            if (topicScroll is null || topicScroll.Extent.Height <= topicScroll.Viewport.Height)
                throw new InvalidOperationException("Long guide section is not scrollable.");
            topicScroll.Offset = new Vector(0, 260);
            await WaitFrames(3);
            Shot(window, Path.Combine(dir, "how_to_play_section4_scrolled_1280x720.png"));
            var guideScrollBar = window.GetVisualDescendants().OfType<ScrollBar>()
                .FirstOrDefault(bar => bar.Name == "GuideScrollBar");
            if (guideScrollBar is not { IsVisible: true })
                throw new InvalidOperationException("Guide scrollbar is not visible for the long section.");
            report.AppendLine($"HowToPlayLongSection=OK Scroll=present Scrollbar=visible Max={guideScrollBar.Maximum:F0}");
            FindAutomationButton("Управление").Focus(NavigationMethod.Tab);
            await WaitFrames(3);
            if (model.HowToPlay.SelectedIndex != 3)
                throw new InvalidOperationException("Focusing a non-selected guide section changed the selection.");
            report.AppendLine($"HowToPlayFocusOther={FocusedLabel()} Selected={model.HowToPlay.SelectedIndex}");
            Shot(window, Path.Combine(dir, "how_to_play_focus_other_1280x720.png"));
            Click("BackButton");
            await WaitFrames(4);
            if (model.CurrentScreen != AppScreen.MainMenu)
                throw new InvalidOperationException("Back from how-to-play did not return to menu.");

            Click("HostMatchButton");
            await WaitFrames(4);
            await Task.Delay(150);
            await WaitFrames(2);
            if (model.CurrentScreen != AppScreen.LanHost || !model.LanHostSetup.CanStart)
                throw new InvalidOperationException("LAN host screen did not open with an attached connector.");
            if (FocusedLabel() == "Имя бойца")
                throw new InvalidOperationException("LAN host must not focus a field on open.");
            var startLan = window.GetVisualDescendants().OfType<Button>()
                .FirstOrDefault(button => button.Name == "StartLanButton");
            if (startLan is not null)
                throw new InvalidOperationException("Legacy StartLanButton should be replaced by PrimaryButton.");
            var primaryLan = window.GetVisualDescendants().OfType<Button>()
                .FirstOrDefault(button => button.Name == "PrimaryButton");
            if (primaryLan is not { IsEffectivelyEnabled: true })
                throw new InvalidOperationException("LAN primary action must be enabled with a valid host name and connector.");
            report.AppendLine($"LanHost=OK LocalAddresses={model.LanHostSetup.LocalAddresses.Count} CanStart={model.LanHostSetup.CanStart}");
            await SaveSizesAsync(window, dir, "lan_host");
            model.LanHostSetup.PlayerName = LongOne;
            await WaitFrames(3);
            await SaveSizesAsync(window, dir, "lan_host_long_name");
            model.LanHostSetup.PlayerName = "Игрок 1";
            await WaitFrames(2);
            Click("BackButton");
            await WaitFrames(4);

            Click("JoinMatchButton");
            await WaitFrames(4);
            await Task.Delay(150);
            await WaitFrames(2);
            if (model.CurrentScreen != AppScreen.LanJoin || model.LanJoinSetup.CanStart)
                throw new InvalidOperationException("LAN join screen did not open without an attached connector.");
            if (FocusedLabel() == "Имя бойца")
                throw new InvalidOperationException("LAN join must not focus a field on open.");
            if (model.LanJoinSetup.ShowAddressError)
                throw new InvalidOperationException("LAN join must not show an empty-address error on open.");
            await SaveSizesAsync(window, dir, "lan_join");
            model.LanJoinSetup.PlayerName = LongTwo;
            await WaitFrames(3);
            await SaveSizesAsync(window, dir, "lan_join_long_name");
            model.LanJoinSetup.PlayerName = "Игрок 2";
            model.LanJoinSetup.HostAddress = "999.1.1.1";
            await WaitFrames(3);
            if (!model.LanJoinSetup.ShowAddressError || model.LanJoinSetup.CanStart)
                throw new InvalidOperationException("LAN join did not validate the IPv4 address.");
            report.AppendLine($"LanJoinValidation={model.LanJoinSetup.AddressError}");
            await SaveSizesAsync(window, dir, "lan_join_invalid");

            // Сетевые состояния ожидания, подключения и ошибки через публичный контракт коннектора.
            var lanView = window.GetVisualDescendants().OfType<LanSetupView>().Single();
            var originalJoinSetup = model.LanJoinSetup;

            var hostWaiting = new LanSetupViewModel(LanSetupMode.Host, new PendingConnector());
            lanView.DataContext = hostWaiting;
            await WaitFrames(3);
            var waitingTask = hostWaiting.SubmitPrimaryAsync();
            await WaitFrames(3);
            if (!hostWaiting.IsWaitingForOpponent || hostWaiting.CanGoBack ||
                hostWaiting.PrimaryActionLabel != "Отменить")
                throw new InvalidOperationException("LAN host waiting state did not become active.");
            await SaveSizesAsync(window, dir, "lan_host_waiting");
            hostWaiting.CancelConnection();
            await waitingTask;

            var hostFailed = new LanSetupViewModel(LanSetupMode.Host, new FailingConnector());
            lanView.DataContext = hostFailed;
            await WaitFrames(3);
            await hostFailed.SubmitPrimaryAsync();
            if (!hostFailed.IsFailed || string.IsNullOrWhiteSpace(hostFailed.ErrorDetail))
                throw new InvalidOperationException("LAN host failure state did not become active.");
            await SaveSizesAsync(window, dir, "lan_host_failed");

            var joinConnecting = new LanSetupViewModel(LanSetupMode.Join, new PendingConnector());
            joinConnecting.HostAddress = "192.168.1.10";
            lanView.DataContext = joinConnecting;
            await WaitFrames(3);
            var connectingTask = joinConnecting.SubmitPrimaryAsync();
            await WaitFrames(3);
            if (!joinConnecting.IsConnecting || joinConnecting.CanGoBack ||
                joinConnecting.PrimaryActionLabel != "Отменить")
                throw new InvalidOperationException("LAN join connecting state did not become active.");
            await SaveSizesAsync(window, dir, "lan_join_connecting");
            joinConnecting.CancelConnection();
            await connectingTask;

            var joinFailed = new LanSetupViewModel(LanSetupMode.Join, new FailingConnector());
            joinFailed.HostAddress = "192.168.1.10";
            lanView.DataContext = joinFailed;
            await WaitFrames(3);
            await joinFailed.SubmitPrimaryAsync();
            if (!joinFailed.IsFailed || string.IsNullOrWhiteSpace(joinFailed.ErrorDetail))
                throw new InvalidOperationException("LAN join failure state did not become active.");
            await SaveSizesAsync(window, dir, "lan_join_failed");
            report.AppendLine("LanStates=Waiting,Connecting,Failed=OK");

            lanView.DataContext = originalJoinSetup;
            await WaitFrames(3);
            Click("BackButton");
            await WaitFrames(4);
            if (model.CurrentScreen != AppScreen.MainMenu)
                throw new InvalidOperationException("LAN screen back navigation failed.");

            Click("ExitButton");
            await WaitFrames(3);
            var confirm = window.FindControl<Control>("ConfirmNavigation");
            if (confirm is not { IsVisible: true } || model.CurrentScreen != AppScreen.MainMenu)
                throw new InvalidOperationException("Exit confirmation did not open over the main menu.");
            await SaveSizesAsync(window, dir, "menu_exit_confirm");
            Click("CancelNavigation");
            await WaitFrames(3);
            if (confirm.IsVisible)
                throw new InvalidOperationException("Exit confirmation did not close.");
            report.AppendLine("MenuExitConfirm=OK");

            report.AppendLine($"SetupAssetDecodes={MatchSetupAssets.DecodeCount}");
            if (MatchSetupAssets.DecodeCount != 7)
                throw new InvalidOperationException(
                    $"Setup textures were decoded {MatchSetupAssets.DecodeCount} times; expected exactly 7 (one per asset).");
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
            (1920, 1080, "1920x1080"),
            (1280, 720, "1280x720"),
            (1024, 768, "1024x768"),
            (800, 600, "800x600")
        ];

        foreach (var (width, height, label) in sizes)
        {
            await CaptureAtSizeAsync(window, width, height, Path.Combine(dir, $"{prefix}_{label}.png"));
        }

        await ResizeAndWait(window, 1280, 720);
    }

    private static async Task CaptureAtSizeAsync(Window window, int width, int height, string path)
    {
        await ResizeAndWait(window, width, height);
        await WaitFrames(2);
        if (Math.Abs(window.Bounds.Width - width) < 0.5 &&
            Math.Abs(window.Bounds.Height - height) < 0.5)
        {
            Shot(window, path);
            return;
        }

        // Рабочий стол может быть меньше 1920×1080 в логических пикселях (масштаб 125%):
        // раскладываем корневое содержимое в точном целевом размере и рендерим его напрямую.
        if (window.Content is not Control content)
            throw new InvalidOperationException("Window content is missing.");

        var previousWidth = content.Width;
        var previousHeight = content.Height;
        try
        {
            content.Width = width;
            content.Height = height;
            content.Measure(new Size(width, height));
            content.Arrange(new Rect(0, 0, width, height));
            content.UpdateLayout();
            await WaitFrames(1);
            content.Measure(new Size(width, height));
            content.Arrange(new Rect(0, 0, width, height));
            content.UpdateLayout();
            Shot(content, path);
        }
        finally
        {
            content.Width = previousWidth;
            content.Height = previousHeight;
            content.InvalidateMeasure();
            content.InvalidateArrange();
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

    private static bool TrySetPseudoClass(Control control, string pseudoClass, bool value)
    {
        try
        {
            var property = typeof(StyledElement).GetProperty("PseudoClasses",
                BindingFlags.Instance | BindingFlags.NonPublic);
            var collection = property?.GetValue(control);
            if (collection is null)
                return false;

            // Set() — extension-метод над IPseudoClasses; вызываем Add/Remove напрямую.
            var pseudoInterface = collection.GetType().GetInterfaces()
                .FirstOrDefault(type => type.Name == "IPseudoClasses");
            var method = pseudoInterface?.GetMethod(value ? "Add" : "Remove", [typeof(string)]);
            if (method is null)
                return false;

            method.Invoke(collection, [pseudoClass]);
            return true;
        }
        catch (Exception)
        {
            return false;
        }
    }

    private static async Task WaitFrames(int count)
    {
        for (var i = 0; i < count; i++)
            await Dispatcher.UIThread.InvokeAsync(() => { }, DispatcherPriority.Render);
    }

    private sealed class PendingConnector : ILanMatchConnector
    {
        private readonly TaskCompletionSource _pending =
            new(TaskCreationOptions.RunContinuationsAsynchronously);

        public Task ConnectAsync(LanEndpointSettings settings, CancellationToken cancellationToken) =>
            _pending.Task.WaitAsync(cancellationToken);
    }

    private sealed class FailingConnector : ILanMatchConnector
    {
        public Task ConnectAsync(LanEndpointSettings settings, CancellationToken cancellationToken) =>
            Task.FromException(new LanConnectionException("Не удалось установить соединение. Проверьте адрес и порт."));
    }
}
