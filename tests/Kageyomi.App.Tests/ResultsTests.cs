using System;
using System.IO;
using System.Linq;
using System.Reflection;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Kageyomi.App.Models;
using Kageyomi.App.ViewModels;
using Kageyomi.App.Views.Screens;
using Kageyomi.Core;
using Xunit;

namespace Kageyomi.App.Tests;

public sealed class ResultsTests
{
    private static string FindRepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "KAGEYOMI.slnx")))
            dir = dir.Parent;
        return dir?.FullName ?? throw new DirectoryNotFoundException("Repository root not found.");
    }

    /// <summary>
    /// Финальный снимок через Core-маппер: нокаут и ничья пока не рассчитываются текущим
    /// SimulationEngine, поэтому состояние финального кадра задаётся явно, а снимок
    /// формируется тем же SnapshotMapper, что и в реальном матче.
    /// </summary>
    private static FrameSnapshot CreateFinalSnapshot(
        MatchOutcome outcome,
        int playerOneHealth = 100,
        int playerTwoHealth = 100,
        int playerOneMaxHealth = 100,
        int playerTwoMaxHealth = 100,
        int frames = 0,
        int turns = 1)
    {
        var state = new GameState
        {
            FrameIndex = frames,
            TurnIndex = turns,
            RemainingMatchFrames = Math.Max(0, SimulationConstants.DefaultMatchTimeLimitFrames - frames),
            MatchStatus = MatchStatus.Finished,
            Outcome = outcome,
            Player1 = new FighterState
            {
                Id = PlayerId.Player1,
                Health = playerOneHealth,
                MaxHealth = playerOneMaxHealth
            },
            Player2 = new FighterState
            {
                Id = PlayerId.Player2,
                Health = playerTwoHealth,
                MaxHealth = playerTwoMaxHealth
            }
        };

        return SnapshotMapper.CreateSnapshot(state);
    }

    /// <summary>
    /// Реальный таймаут через Core: оба бойца ждут, лимит матча истекает, исход
    /// (победа по здоровью или ничья) вычисляет SimulationEngine.
    /// </summary>
    private static FrameSnapshot SimulateTimeout(int timeLimitFrames, int playerOneHealth, int playerTwoHealth)
    {
        var engine = new SimulationEngine();
        var state = engine.CreateInitialState(timeLimitFrames);
        state.Player1.Health = playerOneHealth;
        state.Player2.Health = playerTwoHealth;

        SimulationResult? result = null;
        var turnsPlayed = 0;
        while (state.MatchStatus != MatchStatus.Finished && turnsPlayed++ < 64)
        {
            result = engine.ApplyChoicesAndSimulate(state, new[]
            {
                new PlayerChoice(PlayerId.Player1, DecisionChoice.StartMove("wait")),
                new PlayerChoice(PlayerId.Player2, DecisionChoice.StartMove("wait"))
            });
            state = result.State;
            Assert.True(result.FrameSnapshots.Count > 0);
        }

        Assert.True(turnsPlayed <= 64, "Таймаут не наступил за разумное число ходов.");
        Assert.NotNull(result);
        Assert.Equal(SimulationStopReason.MatchFinished, result!.StopReason);
        var final = result.FrameSnapshots[^1];
        Assert.Equal(MatchStatus.Finished, final.MatchStatus);
        return final;
    }

    [Fact]
    public void KnockoutWinForPlayerOneBuildsVictorySummary()
    {
        var snapshot = CreateFinalSnapshot(
            MatchOutcome.Knockout(PlayerId.Player1),
            playerOneHealth: 72,
            playerTwoHealth: 0,
            frames: 720,
            turns: 5);

        var vm = new ResultsViewModel(snapshot, "Александр", "Самурай");

        Assert.Equal(MatchResultOutcome.PlayerOneWin, vm.Outcome);
        Assert.Equal(MatchResultReason.Knockout, vm.Reason);
        Assert.Equal("Победа", vm.OutcomeTitle);
        Assert.Equal("Победитель — Александр", vm.OutcomeLine);
        Assert.Equal(vm.OutcomeLine, vm.OutcomeSubtitle);
        Assert.Equal("Нокаут", vm.ReasonText);
        Assert.Equal("Александр", vm.PlayerOneName);
        Assert.Equal("Самурай", vm.PlayerTwoName);
        Assert.Equal("72 / 100", vm.PlayerOneHealth);
        Assert.Equal("0 / 100", vm.PlayerTwoHealth);
        Assert.Equal("28", vm.PlayerOneDamage);
        Assert.Equal("100", vm.PlayerTwoDamage);
        Assert.True(vm.PlayerOneWon);
        Assert.False(vm.PlayerTwoWon);
        Assert.False(vm.IsDraw);
        Assert.Equal(PlayerId.Player1, vm.Summary.Winner);
        Assert.Equal("Александр", vm.WinnerName);
        Assert.Equal("Локальный матч", vm.Eyebrow);
        Assert.False(vm.IsTraining);
        Assert.False(vm.CanReplay);
    }

    [Fact]
    public void KnockoutWinForPlayerTwoNamesTheSecondFighter()
    {
        var snapshot = CreateFinalSnapshot(
            MatchOutcome.Knockout(PlayerId.Player2),
            playerOneHealth: 0,
            playerTwoHealth: 37,
            frames: 300,
            turns: 4);

        var vm = new ResultsViewModel(snapshot, "Александр", "Самурай");

        Assert.Equal(MatchResultOutcome.PlayerTwoWin, vm.Outcome);
        Assert.Equal(MatchResultReason.Knockout, vm.Reason);
        Assert.Equal("Победа", vm.OutcomeTitle);
        Assert.Equal("Победитель — Самурай", vm.OutcomeLine);
        Assert.Equal("Нокаут", vm.ReasonText);
        Assert.Equal("0 / 100", vm.PlayerOneHealth);
        Assert.Equal("37 / 100", vm.PlayerTwoHealth);
        Assert.Equal("100", vm.PlayerOneDamage);
        Assert.Equal("63", vm.PlayerTwoDamage);
        Assert.False(vm.PlayerOneWon);
        Assert.True(vm.PlayerTwoWon);
        Assert.False(vm.IsDraw);
        Assert.Equal(PlayerId.Player2, vm.Summary.Winner);
        Assert.Equal("Самурай", vm.WinnerName);
    }

    [Fact]
    public void TimeoutWinUsesRealFinalSnapshotFromSimulationEngine()
    {
        var snapshot = SimulateTimeout(timeLimitFrames: 6, playerOneHealth: 72, playerTwoHealth: 55);
        Assert.Equal(MatchOutcomeType.TimeoutWin, snapshot.Outcome.Type);
        Assert.Equal(PlayerId.Player1, snapshot.Outcome.Winner);

        var vm = new ResultsViewModel(snapshot, "Александр", "Самурай");

        Assert.Equal(MatchResultOutcome.PlayerOneWin, vm.Outcome);
        Assert.Equal(MatchResultReason.Timeout, vm.Reason);
        Assert.Equal("Победа", vm.OutcomeTitle);
        Assert.Equal("Победитель — Александр", vm.OutcomeLine);
        Assert.Equal("Время вышло", vm.ReasonText);
        Assert.Equal("72 / 100", vm.PlayerOneHealth);
        Assert.Equal("55 / 100", vm.PlayerTwoHealth);
        Assert.Equal("28", vm.PlayerOneDamage);
        Assert.Equal("45", vm.PlayerTwoDamage);
        Assert.Equal(6, vm.Frames);
        Assert.Equal(1, vm.Turns);
        Assert.Equal("0,1 с", vm.TimeValue);
        Assert.Equal("Ходов: 1", vm.TurnsLabel);
        Assert.Equal("Кадров: 6", vm.FramesLabel);
        Assert.Equal("Длительность: 0,1 с", vm.TimeLabel);
    }

    [Fact]
    public void DrawAtTimeoutHasNoWinnerAndShowsEqualForces()
    {
        var snapshot = SimulateTimeout(timeLimitFrames: 30, playerOneHealth: 40, playerTwoHealth: 40);
        Assert.Equal(MatchOutcomeType.Draw, snapshot.Outcome.Type);
        Assert.Null(snapshot.Outcome.Winner);

        var vm = new ResultsViewModel(snapshot, "Анна", "Борис");

        Assert.Equal(MatchResultOutcome.Draw, vm.Outcome);
        Assert.Equal(MatchResultReason.Draw, vm.Reason);
        Assert.Equal("Ничья", vm.OutcomeTitle);
        Assert.Equal("Силы равны", vm.OutcomeLine);
        Assert.Equal("Ничья по времени", vm.ReasonText);
        Assert.True(vm.IsDraw);
        Assert.False(vm.PlayerOneWon);
        Assert.False(vm.PlayerTwoWon);
        Assert.Null(vm.WinnerName);
        Assert.Equal("40 / 100", vm.PlayerOneHealth);
        Assert.Equal("40 / 100", vm.PlayerTwoHealth);
        Assert.Equal("60", vm.PlayerOneDamage);
        Assert.Equal("60", vm.PlayerTwoDamage);
        Assert.Equal("Ходов: 5", vm.TurnsLabel);
        Assert.Equal("Кадров: 30", vm.FramesLabel);
        Assert.Equal("Длительность: 0,5 с", vm.TimeLabel);
        Assert.DoesNotContain("Победитель", vm.OutcomeLine);
    }

    [Fact]
    public void HealthDamageTimeFramesAndTurnsComeFromFinalSnapshot()
    {
        var snapshot = CreateFinalSnapshot(
            MatchOutcome.TimeoutWin(PlayerId.Player1),
            playerOneHealth: 90,
            playerTwoHealth: 64,
            playerOneMaxHealth: 120,
            playerTwoMaxHealth: 100,
            frames: 1234,
            turns: 7);

        var vm = new ResultsViewModel(snapshot, "Анна", "Борис");

        // Здоровье и урон — из снимка, максимум берётся у каждого бойца свой.
        Assert.Equal("90 / 120", vm.PlayerOneHealth);
        Assert.Equal("64 / 100", vm.PlayerTwoHealth);
        Assert.Equal("30", vm.PlayerOneDamage);
        Assert.Equal("36", vm.PlayerTwoDamage);
        Assert.Equal(90, vm.PlayerOneHealthValue);
        Assert.Equal(64, vm.PlayerTwoHealthValue);
        Assert.Equal(120, vm.PlayerOneMaxHealthValue);
        Assert.Equal(100, vm.PlayerTwoMaxHealthValue);
        Assert.Equal(30, vm.PlayerOneDamageValue);
        Assert.Equal(36, vm.PlayerTwoDamageValue);
        Assert.Equal(0.75, vm.PlayerOneHealthFraction, 6);
        Assert.Equal(0.64, vm.PlayerTwoHealthFraction, 6);

        // Длительность: FrameIndex / 60; ходы: TurnIndex; кадры: FrameIndex.
        Assert.Equal(1234, vm.Frames);
        Assert.Equal(7, vm.Turns);
        Assert.Equal(1234 / 60.0, vm.DurationSeconds, 6);
        Assert.Equal("1234", vm.FramesValue);
        Assert.Equal("7", vm.TurnsValue);
        Assert.Equal("20,6 с", vm.TimeValue);
        Assert.Equal("Ходов: 7", vm.TurnsLabel);
        Assert.Equal("Кадров: 1234", vm.FramesLabel);
        Assert.Equal("Длительность: 20,6 с", vm.TimeLabel);
    }

    [Theory]
    [InlineData(0, "0,0 с")]
    [InlineData(30, "0,5 с")]
    [InlineData(45, "0,8 с")]
    [InlineData(60, "1,0 с")]
    [InlineData(2700, "45,0 с")]
    public void DurationIsFormattedFromFramesAtSixtyPerSecond(int frames, string expected)
    {
        var snapshot = CreateFinalSnapshot(
            MatchOutcome.TimeoutWin(PlayerId.Player1),
            playerOneHealth: 50,
            playerTwoHealth: 40,
            frames: frames,
            turns: 3);

        var vm = new ResultsViewModel(snapshot, "Анна", "Борис");

        Assert.Equal(frames / 60.0, vm.DurationSeconds, 6);
        Assert.Equal(expected, vm.TimeValue);
        Assert.Equal($"Длительность: {expected}", vm.TimeLabel);
    }

    [Fact]
    public void EmptyOrWhitespaceNamesFallBackToDefaultPlayerNames()
    {
        var snapshot = CreateFinalSnapshot(
            MatchOutcome.Knockout(PlayerId.Player2),
            playerOneHealth: 0,
            playerTwoHealth: 15);

        var blanks = new ResultsViewModel(snapshot, "", "   ");
        Assert.Equal("Игрок 1", blanks.PlayerOneName);
        Assert.Equal("Игрок 2", blanks.PlayerTwoName);
        Assert.Equal("Победитель — Игрок 2", blanks.OutcomeLine);
        Assert.Equal("Игрок 2", blanks.WinnerName);

        // Non-nullable параметры могут прийти null из внешнего кода — экран не должен падать.
        var nulls = new ResultsViewModel(snapshot, null!, null!);
        Assert.Equal("Игрок 1", nulls.PlayerOneName);
        Assert.Equal("Игрок 2", nulls.PlayerTwoName);
        Assert.Equal("Победитель — Игрок 2", nulls.OutcomeLine);

        var padded = new ResultsViewModel(snapshot, "  Анна  ", " Борис ");
        Assert.Equal("Анна", padded.PlayerOneName);
        Assert.Equal("Борис", padded.PlayerTwoName);
        Assert.Equal("Победитель — Борис", padded.OutcomeLine);
    }

    [Fact]
    public void TrainingFlagChangesOnlyTheEyebrow()
    {
        var snapshot = CreateFinalSnapshot(
            MatchOutcome.TimeoutWin(PlayerId.Player2),
            playerOneHealth: 55,
            playerTwoHealth: 72);

        var local = new ResultsViewModel(snapshot, "Анна", "Борис");
        var training = new ResultsViewModel(snapshot, "Анна", "Борис", isTraining: true);

        Assert.False(local.IsTraining);
        Assert.Equal("Локальный матч", local.Eyebrow);
        Assert.True(training.IsTraining);
        Assert.Equal("Тренировка", training.Eyebrow);

        Assert.Equal(local.Outcome, training.Outcome);
        Assert.Equal(local.OutcomeTitle, training.OutcomeTitle);
        Assert.Equal(local.OutcomeLine, training.OutcomeLine);
        Assert.Equal(local.ReasonText, training.ReasonText);
        Assert.Equal(local.TimeLabel, training.TimeLabel);
        Assert.Equal(local.PlayerOneHealth, training.PlayerOneHealth);
    }

    [Fact]
    public void CanReplayIsOptInAndIndependentOfSummary()
    {
        var snapshot = CreateFinalSnapshot(
            MatchOutcome.Knockout(PlayerId.Player1),
            playerOneHealth: 72,
            playerTwoHealth: 0);

        var withoutReplay = new ResultsViewModel(snapshot, "Анна", "Борис");
        var withReplay = new ResultsViewModel(snapshot, "Анна", "Борис", canReplay: true);

        Assert.False(withoutReplay.CanReplay);
        Assert.True(withReplay.CanReplay);
        Assert.Equal(withoutReplay.Eyebrow, withReplay.Eyebrow);
        Assert.Equal(withoutReplay.OutcomeLine, withReplay.OutcomeLine);
        Assert.Equal(withoutReplay.ResultStats.Count, withReplay.ResultStats.Count);
    }

    [Fact]
    public void ResultStatsContainOnlySnapshotBackedValues()
    {
        var snapshot = CreateFinalSnapshot(
            MatchOutcome.TimeoutWin(PlayerId.Player1),
            playerOneHealth: 72,
            playerTwoHealth: 55,
            frames: 2700,
            turns: 12);

        var vm = new ResultsViewModel(snapshot, "Анна", "Борис");

        Assert.Equal(3, vm.ResultStats.Count);
        Assert.Collection(
            vm.ResultStats,
            stat =>
            {
                Assert.Equal("Ходов", stat.Label);
                Assert.Equal("12", stat.Value);
                Assert.Equal("Ходов: 12", stat.Text);
            },
            stat =>
            {
                Assert.Equal("Кадров", stat.Label);
                Assert.Equal("2700", stat.Value);
                Assert.Equal("Кадров: 2700", stat.Text);
            },
            stat =>
            {
                Assert.Equal("Длительность", stat.Label);
                Assert.Equal("45,0 с", stat.Value);
                Assert.Equal("Длительность: 45,0 с", stat.Text);
            });

        // Никаких «макс. комбо» и прочих величин, которых нет в FrameSnapshot.
        Assert.DoesNotContain(vm.ResultStats, stat => stat.Label.Contains("комбо", StringComparison.OrdinalIgnoreCase));
        Assert.Equal(vm.ResultStats.Count, vm.Summary.ResultStats.Count);
    }

    [Fact]
    public void MissingOutcomeOrWinnerIsRejectedInsteadOfShowingWrongResult()
    {
        var unfinished = CreateFinalSnapshot(MatchOutcome.None, frames: 60);
        var missingOutcome = Assert.Throws<ArgumentException>(() => new ResultsViewModel(unfinished, "Анна", "Борис"));
        Assert.Contains("исхода", missingOutcome.Message, StringComparison.OrdinalIgnoreCase);

        var winnerless = CreateFinalSnapshot(
            new MatchOutcome(MatchOutcomeType.Knockout, null),
            playerOneHealth: 0,
            playerTwoHealth: 0);
        var missingWinner = Assert.Throws<ArgumentException>(() => new ResultsViewModel(winnerless, "Анна", "Борис"));
        Assert.Contains("победител", missingWinner.Message, StringComparison.OrdinalIgnoreCase);

        Assert.Throws<ArgumentNullException>(() => new ResultsViewModel(null!, "Анна", "Борис"));
    }

    [Fact]
    public void ResultsViewExposesDocumentedEventsButtonsAndFocusEntryPoint()
    {
        var viewType = typeof(ResultsView);
        Assert.Equal("Kageyomi.App.Views.Screens", viewType.Namespace);
        Assert.True(typeof(UserControl).IsAssignableFrom(viewType));

        foreach (var eventName in new[] { "RematchRequested", "MainMenuRequested", "ReplayRequested" })
        {
            var eventInfo = viewType.GetEvent(eventName, BindingFlags.Instance | BindingFlags.Public);
            Assert.NotNull(eventInfo);
            Assert.Equal(typeof(EventHandler<RoutedEventArgs>), eventInfo!.EventHandlerType);
        }

        var focusInitial = viewType.GetMethod(
            nameof(ResultsView.FocusInitial),
            BindingFlags.Instance | BindingFlags.Public,
            binder: null,
            types: Type.EmptyTypes,
            modifiers: null);
        Assert.NotNull(focusInitial);
        Assert.Equal(typeof(void), focusInitial!.ReturnType);

        var flags = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
        foreach (var buttonName in new[] { "RematchButton", "MainMenuButton", "ReplayButton" })
        {
            var field = viewType.GetField(buttonName, flags);
            Assert.NotNull(field);
            Assert.Equal(typeof(Button), field!.FieldType);
        }
    }

    [Fact]
    public void ResultsViewXamlKeepsRequiredLayoutBindingsButtonsAndStyling()
    {
        var root = FindRepoRoot();
        var xamlPath = Path.Combine(root, "src", "Kageyomi.App", "Views", "Screens", "ResultsView.axaml");
        var codePath = Path.Combine(root, "src", "Kageyomi.App", "Views", "Screens", "ResultsView.axaml.cs");
        var xaml = File.ReadAllText(xamlPath);
        var code = File.ReadAllText(codePath);

        // Контракт представления и компилируемых привязок.
        Assert.Contains("x:DataType=\"vm:ResultsViewModel\"", xaml);
        Assert.Contains("x:CompileBindings=\"True\"", xaml);
        Assert.Contains("x:Class=\"Kageyomi.App.Views.Screens.ResultsView\"", xaml);
        Assert.Contains("AutomationProperties.Name=\"Реванш\"", xaml);
        Assert.Contains("AutomationProperties.Name=\"В главное меню\"", xaml);
        Assert.Contains("AutomationProperties.Name=\"Смотреть повтор\"", xaml);

        // Именованные кнопки и подписи.
        foreach (var buttonName in new[] { "RematchButton", "MainMenuButton", "ReplayButton" })
            Assert.Contains($"x:Name=\"{buttonName}\"", xaml);
        Assert.Contains("Text=\"Реванш\"", xaml);
        Assert.Contains("Text=\"В главное меню\"", xaml);
        Assert.Contains("Text=\"Смотреть повтор\"", xaml);
        Assert.Equal(2, CountOccurrences(xaml, "Classes=\"washi-underline-btn result-secondary\""));

        // «Реванш» — главное действие с постоянным кистевым мазком, как у основных CTA.
        var rematchStart = xaml.IndexOf("x:Name=\"RematchButton\"", StringComparison.Ordinal);
        Assert.True(rematchStart >= 0);
        var rematchEnd = xaml.IndexOf("</Button>", rematchStart, StringComparison.Ordinal);
        Assert.True(rematchEnd > rematchStart);
        var rematchBlock = xaml[rematchStart..rematchEnd];
        Assert.Contains("Classes=\"washi-btn highlighted\"", rematchBlock);
        Assert.Contains("Click=\"OnRematch\"", rematchBlock);
        Assert.Contains("AutomationProperties.Name=\"Реванш\"", rematchBlock);

        // Кнопка повтора скрыта, пока CanReplay == false.
        var replayStart = xaml.IndexOf("x:Name=\"ReplayButton\"", StringComparison.Ordinal);
        Assert.True(replayStart >= 0);
        var replayEnd = xaml.IndexOf("</Button>", replayStart, StringComparison.Ordinal);
        Assert.True(replayEnd > replayStart);
        var replayBlock = xaml[replayStart..replayEnd];
        Assert.Contains("IsVisible=\"{Binding CanReplay}\"", replayBlock);
        Assert.Contains("Click=\"OnReplay\"", replayBlock);

        // Все ключевые данные экрана привязаны к ViewModel, а не зашиты в разметку.
        foreach (var binding in new[]
                 {
                     "Eyebrow", "OutcomeTitle", "OutcomeLine", "ReasonText",
                     "PlayerOneName", "PlayerTwoName", "PlayerOneHealth", "PlayerTwoHealth",
                     "PlayerOneDamage", "PlayerTwoDamage", "PlayerOneHealthFraction", "PlayerTwoHealthFraction",
                     "PlayerOneWon", "PlayerTwoWon", "ResultStats"
                 })
        {
            Assert.Contains($"{{Binding {binding}}}", xaml);
        }

        // Композиция: суми-э фон, лист васи 900×600 в Viewbox, фирменные цвета игроков.
        Assert.Contains("/Assets/Ui/Background/sumie_dark_backdrop.png", xaml);
        Assert.Contains("/Assets/Ui/Paper/washi_sheet_confirm.png", xaml);
        Assert.Contains("Stretch=\"UniformToFill\"", xaml);
        Assert.Contains("StretchDirection=\"DownOnly\"", xaml);
        Assert.Contains("Width=\"900\" Height=\"600\"", xaml);
        Assert.Contains("/Assets/MainMenu/Interface/Brushes/hover_stroke.png", xaml);
        Assert.Contains("#539EC9", xaml);
        Assert.Contains("#CD4634", xaml);

        // Кистевой мазок под «Реваншем» и обработка событий в code-behind.
        Assert.Contains("WashiStroke.AttachToButton(", code);
        Assert.Contains("height: 56.0", code);
        Assert.Contains("widthFactor: 1.5", code);
        Assert.Contains("minHorizontalPadding: 64.0", code);
        Assert.Contains("maxHorizontalPadding: 150.0", code);
        Assert.Contains("rightShiftFraction: 0.045", code);
        Assert.Contains("verticalOffset: 4.0", code);
        Assert.Contains("RematchRequested?.Invoke(this, new RoutedEventArgs())", code);
        Assert.Contains("MainMenuRequested?.Invoke(this, new RoutedEventArgs())", code);
        Assert.Contains("DataContext is ResultsViewModel { CanReplay: true }", code);
        Assert.Contains("ReplayRequested?.Invoke(this, new RoutedEventArgs())", code);
        Assert.Contains("RematchButton.Focus(NavigationMethod.Tab)", code);
        Assert.Contains("ReplayButton.Focus(NavigationMethod.Tab)", code);
        // Esc не перехватывается экраном: его обрабатывает MainWindow.
        Assert.DoesNotContain("Key.Escape", code);
    }

    private static int CountOccurrences(string text, string value)
    {
        var count = 0;
        var index = 0;
        while ((index = text.IndexOf(value, index, StringComparison.Ordinal)) >= 0)
        {
            count++;
            index += value.Length;
        }

        return count;
    }
}
