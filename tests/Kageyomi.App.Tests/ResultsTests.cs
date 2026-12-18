using System;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.RegularExpressions;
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
        Assert.Equal("ЛОКАЛЬНЫЙ МАТЧ", vm.EyebrowCaption);
        Assert.Equal("НОКАУТ", vm.ReasonCaption);
        Assert.False(vm.IsTraining);
        Assert.False(vm.CanReplay);
    }

    [Fact]
    public void LongNamesStayWholeInResultsModelAndUseSingleLineTrimming()
    {
        const string first = "Александр Македонский Великий Полководец";
        const string second = "Великий Красный Самурай из Киото и Эдо";
        var snapshot = CreateFinalSnapshot(
            MatchOutcome.Knockout(PlayerId.Player1),
            playerOneHealth: 42,
            playerTwoHealth: 0,
            frames: 720,
            turns: 5);

        var vm = new ResultsViewModel(snapshot, first, second);

        Assert.Equal(first, vm.PlayerOneName);
        Assert.Equal(second, vm.PlayerTwoName);
        Assert.Equal(first, vm.WinnerName);
        Assert.Equal($"Победитель — {first}", vm.OutcomeLine);

        // Длинные имена не меняют сетку: имена в фиксированных колонках 300 px
        // однострочные и обрезаются многоточием из typo-player-name, а исход —
        // CharacterEllipsis с MaxWidth 700; полные значения остаются в модели/UI Automation.
        var root = FindRepoRoot();
        var xaml = File.ReadAllText(Path.Combine(root, "src", "Kageyomi.App", "Views", "Screens", "ResultsView.axaml"));
        var typography = File.ReadAllText(Path.Combine(root, "src", "Kageyomi.App", "Views", "Ui", "TypographyStyles.axaml"));
        Assert.Contains("ColumnDefinitions=\"*,300,46,10,46,300,*\"", xaml);
        Assert.Contains("<Setter Property=\"TextTrimming\" Value=\"CharacterEllipsis\" />", xaml);
        Assert.Contains("MaxWidth\" Value=\"700\"", xaml);
        Assert.Contains("<Setter Property=\"TextTrimming\" Value=\"CharacterEllipsis\" />", typography);
        Assert.Contains("Classes=\"typo-player-name result-player-name\"", xaml);
        Assert.Contains("Classes=\"typo-player-name result-player-name player-two\"", xaml);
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
        Assert.Equal("НОКАУТ", vm.ReasonCaption);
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
        Assert.Equal("ЛОКАЛЬНЫЙ МАТЧ", vm.EyebrowCaption);
        Assert.Equal("ВРЕМЯ ВЫШЛО", vm.ReasonCaption);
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
        Assert.Equal("НИЧЬЯ ПО ВРЕМЕНИ", vm.ReasonCaption);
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
        Assert.Equal("ЛОКАЛЬНЫЙ МАТЧ", local.EyebrowCaption);
        Assert.True(training.IsTraining);
        Assert.Equal("Тренировка", training.Eyebrow);
        Assert.Equal("ТРЕНИРОВКА", training.EyebrowCaption);

        Assert.Equal(local.Outcome, training.Outcome);
        Assert.Equal(local.OutcomeTitle, training.OutcomeTitle);
        Assert.Equal(local.OutcomeLine, training.OutcomeLine);
        Assert.Equal(local.ReasonText, training.ReasonText);
        Assert.Equal(local.ReasonCaption, training.ReasonCaption);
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
                Assert.Equal("ХОДОВ", stat.Caption);
                Assert.Equal("12", stat.Value);
                Assert.Equal("Ходов: 12", stat.Text);
            },
            stat =>
            {
                Assert.Equal("Кадров", stat.Label);
                Assert.Equal("КАДРОВ", stat.Caption);
                Assert.Equal("2700", stat.Value);
                Assert.Equal("Кадров: 2700", stat.Text);
            },
            stat =>
            {
                Assert.Equal("Длительность", stat.Label);
                Assert.Equal("ДЛИТЕЛЬНОСТЬ", stat.Caption);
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

        string ButtonBlock(string name)
        {
            var start = xaml.IndexOf($"x:Name=\"{name}\"", StringComparison.Ordinal);
            Assert.True(start >= 0, $"Кнопка {name} не найдена в разметке.");
            var end = xaml.IndexOf("</Button>", start, StringComparison.Ordinal);
            Assert.True(end > start, $"Разметка кнопки {name} не закрыта.");
            return xaml[start..end];
        }

        // Контракт представления и компилируемых привязок.
        Assert.Contains("x:DataType=\"vm:ResultsViewModel\"", xaml);
        Assert.Contains("x:CompileBindings=\"True\"", xaml);
        Assert.Contains("x:Class=\"Kageyomi.App.Views.Screens.ResultsView\"", xaml);
        Assert.Contains("AutomationProperties.Name=\"Реванш\"", xaml);
        Assert.Contains("AutomationProperties.Name=\"В главное меню\"", xaml);
        Assert.Contains("AutomationProperties.Name=\"Смотреть повтор\"", xaml);

        // Именованные кнопки и подписи сохранены.
        foreach (var buttonName in new[] { "RematchButton", "MainMenuButton", "ReplayButton" })
            Assert.Contains($"x:Name=\"{buttonName}\"", xaml);
        Assert.Contains("Text=\"Реванш\"", xaml);
        Assert.Contains("Text=\"В главное меню\"", xaml);
        Assert.Contains("Text=\"Смотреть повтор\"", xaml);

        // «Реванш» — единственное главное действие: washi-btn highlighted высотой 46,
        // подпись typo-action 27; второстепенные действия — washi-underline-btn.
        var rematchBlock = ButtonBlock("RematchButton");
        Assert.Contains("Classes=\"washi-btn highlighted\"", rematchBlock);
        Assert.Contains("Height=\"46\" MinHeight=\"46\" MaxHeight=\"46\"", rematchBlock);
        Assert.Contains("Click=\"OnRematch\"", rematchBlock);
        Assert.Contains("AutomationProperties.Name=\"Реванш\"", rematchBlock);
        Assert.Contains("Classes=\"typo-action\" Text=\"Реванш\"", rematchBlock);
        Assert.DoesNotContain("washi-underline-btn", rematchBlock);

        var mainMenuBlock = ButtonBlock("MainMenuButton");
        Assert.Contains("Classes=\"washi-underline-btn\"", mainMenuBlock);
        Assert.Contains("Click=\"OnMainMenu\"", mainMenuBlock);
        Assert.Contains("AutomationProperties.Name=\"В главное меню\"", mainMenuBlock);
        Assert.Contains("Classes=\"typo-action\" Text=\"В главное меню\"", mainMenuBlock);
        Assert.DoesNotContain("washi-btn", mainMenuBlock);

        // Кнопка повтора скрыта, пока CanReplay == false, и остаётся underline-кнопкой.
        var replayBlock = ButtonBlock("ReplayButton");
        Assert.Contains("Classes=\"washi-underline-btn\"", replayBlock);
        Assert.Contains("IsVisible=\"{Binding CanReplay}\"", replayBlock);
        Assert.Contains("Click=\"OnReplay\"", replayBlock);
        Assert.Contains("AutomationProperties.Name=\"Смотреть повтор\"", replayBlock);
        Assert.Contains("Classes=\"typo-action\" Text=\"Смотреть повтор\"", replayBlock);
        Assert.DoesNotContain("washi-btn", replayBlock);

        Assert.Equal(3, CountOccurrences(xaml, "Classes=\"typo-action\""));

        // Все ключевые данные экрана привязаны к ViewModel, а не зашиты в разметку.
        foreach (var binding in new[]
                 {
                     "Eyebrow", "EyebrowCaption", "OutcomeTitle", "OutcomeLine", "ReasonCaption",
                     "PlayerOneName", "PlayerTwoName", "PlayerOneHealth", "PlayerTwoHealth",
                     "PlayerOneDamage", "PlayerTwoDamage",
                     "PlayerOneHealthValue", "PlayerTwoHealthValue",
                     "PlayerOneMaxHealthValue", "PlayerTwoMaxHealthValue",
                     "PlayerOneWon", "PlayerTwoWon", "ResultStats", "CanReplay",
                     "Caption", "Value", "Text"
                 })
        {
            Assert.Contains($"{{Binding {binding}}}", xaml);
        }

        // Композиция: суми-э фон, лист васи 900×600 в Viewbox, поля контента 54,40,54,32.
        Assert.Contains("/Assets/Ui/Background/sumie_dark_backdrop.png", xaml);
        Assert.Contains("/Assets/Ui/Paper/washi_sheet_confirm.png", xaml);
        Assert.Contains("Stretch=\"UniformToFill\"", xaml);
        Assert.Contains("StretchDirection=\"DownOnly\"", xaml);
        Assert.Contains("Margin=\"24\"", xaml);
        Assert.Contains("Width=\"900\" Height=\"600\"", xaml);
        Assert.Contains("Margin=\"54,40,54,32\"", xaml);

        // Второй проход: никаких гигантских мазков, карточек, чипов и серой плашки.
        Assert.DoesNotContain("hover_stroke", xaml);
        Assert.DoesNotContain("result-card", xaml);
        Assert.DoesNotContain("result-winner-chip", xaml);
        Assert.DoesNotContain("screen-", xaml);
        Assert.DoesNotContain("WashiScreenStyles", xaml);
        Assert.DoesNotContain("<ProgressBar", xaml);
        Assert.DoesNotContain("#1218110D", xaml);
        Assert.DoesNotContain("#3365432B", xaml);
        Assert.DoesNotContain("BorderBrush", xaml);

        // Исход — крупная каллиграфия Caveat 64–68 без огромной кисти; под ним только
        // тонкий горизонтальный штрих Deck/horizontal.png ~220×8. Светлая кисть используется
        // как маска с тушевой заливкой (как washi-underline/washi-divider), иначе на бумаге не видна.
        Assert.Contains("Classes=\"typo-display result-outcome\"", xaml);
        Assert.Contains("Value=\"68\"", xaml);
        Assert.Contains("Text=\"{Binding OutcomeTitle}\"", xaml);
        Assert.Contains("Text=\"{Binding OutcomeLine}\"", xaml);
        Assert.Contains("Text=\"{Binding ReasonCaption}\"", xaml);
        Assert.Contains("/Assets/Deck/horizontal.png", xaml);
        Assert.Contains("<Setter Property=\"Width\" Value=\"220\" />", xaml);
        Assert.Contains("<Setter Property=\"Height\" Value=\"8\" />", xaml);
        Assert.Contains("<Setter Property=\"Opacity\" Value=\"0.45\" />", xaml);
        Assert.Contains("Classes=\"result-outcome-stroke\"", xaml);
        Assert.DoesNotContain("<Image Source=\"/Assets/Deck/", xaml);
        Assert.Equal(2, CountOccurrences(xaml, "ImageBrush Source=\"/Assets/Deck/horizontal.png\""));
        Assert.Equal(2, CountOccurrences(xaml, "ImageBrush Source=\"/Assets/Deck/vertical.png\""));
        Assert.Contains("Border.result-outcome-stroke", xaml);
        Assert.Contains("Background\" Value=\"{DynamicResource WashiInk}\"", xaml);

        // Бойцы: две равные свободные колонки по 300 px с явным зазором вокруг
        // вертикального мазка (46 + 10 + 46), заполняющие ширину контента 792 px;
        // существующий арт-индикатор InkMeter (hb_*) вместо прямоугольной полосы.
        Assert.Contains("ColumnDefinitions=\"*,300,46,10,46,300,*\"", xaml);
        Assert.Contains("/Assets/Deck/vertical.png", xaml);
        Assert.Contains("Classes=\"result-fighter-brush\"", xaml);
        Assert.Contains("Border.result-fighter-brush", xaml);
        Assert.Contains("<Setter Property=\"Width\" Value=\"12\" />", xaml);
        Assert.Contains("<Setter Property=\"Height\" Value=\"150\" />", xaml);
        Assert.Contains("<Setter Property=\"Opacity\" Value=\"0.38\" />", xaml);
        var inkMeters = Regex.Matches(xaml, "<views:InkMeter\\b[^>]*>");
        Assert.Equal(2, inkMeters.Count);
        Assert.Equal(2, CountOccurrences(xaml, "Gauge=\"Health\""));
        Assert.Contains("Red=\"False\"", inkMeters[0].Value);
        Assert.Contains("Red=\"True\"", inkMeters[1].Value);
        Assert.DoesNotContain("Red=\"True\"", inkMeters[0].Value);
        Assert.DoesNotContain("Red=\"False\"", inkMeters[1].Value);
        var expectedInkMeterBindings = new[]
        {
            (inkMeters[0].Value, "PlayerOneHealthValue", "PlayerOneMaxHealthValue", "Здоровье игрока 1"),
            (inkMeters[1].Value, "PlayerTwoHealthValue", "PlayerTwoMaxHealthValue", "Здоровье игрока 2")
        };
        foreach (var (tag, valueBinding, maximumBinding, automationName) in expectedInkMeterBindings)
        {
            Assert.Contains($"Value=\"{{Binding {valueBinding}}}\"", tag);
            Assert.Contains($"Maximum=\"{{Binding {maximumBinding}}}\"", tag);
            Assert.Contains($"AutomationProperties.Name=\"{automationName}\"", tag);
            Assert.Contains("HorizontalAlignment=\"Stretch\"", tag);
            var heightMatch = Regex.Match(tag, "\\bHeight=\"(\\d+)\"");
            Assert.True(heightMatch.Success, "У InkMeter должна быть явная высота 18–22.");
            Assert.InRange(int.Parse(heightMatch.Groups[1].Value, CultureInfo.InvariantCulture), 18, 22);
        }

        // Цвета владельцев остались смысловыми; победитель отмечен сдержанной киноварью.
        Assert.Contains("#539EC9", xaml);
        Assert.Contains("#CD4634", xaml);
        Assert.Contains("Text=\"ИГРОК 1\"", xaml);
        Assert.Contains("Text=\"ИГРОК 2\"", xaml);
        Assert.Equal(2, CountOccurrences(xaml, "Text=\"ПОБЕДИТЕЛЬ\""));
        Assert.Contains("IsVisible=\"{Binding PlayerOneWon}\"", xaml);
        Assert.Contains("IsVisible=\"{Binding PlayerTwoWon}\"", xaml);
        Assert.Contains("{DynamicResource WashiVermilion}", xaml);
        Assert.Equal(2, CountOccurrences(xaml, "Text=\"Здоровье\""));
        Assert.Equal(2, CountOccurrences(xaml, "Text=\"Получено урона\""));

        // Статистика: без плашки, после washi-divider, три равные колонки ItemsControl.
        Assert.Contains("Classes=\"washi-divider\"", xaml);
        Assert.Contains("ItemsSource=\"{Binding ResultStats}\"", xaml);
        Assert.Contains("<UniformGrid Columns=\"3\" Rows=\"1\" />", xaml);
        Assert.Contains("Text=\"{Binding Caption}\"", xaml);
        Assert.Contains("Text=\"{Binding Value}\"", xaml);
        Assert.Equal(2, CountOccurrences(xaml, "Classes=\"result-stat-rule\""));

        // Футер приподнят над нижним краем бумаги, чтобы мазок «Реванша» не обрезался
        // на 800×600 и оставался на чистом поле; правая кнопка не ломает сетку при CanReplay.
        Assert.Contains("Margin=\"0,10,0,18\"", xaml);
        Assert.Contains("ColumnDefinitions=\"*,Auto,*\" ColumnSpacing=\"12\"", xaml);

        // Общие типографические классы вместо параллельной системы screen-*.
        Assert.Contains("Classes=\"typo-eyebrow\"", xaml);
        Assert.Contains("Classes=\"typo-player-name result-player-name\"", xaml);
        Assert.Contains("Classes=\"typo-player-name result-player-name player-two\"", xaml);
        Assert.Contains("Classes=\"typo-numeric result-health-value\"", xaml);
        Assert.Contains("Classes=\"typo-numeric result-damage-value\"", xaml);
        Assert.Contains("Classes=\"typo-numeric result-stat-value\"", xaml);
        Assert.Equal(2, CountOccurrences(xaml, "Classes=\"typo-player-name result-player-name"));

        // Кистевой мазок только под «Реваншем» (46 / ×1.34) и обработка событий в code-behind.
        Assert.Contains("WashiStroke.AttachToButton(", code);
        Assert.Equal(1, CountOccurrences(code, "WashiStroke.AttachToButton("));
        Assert.Contains("height: 46.0", code);
        Assert.Contains("widthFactor: 1.34", code);
        Assert.Contains("minHorizontalPadding: 38.0", code);
        Assert.Contains("maxHorizontalPadding: 88.0", code);
        Assert.Contains("rightShiftFraction: 0.035", code);
        Assert.Contains("verticalOffset: 3.0", code);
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
