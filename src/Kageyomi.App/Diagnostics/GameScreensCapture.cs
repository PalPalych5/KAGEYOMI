using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media.Imaging;
using Avalonia.Styling;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Kageyomi.App.Models;
using Kageyomi.App.ViewModels;
using Kageyomi.App.Views;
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
            Shot(window, Path.Combine(dir, "menu_1280x720.png"));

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
            if (model.MatchSetup.PlayerOneName.Length <= 20 || !model.MatchSetup.CanStart ||
                model.MatchSetup.ValidationMessage is not null)
                throw new InvalidOperationException("Имя длиннее 20 символов получило искусственное ограничение.");
            Shot(window, Path.Combine(dir, "local_setup_long_name_21_1280x720.png"));
            report.AppendLine($"LongName21Accepted=OK Length={model.MatchSetup.PlayerOneName.Length} Validation={model.MatchSetup.ValidationMessage ?? "none"}");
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
            Shot(window, Path.Combine(dir, "battle_local_1280x720.png"));

            await SubmitWaitAsync(localBattle);
            await WaitUntil(() => localBattle.IsHandoff, "передача управления в локальном матче");
            await WaitFrames(4);
            await Task.Delay(100);
            if (localBattle.HandoffMessage != "Передайте управление: Рэн")
                throw new InvalidOperationException($"Unexpected handoff message: {localBattle.HandoffMessage}");
            report.AppendLine($"LocalHandoff={localBattle.HandoffMessage}");
            Shot(window, Path.Combine(dir, "battle_local_handoff_1280x720.png"));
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
            if (replayButton is { IsVisible: true })
                throw new InvalidOperationException("Replay must stay hidden until PR #53 is integrated.");
            report.AppendLine($"AutoResults={model.CurrentScreen} Draw={drawResults.IsDraw} Training={drawResults.IsTraining}");
            Shot(window, Path.Combine(dir, "results_draw_1280x720.png"));
            await SaveSizesAsync(window, dir, "results_draw");
            await ResizeAndWait(window, 1280, 720);

            Click("MainMenuButton");
            await WaitFrames(5);
            if (model.CurrentScreen != AppScreen.MainMenu || model.HasBattle)
                throw new InvalidOperationException("Results -> main menu failed.");
            Shot(window, Path.Combine(dir, "menu_after_results_1280x720.png"));

            // Второй короткий матч нужен только для визуальной проверки победного экрана:
            // на текущей develop атаки ещё не подключены, поэтому бой заканчивается по времени.
            await StartShortLocalAsync();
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
            await ResizeAndWait(window, 1024, 768);
            await WaitFrames(2);
            Shot(window, Path.Combine(dir, "results_victory_1024x768.png"));
            await ResizeAndWait(window, 1366, 768);
            await WaitFrames(2);
            Shot(window, Path.Combine(dir, "results_victory_1366x768.png"));
            await ResizeAndWait(window, 1280, 720);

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
            Shot(window, Path.Combine(dir, "battle_long_names_1280x720.png"));
            await ResizeAndWait(window, 800, 600);
            await WaitFrames(3);
            Shot(window, Path.Combine(dir, "battle_long_names_800x600.png"));
            await ResizeAndWait(window, 1280, 720);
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
            Shot(window, Path.Combine(dir, "results_long_names_1280x720.png"));
            await ResizeAndWait(window, 800, 600);
            await WaitFrames(3);
            Shot(window, Path.Combine(dir, "results_long_names_800x600.png"));
            await ResizeAndWait(window, 1280, 720);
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
            FindAutomationButton("Движение").Focus(NavigationMethod.Tab);
            await WaitFrames(2);
            report.AppendLine($"HowToPlaySection={model.HowToPlay.SelectedIndex}");
            Shot(window, Path.Combine(dir, "how_to_play_section2_1280x720.png"));

            ClickAutomation("Ресурсы и продвинутые механики");
            await WaitFrames(4);
            FindAutomationButton("Ресурсы и продвинутые механики").Focus(NavigationMethod.Tab);
            await WaitFrames(2);
            if (model.HowToPlay.SelectedIndex != 3)
                throw new InvalidOperationException("Long-titled guide section did not open.");
            Shot(window, Path.Combine(dir, "how_to_play_section4_1280x720.png"));
            await ResizeAndWait(window, 800, 600);
            await WaitFrames(2);
            Shot(window, Path.Combine(dir, "how_to_play_section4_800x600.png"));
            await ResizeAndWait(window, 1280, 720);
            var topicScroll = window.GetVisualDescendants().OfType<ScrollViewer>()
                .FirstOrDefault(scroll => scroll.Name == "TopicScroll");
            if (topicScroll is not null)
            {
                topicScroll.Offset = new Vector(0, 260);
                await WaitFrames(3);
                Shot(window, Path.Combine(dir, "how_to_play_section4_scrolled_1280x720.png"));
            }
            report.AppendLine($"HowToPlayLongSection=OK Scroll={(topicScroll is not null ? "present" : "none")}");
            FindAutomationButton("Управление").Focus(NavigationMethod.Tab);
            await WaitFrames(3);
            if (model.HowToPlay.SelectedIndex != 3)
                throw new InvalidOperationException("Focusing a non-selected guide section changed the selection.");
            report.AppendLine($"HowToPlayFocusOther={FocusedLabel()} Selected={model.HowToPlay.SelectedIndex}");
            Shot(window, Path.Combine(dir, "how_to_play_focus_other_1280x720.png"));
            Click("BackFromHowToPlay");
            await WaitFrames(4);
            if (model.CurrentScreen != AppScreen.MainMenu)
                throw new InvalidOperationException("Back from how-to-play did not return to menu.");

            Click("HostMatchButton");
            await WaitFrames(4);
            await Task.Delay(150);
            await WaitFrames(2);
            if (model.CurrentScreen != AppScreen.LanHost || model.LanHostSetup.CanStart)
                throw new InvalidOperationException("LAN host screen did not open without an attached connector.");
            if (FocusedLabel() == "Имя бойца")
                throw new InvalidOperationException("LAN host must not focus a field on open.");
            var startLan = window.GetVisualDescendants().OfType<Button>()
                .FirstOrDefault(button => button.Name == "StartLanButton");
            if (startLan is not null)
                throw new InvalidOperationException("Legacy StartLanButton should be replaced by PrimaryButton.");
            var primaryLan = window.GetVisualDescendants().OfType<Button>()
                .FirstOrDefault(button => button.Name == "PrimaryButton");
            if (primaryLan is not { IsEffectivelyEnabled: false })
                throw new InvalidOperationException("LAN primary action must be disabled without a connector.");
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
            if (model.CurrentScreen != AppScreen.LanJoin || model.LanJoinSetup.CanStart)
                throw new InvalidOperationException("LAN join screen did not open without an attached connector.");
            if (FocusedLabel() == "Имя бойца")
                throw new InvalidOperationException("LAN join must not focus a field on open.");
            if (model.LanJoinSetup.ShowAddressError)
                throw new InvalidOperationException("LAN join must not show an empty-address error on open.");
            Shot(window, Path.Combine(dir, "lan_join_1280x720.png"));
            await ResizeAndWait(window, 800, 600);
            await WaitFrames(2);
            Shot(window, Path.Combine(dir, "lan_join_800x600.png"));
            await ResizeAndWait(window, 1280, 720);
            model.LanJoinSetup.HostAddress = "999.1.1.1";
            await WaitFrames(3);
            if (!model.LanJoinSetup.ShowAddressError || model.LanJoinSetup.CanStart)
                throw new InvalidOperationException("LAN join did not validate the IPv4 address.");
            report.AppendLine($"LanJoinValidation={model.LanJoinSetup.AddressError}");
            Shot(window, Path.Combine(dir, "lan_join_invalid_1280x720.png"));
            await ResizeAndWait(window, 800, 600);
            await WaitFrames(2);
            Shot(window, Path.Combine(dir, "lan_join_invalid_800x600.png"));
            await ResizeAndWait(window, 1280, 720);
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

            report.AppendLine($"SetupAssetDecodes={MatchSetupAssets.DecodeCount}");
            if (MatchSetupAssets.DecodeCount != 5)
                throw new InvalidOperationException(
                    $"Setup textures were decoded {MatchSetupAssets.DecodeCount} times; expected exactly 5 (one per asset).");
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
}
