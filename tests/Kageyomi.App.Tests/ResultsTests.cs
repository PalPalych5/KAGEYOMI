using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Kageyomi.App.Models;
using Kageyomi.App.ViewModels;
using Kageyomi.App.Views.Screens;
using Kageyomi.Core;
using SkiaSharp;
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

    /// <summary>
    /// Реальный двойной нокаут через Core: оба бойца одновременно убивают друг друга
    /// обменом ударов, и движок выставляет структурированную причину DoubleKnockout.
    /// </summary>
    private static FrameSnapshot SimulateDoubleKnockout()
    {
        var engine = new SimulationEngine();
        var state = engine.CreateInitialState();
        state.Player1.Position = new IntVector2(-450, 0);
        state.Player2.Position = new IntVector2(450, 0);
        state.Player1.Health = 10;
        state.Player2.Health = 8;
        state.Player2.HitstunFrames = 1;
        state.PendingDecisionWindow = new DecisionWindow(
            state.TurnIndex,
            state.FrameIndex,
            new[]
            {
                new PlayerDecisionPrompt(
                    PlayerId.Player1,
                    new[] { DecisionReason.Ready },
                    engine.GetAvailableChoices(state, PlayerId.Player1))
            });

        var first = engine.ApplyChoicesAndSimulate(state, new[]
        {
            new PlayerChoice(PlayerId.Player1, DecisionChoice.StartMove("sweep"))
        });
        var second = engine.ApplyChoicesAndSimulate(first.State, new[]
        {
            new PlayerChoice(PlayerId.Player2, DecisionChoice.StartMove("uppercut"))
        });

        Assert.Equal(SimulationStopReason.MatchFinished, second.StopReason);
        Assert.Equal(MatchOutcomeType.Draw, second.Outcome.Type);
        Assert.Equal(MatchEndReason.DoubleKnockout, second.Outcome.Reason);
        var final = second.FrameSnapshots[^1];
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
        Assert.Equal(MatchEndReason.Knockout, snapshot.Outcome.Reason);

        var vm = new ResultsViewModel(snapshot, "Александр", "Самурай");

        Assert.Equal(MatchResultOutcome.PlayerOneWin, vm.Outcome);
        Assert.Equal(MatchResultReason.Knockout, vm.Reason);
        Assert.Equal("Победа", vm.OutcomeTitle);
        Assert.Equal("Победитель — Александр", vm.OutcomeLine);
        Assert.Equal("Александр", vm.OutcomeHeadline);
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
        Assert.Equal(first, vm.OutcomeHeadline);
        Assert.Equal($"Победитель — {first}", vm.OutcomeLine);
        Assert.DoesNotContain("Победитель", vm.OutcomeHeadline);

        // Длинные имена не меняют сетку: имена игроков в отведённых 300 px рядом со
        // значением здоровья и имя победителя под заголовком (область 900 px)
        // однострочные и обрезаются многоточием; полные значения остаются в модели.
        var root = FindRepoRoot();
        var xaml = File.ReadAllText(Path.Combine(root, "src", "Kageyomi.App", "Views", "Screens", "ResultsView.axaml"));
        var typography = File.ReadAllText(Path.Combine(root, "src", "Kageyomi.App", "Views", "Ui", "TypographyStyles.axaml"));
        var headlineStart = xaml.IndexOf("TextBlock.result-headline\"", StringComparison.Ordinal);
        Assert.True(headlineStart >= 0);
        var headlineEnd = xaml.IndexOf("</Style>", headlineStart, StringComparison.Ordinal);
        var headlineStyle = xaml[headlineStart..headlineEnd];
        Assert.Contains("<Setter Property=\"TextTrimming\" Value=\"CharacterEllipsis\" />", headlineStyle);
        Assert.Contains("<Setter Property=\"TextWrapping\" Value=\"NoWrap\" />", headlineStyle);
        Assert.Contains("Text=\"{Binding OutcomeHeadline}\"", xaml);
        Assert.Contains("AutomationProperties.Name=\"{Binding OutcomeHeadline}\"", xaml);
        Assert.Contains("Canvas.Left=\"510\" Canvas.Top=\"310\" Width=\"900\"", xaml);
        var playerStart = xaml.IndexOf("TextBlock.result-player-name\"", StringComparison.Ordinal);
        Assert.True(playerStart >= 0);
        var playerEnd = xaml.IndexOf("</Style>", playerStart, StringComparison.Ordinal);
        var playerStyle = xaml[playerStart..playerEnd];
        Assert.Contains("<Setter Property=\"TextWrapping\" Value=\"NoWrap\" />", playerStyle);
        Assert.Contains("<Setter Property=\"TextTrimming\" Value=\"CharacterEllipsis\" />", playerStyle);
        Assert.Contains("<Setter Property=\"TextTrimming\" Value=\"CharacterEllipsis\" />", typography);
        Assert.Contains("Classes=\"typo-player-name result-player-name\"", xaml);
        Assert.Contains("Classes=\"typo-player-name result-player-name player-two\"", xaml);
        Assert.Equal(2, CountOccurrences(xaml, "Width=\"300\""));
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
        Assert.Equal("Самурай", vm.OutcomeHeadline);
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
        Assert.Equal(MatchEndReason.TimeExpired, snapshot.Outcome.Reason);
        Assert.Equal(PlayerId.Player1, snapshot.Outcome.Winner);

        var vm = new ResultsViewModel(snapshot, "Александр", "Самурай");

        Assert.Equal(MatchResultOutcome.PlayerOneWin, vm.Outcome);
        Assert.Equal(MatchResultReason.Timeout, vm.Reason);
        Assert.Equal("Победа", vm.OutcomeTitle);
        Assert.Equal("Победитель — Александр", vm.OutcomeLine);
        Assert.Equal("Время вышло", vm.ReasonText);
        Assert.Equal("ЛОКАЛЬНЫЙ МАТЧ", vm.EyebrowCaption);
        Assert.Equal("Александр", vm.OutcomeHeadline);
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
        Assert.Equal(MatchEndReason.TimeExpired, snapshot.Outcome.Reason);
        Assert.Null(snapshot.Outcome.Winner);

        var vm = new ResultsViewModel(snapshot, "Анна", "Борис");

        Assert.Equal(MatchResultOutcome.Draw, vm.Outcome);
        Assert.Equal(MatchResultReason.Draw, vm.Reason);
        Assert.Equal("Ничья", vm.OutcomeTitle);
        Assert.Equal("Силы равны", vm.OutcomeLine);
        Assert.Equal(string.Empty, vm.OutcomeHeadline);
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
    public void DoubleKnockoutUsesStructuredCoreReasonAndShowsDrawSummary()
    {
        var snapshot = SimulateDoubleKnockout();
        Assert.Equal(0, snapshot.Player1.Health);
        Assert.Equal(0, snapshot.Player2.Health);

        var vm = new ResultsViewModel(snapshot, "Анна", "Борис");

        Assert.Equal(MatchResultOutcome.Draw, vm.Outcome);
        Assert.Equal(MatchResultReason.DoubleKnockout, vm.Reason);
        Assert.Equal("Ничья", vm.OutcomeTitle);
        Assert.Equal("Силы равны", vm.OutcomeLine);
        Assert.Equal(string.Empty, vm.OutcomeHeadline);
        Assert.Equal("Двойной нокаут", vm.ReasonText);
        Assert.Equal("ДВОЙНОЙ НОКАУТ", vm.ReasonCaption);
        Assert.True(vm.IsDraw);
        Assert.False(vm.PlayerOneWon);
        Assert.False(vm.PlayerTwoWon);
        Assert.Null(vm.WinnerName);
        Assert.Equal("0 / 100", vm.PlayerOneHealth);
        Assert.Equal("0 / 100", vm.PlayerTwoHealth);
        Assert.Equal("100", vm.PlayerOneDamage);
        Assert.Equal("100", vm.PlayerTwoDamage);
    }

    [Fact]
    public void MissingOrInconsistentEndReasonIsRejectedInsteadOfGuessing()
    {
        var missingReason = CreateFinalSnapshot(new MatchOutcome(MatchOutcomeType.Draw, null));
        var missing = Assert.Throws<ArgumentException>(
            () => new ResultsViewModel(missingReason, "Анна", "Борис"));
        Assert.Contains("причины", missing.Message, StringComparison.OrdinalIgnoreCase);

        var inconsistentReason = CreateFinalSnapshot(
            new MatchOutcome(MatchOutcomeType.Knockout, PlayerId.Player1, MatchEndReason.DoubleKnockout),
            playerOneHealth: 100,
            playerTwoHealth: 0);
        var inconsistent = Assert.Throws<ArgumentException>(
            () => new ResultsViewModel(inconsistentReason, "Анна", "Борис"));
        Assert.Contains("причины", inconsistent.Message, StringComparison.OrdinalIgnoreCase);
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
    [InlineData(0, "0 с")]
    [InlineData(30, "0,5 с")]
    [InlineData(45, "0,8 с")]
    [InlineData(60, "1 с")]
    [InlineData(360, "6 с")]
    [InlineData(420, "7 с")]
    [InlineData(1830, "30,5 с")]
    [InlineData(2700, "45 с")]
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
                Assert.Equal("45 с", stat.Value);
                Assert.Equal("Длительность: 45 с", stat.Text);
            });

        // Никаких «макс. комбо» и прочих величин, которых нет в FrameSnapshot.
        Assert.DoesNotContain(vm.ResultStats, stat => stat.Label.Contains("комбо", StringComparison.OrdinalIgnoreCase));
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
    public void ResultsViewUsesFullBleedLandscapeAndThreeNormalizedStates()
    {
        var root = FindRepoRoot();
        var xamlPath = Path.Combine(root, "src", "Kageyomi.App", "Views", "Screens", "ResultsView.axaml");
        var xaml = File.ReadAllText(xamlPath);
        var document = XDocument.Parse(xaml);

        // Контракт представления и компилируемых привязок.
        Assert.Contains("x:DataType=\"vm:ResultsViewModel\"", xaml);
        Assert.Contains("x:CompileBindings=\"True\"", xaml);
        Assert.Contains("x:Class=\"Kageyomi.App.Views.Screens.ResultsView\"", xaml);
        Assert.Contains("AutomationProperties.Name=\"Результаты боя\"", xaml);

        // Полноэкранный светлый пейзаж вместо прежней тёмной подложки и листа васи;
        // центральной карточки, рамки или панели нет.
        Assert.Contains("Source=\"{x:Static screens:ResultsAssets.Background}\"", xaml);
        Assert.Contains("Stretch=\"UniformToFill\"", xaml);
        Assert.DoesNotContain("washi_sheet_confirm", xaml, StringComparison.Ordinal);
        Assert.DoesNotContain("sumie_dark_backdrop", xaml, StringComparison.Ordinal);
        Assert.DoesNotContain("hover_stroke", xaml, StringComparison.Ordinal);
        Assert.DoesNotContain("washi-divider", xaml, StringComparison.Ordinal);
        Assert.DoesNotContain("result-card", xaml, StringComparison.Ordinal);
        Assert.DoesNotContain("result-winner-chip", xaml, StringComparison.Ordinal);
        Assert.DoesNotContain("result-inset", xaml, StringComparison.Ordinal);
        Assert.DoesNotContain("screen-", xaml, StringComparison.Ordinal);
        Assert.DoesNotContain("WashiScreenStyles", xaml, StringComparison.Ordinal);
        Assert.DoesNotContain("<ProgressBar", xaml, StringComparison.Ordinal);

        // Сцена 1920×1080 равномерно вписывается в окно и сохраняет пропорции концепта.
        Assert.Contains("<Viewbox x:Name=\"StageViewbox\"", xaml);
        Assert.Contains("Stretch=\"Uniform\"", xaml);
        Assert.Contains("<Grid Width=\"1920\" Height=\"1080\" ClipToBounds=\"False\">", xaml);

        // Шесть нормализованных состояний бойцов: победа, поражение, ничья.
        // Выбор зависит от фактического исхода: лазурь всегда слева, киноварь справа.
        var expectedSprites = new Dictionary<string, (string Asset, string Visibility)>
        {
            ["PlayerOneVictorySprite"] = ("AzureVictory", "PlayerOneWon"),
            ["PlayerOneDefeatSprite"] = ("AzureDefeat", "PlayerTwoWon"),
            ["PlayerOneDrawSprite"] = ("AzureDraw", "IsDraw"),
            ["PlayerTwoVictorySprite"] = ("VermilionVictory", "PlayerTwoWon"),
            ["PlayerTwoDefeatSprite"] = ("VermilionDefeat", "PlayerOneWon"),
            ["PlayerTwoDrawSprite"] = ("VermilionDraw", "IsDraw")
        };
        foreach (var (name, expected) in expectedSprites)
        {
            var image = NamedElement(document, name);
            Assert.Equal($"{{x:Static screens:ResultsAssets.{expected.Asset}}}", image.Attribute("Source")?.Value);
            Assert.Equal($"{{Binding {expected.Visibility}}}", image.Attribute("IsVisible")?.Value);
            Assert.Equal("Fill", image.Attribute("Stretch")?.Value);
        }

        // Растры на диске соответствуют геометрии сцены; координаты не выходят за 1920×1080.
        var assetsDir = Path.Combine(root, "src", "Kageyomi.App", "Assets", "Screens", "Results");
        Assert.Equal(
            new[]
            {
                "fighter_azure_defeat.png",
                "fighter_azure_draw.png",
                "fighter_azure_victory.png",
                "fighter_vermilion_defeat.png",
                "fighter_vermilion_draw.png",
                "fighter_vermilion_victory.png",
                "results_background.jpg"
            },
            Directory.GetFiles(assetsDir).Select(Path.GetFileName).OrderBy(n => n, StringComparer.Ordinal).ToArray());
        var assetFiles = new Dictionary<string, string>
        {
            ["AzureVictory"] = "fighter_azure_victory.png",
            ["AzureDefeat"] = "fighter_azure_defeat.png",
            ["AzureDraw"] = "fighter_azure_draw.png",
            ["VermilionVictory"] = "fighter_vermilion_victory.png",
            ["VermilionDefeat"] = "fighter_vermilion_defeat.png",
            ["VermilionDraw"] = "fighter_vermilion_draw.png"
        };
        var rects = new Dictionary<string, (double Left, double Top, double Width, double Height)>();
        foreach (var (name, expected) in expectedSprites)
        {
            var image = NamedElement(document, name);
            var left = double.Parse(image.Attribute("Canvas.Left")!.Value, CultureInfo.InvariantCulture);
            var top = double.Parse(image.Attribute("Canvas.Top")!.Value, CultureInfo.InvariantCulture);
            var width = double.Parse(image.Attribute("Width")!.Value, CultureInfo.InvariantCulture);
            var height = double.Parse(image.Attribute("Height")!.Value, CultureInfo.InvariantCulture);
            rects[expected.Asset] = (left, top, width, height);
            Assert.InRange(left, 0, 1920);
            Assert.InRange(top, 0, 1080);
            Assert.True(left + width <= 1920 && top + height <= 1080, $"{name} выходит за пределы сцены.");

            using var bitmap = SKBitmap.Decode(Path.Combine(assetsDir, assetFiles[expected.Asset]));
            Assert.NotNull(bitmap);
            Assert.Equal((int)width, bitmap.Width);
            Assert.Equal((int)height, bitmap.Height);
            Assert.Equal(0, bitmap.GetPixel(0, 0).Alpha);
            Assert.Equal(0, bitmap.GetPixel(bitmap.Width - 1, 0).Alpha);
            Assert.Equal(0, bitmap.GetPixel(0, bitmap.Height - 1).Alpha);
            Assert.Equal(0, bitmap.GetPixel(bitmap.Width - 1, bitmap.Height - 1).Alpha);

            // Тушевые эффекты растворяются к краям ассетов: на всех четырёх сторонах
            // нет протяжённой прямоугольной границы (в полосе 4 px у края допустимы
            // лишь единичные пиксели естественного хвоста), при этом фигуры и их
            // позиции не менялись.
            var borderVisiblePixels = 0;
            for (var i = 0; i < 4; i++)
            {
                for (var y = 0; y < bitmap.Height; y++)
                {
                    if (bitmap.GetPixel(i, y).Alpha > 16)
                        borderVisiblePixels++;
                    if (bitmap.GetPixel(bitmap.Width - 1 - i, y).Alpha > 16)
                        borderVisiblePixels++;
                }

                for (var x = 0; x < bitmap.Width; x++)
                {
                    if (bitmap.GetPixel(x, i).Alpha > 16)
                        borderVisiblePixels++;
                    if (bitmap.GetPixel(x, bitmap.Height - 1 - i).Alpha > 16)
                        borderVisiblePixels++;
                }
            }

            Assert.True(borderVisiblePixels <= 8,
                $"{name}: у края ассета осталась резкая граница тушевого эффекта ({borderVisiblePixels} px).");
        }

        // Победа/поражение/ничья одного бойца стоят на одной опоре: стоящий выше
        // (≈480 px), опустившийся на колено заметно ниже (≈314 px) и не выглядит
        // увеличенной копией стоящего.
        foreach (var (stand, kneel) in new[]
                 {
                     ("AzureVictory", "AzureDefeat"),
                     ("VermilionVictory", "VermilionDefeat")
                 })
        {
            var standing = rects[stand];
            var kneeling = rects[kneel];
            Assert.InRange(standing.Height, 490, 520);
            Assert.InRange(kneeling.Height, 330, 345);
            Assert.True(kneeling.Height < standing.Height * 0.72,
                $"{kneel} должен быть заметно ниже {stand}.");
            Assert.InRange(kneeling.Top - standing.Top, 150, 180);
            Assert.InRange(standing.Top + standing.Height, 870, 910);
            Assert.InRange(kneeling.Top + kneeling.Height, 870, 900);
        }

        using var background = SKBitmap.Decode(Path.Combine(assetsDir, "results_background.jpg"));
        Assert.NotNull(background);
        Assert.Equal(1920, background.Width);
        Assert.Equal(1080, background.Height);
        Assert.Equal(255, background.GetPixel(0, 0).Alpha);

        // Кэш растров и освобождение при закрытии окна — по образцу подготовки боя.
        var assets = File.ReadAllText(Path.Combine(root, "src", "Kageyomi.App", "Views", "Screens", "ResultsAssets.cs"));
        var window = File.ReadAllText(Path.Combine(root, "src", "Kageyomi.App", "Views", "MainWindow.axaml.cs"));
        Assert.Contains("internal static int DecodeCount { get; private set; }", assets);
        Assert.Contains("AssetLoader.Open(new Uri(Root + file))", assets);
        Assert.Single(Regex.Matches(assets, @"new Bitmap\(stream\)"));
        Assert.Contains("ResultsAssets.Dispose();", window);
        foreach (var property in new[]
                 {
                     "Background", "AzureVictory", "AzureDraw", "AzureDefeat",
                     "VermilionVictory", "VermilionDraw", "VermilionDefeat"
                 })
        {
            Assert.Contains($"public static Bitmap {property} => Get(", assets);
        }
    }

    [Fact]
    public void ResultsViewContentMatchesConceptAndOmitsRemovedLabels()
    {
        var root = FindRepoRoot();
        var xaml = File.ReadAllText(Path.Combine(root, "src", "Kageyomi.App", "Views", "Screens", "ResultsView.axaml"));
        var code = File.ReadAllText(Path.Combine(root, "src", "Kageyomi.App", "Views", "Screens", "ResultsView.axaml.cs"));
        var document = XDocument.Parse(xaml);

        // Верхняя часть: крупный исход, имя победителя (при победе) и причина.
        foreach (var binding in new[]
                 {
                     "OutcomeTitle", "OutcomeHeadline", "ReasonCaption"
                 })
        {
            Assert.Contains($"Text=\"{{Binding {binding}}}\"", xaml);
        }

        // При ничьей имя победителя скрыто: «Силы равны» отсутствует, причина
        // поднимается под заголовок «Ничья», остальные элементы остаются на месте.
        var headlineElement = NamedElement(document, "OutcomeHeadlineText");
        Assert.Equal("{Binding !IsDraw}", headlineElement.Attribute("IsVisible")?.Value);
        Assert.Equal("{Binding OutcomeHeadline}", headlineElement.Attribute("Text")?.Value);
        Assert.Equal("{Binding ReasonCaption}", NamedElement(document, "ReasonText").Attribute("Text")?.Value);
        Assert.Contains("WinnerReasonTop = 394.0", code);
        Assert.Contains("DrawReasonTop = 324.0", code);
        Assert.Contains("DataContext is ResultsViewModel { IsDraw: true } ? DrawReasonTop : WinnerReasonTop", code);

        // Имена, здоровье и три реальных показателя из снимка.
        foreach (var binding in new[]
                 {
                     "PlayerOneName", "PlayerTwoName",
                     "PlayerOneHealth", "PlayerTwoHealth",
                     "PlayerOneHealthValue", "PlayerTwoHealthValue",
                     "PlayerOneMaxHealthValue", "PlayerTwoMaxHealthValue",
                     "ResultStats", "Caption", "Value", "Text"
                 })
        {
            Assert.Contains($"{{Binding {binding}}}", xaml);
        }

        // Удалённые из визуального представления подписи и поля.
        foreach (var removed in new[]
                 {
                     "Eyebrow", "EyebrowCaption", "Локальный матч", "ЛОКАЛЬНЫЙ МАТЧ", "Тренировка",
                     "Игрок 1", "Игрок 2", "ИГРОК 1", "ИГРОК 2",
                     "Победитель", "ПОБЕДИТЕЛЬ", "Получено урона",
                     "Силы равны", "OutcomeLine", "PlayerOneDamage", "PlayerTwoDamage"
                 })
        {
            Assert.DoesNotContain(removed, xaml, StringComparison.Ordinal);
        }

        // Типографика: Caveat для заголовка, имени победителя, имён и кнопок;
        // Lora для причины, здоровья, статистики и служебных подписей.
        var titleStart = xaml.IndexOf("TextBlock.result-title\"", StringComparison.Ordinal);
        Assert.True(titleStart >= 0);
        var titleStyle = xaml[titleStart..xaml.IndexOf("</Style>", titleStart, StringComparison.Ordinal)];
        Assert.Contains("{DynamicResource DisplayFont}", titleStyle);
        Assert.Contains("Value=\"158\"", titleStyle);
        Assert.Contains("TextBlock.result-headline\"", xaml);
        var headlineStart = xaml.IndexOf("TextBlock.result-headline\"", StringComparison.Ordinal);
        var headlineStyle = xaml[headlineStart..xaml.IndexOf("</Style>", headlineStart, StringComparison.Ordinal)];
        Assert.Contains("{DynamicResource DisplayFont}", headlineStyle);
        Assert.Contains("Value=\"70\"", headlineStyle);
        Assert.Contains("CharacterEllipsis", headlineStyle);
        Assert.Contains("Classes=\"typo-player-name result-player-name\"", xaml);
        Assert.Contains("Classes=\"typo-player-name result-player-name player-two\"", xaml);
        var playerStart = xaml.IndexOf("TextBlock.result-player-name\"", StringComparison.Ordinal);
        var playerStyle = xaml[playerStart..xaml.IndexOf("</Style>", playerStart, StringComparison.Ordinal)];
        Assert.Contains("Value=\"66\"", playerStyle);
        Assert.Contains("CharacterEllipsis", playerStyle);

        foreach (var styleName in new[]
                 {
                     "TextBlock.result-reason", "TextBlock.result-stat-label",
                     "TextBlock.result-stat-value"
                 })
        {
            var start = xaml.IndexOf(styleName + "\"", StringComparison.Ordinal);
            Assert.True(start >= 0, $"Не найден стиль {styleName}.");
            var style = xaml[start..xaml.IndexOf("</Style>", start, StringComparison.Ordinal)];
            Assert.Contains("{DynamicResource UiFont}", style);
            Assert.DoesNotContain("DisplayFont", style, StringComparison.Ordinal);
        }

        // Здоровье: подписи «Здоровье» больше нет. Имена и значения Lora стоят на
        // одной строке непосредственно над полосами: имена у внешних краёв колонок
        // (опущены на 56 px), значения зеркально прижаты к внутренним краям полос.
        Assert.DoesNotContain("Text=\"Здоровье\"", xaml);
        Assert.DoesNotContain("result-health-label", xaml, StringComparison.Ordinal);
        Assert.Equal(2, CountOccurrences(xaml, "Classes=\"result-health-value\""));
        var healthValueStart = xaml.IndexOf("TextBlock.result-health-value\"", StringComparison.Ordinal);
        Assert.True(healthValueStart >= 0);
        var healthValueStyle = xaml[healthValueStart..xaml.IndexOf("</Style>", healthValueStart, StringComparison.Ordinal)];
        Assert.Contains("{DynamicResource UiFont}", healthValueStyle);
        Assert.DoesNotContain("TextAlignment", healthValueStyle, StringComparison.Ordinal);
        Assert.DoesNotContain("HorizontalAlignment", healthValueStyle, StringComparison.Ordinal);

        var nameBlocks = document.Descendants()
            .Where(element => element.Name.LocalName == "TextBlock" &&
                              ((string?)element.Attribute("Classes") ?? string.Empty)
                                  .Contains("result-player-name", StringComparison.Ordinal))
            .ToList();
        var valueBlocks = document.Descendants()
            .Where(element => element.Name.LocalName == "TextBlock" &&
                              (string?)element.Attribute("Classes") == "result-health-value")
            .ToList();
        Assert.Equal(2, nameBlocks.Count);
        Assert.Equal(2, valueBlocks.Count);
        var playerOneName = nameBlocks[0];
        var playerTwoName = nameBlocks[1];
        var playerOneValue = valueBlocks[0];
        var playerTwoValue = valueBlocks[1];
        Assert.Equal("{Binding PlayerOneName}", playerOneName.Attribute("Text")?.Value);
        Assert.Equal("{Binding PlayerTwoName}", playerTwoName.Attribute("Text")?.Value);
        Assert.Equal("{Binding PlayerOneHealth}", playerOneValue.Attribute("Text")?.Value);
        Assert.Equal("{Binding PlayerTwoHealth}", playerTwoValue.Attribute("Text")?.Value);

        // Имена и значения — в одной строке Grid (Row 1), сразу над InkMeter (Row 2).
        foreach (var element in new[] { playerOneName, playerTwoName, playerOneValue, playerTwoValue })
            Assert.Equal("1", element.Attribute("Grid.Row")?.Value);
        foreach (var name in new[] { playerOneName, playerTwoName })
        {
            Assert.Equal("300", name.Attribute("Width")?.Value);
            Assert.Equal("Top", name.Attribute("VerticalAlignment")?.Value);
            Assert.Equal("0,-20,0,0", name.Attribute("Margin")?.Value);
        }

        Assert.Equal("Left", playerOneName.Attribute("HorizontalAlignment")?.Value);
        Assert.Equal("Right", playerTwoName.Attribute("HorizontalAlignment")?.Value);

        // Значение первого игрока — к правому краю его полосы, второго — к левому.
        Assert.Equal("Right", playerOneValue.Attribute("HorizontalAlignment")?.Value);
        Assert.Equal("Right", playerOneValue.Attribute("TextAlignment")?.Value);
        Assert.Equal("0,4,4,0", playerOneValue.Attribute("Margin")?.Value);
        Assert.Equal("Left", playerTwoValue.Attribute("HorizontalAlignment")?.Value);
        Assert.Equal("Left", playerTwoValue.Attribute("TextAlignment")?.Value);
        Assert.Equal("4,4,0,0", playerTwoValue.Attribute("Margin")?.Value);

        // Две колонки здоровья с существующим InkMeter (hb_*) и цветами владельцев.
        var inkMeters = Regex.Matches(xaml, "<views:InkMeter\\b[^>]*>");
        Assert.Equal(2, inkMeters.Count);
        Assert.Equal(2, CountOccurrences(xaml, "Gauge=\"Health\""));
        var firstMeter = inkMeters[0].Value;
        var secondMeter = inkMeters[1].Value;
        Assert.Contains("Red=\"False\"", firstMeter);
        Assert.DoesNotContain("Red=\"True\"", firstMeter);
        Assert.Contains("Red=\"True\"", secondMeter);
        Assert.DoesNotContain("Red=\"False\"", secondMeter);
        foreach (var (tag, valueBinding, maximumBinding, automationName) in new[]
                 {
                     (firstMeter, "PlayerOneHealthValue", "PlayerOneMaxHealthValue", "Здоровье игрока 1"),
                     (secondMeter, "PlayerTwoHealthValue", "PlayerTwoMaxHealthValue", "Здоровье игрока 2")
                 })
        {
            Assert.Contains($"Value=\"{{Binding {valueBinding}}}\"", tag);
            Assert.Contains($"Maximum=\"{{Binding {maximumBinding}}}\"", tag);
            Assert.Contains($"AutomationProperties.Name=\"{automationName}\"", tag);
            Assert.Contains("Height=\"50\" MinHeight=\"50\" MaxHeight=\"50\"", tag);
        }

        // Единая строка из трёх показателей между кистевыми линиями, без плашки.
        Assert.Contains("ItemsSource=\"{Binding ResultStats}\"", xaml);
        Assert.Contains("<UniformGrid Columns=\"3\" Rows=\"1\" />", xaml);
        Assert.Contains("Classes=\"result-stats-rule\"", xaml);
        Assert.Contains("Classes=\"result-stats-separator\"", xaml);
        Assert.Contains("Border.result-stats-rule\"", xaml);
        Assert.Contains("Border.result-stats-separator\"", xaml);
        Assert.Contains("Classes=\"result-stat-label\"", xaml);
        Assert.Contains("Classes=\"result-stat-value\"", xaml);
        Assert.Equal(2, CountOccurrences(xaml, "Classes=\"result-stats-rule\""));
        Assert.Equal(2, CountOccurrences(xaml, "Classes=\"result-stats-separator\""));
    }

    [Fact]
    public void ResultsViewUsesSharedBrushButtonsAndKeepsNavigationEvents()
    {
        var root = FindRepoRoot();
        var xamlPath = Path.Combine(root, "src", "Kageyomi.App", "Views", "Screens", "ResultsView.axaml");
        var codePath = Path.Combine(root, "src", "Kageyomi.App", "Views", "Screens", "ResultsView.axaml.cs");
        var xaml = File.ReadAllText(xamlPath);
        var code = File.ReadAllText(codePath);
        var document = XDocument.Parse(xaml);

        string ButtonBlock(string name)
        {
            var start = xaml.IndexOf($"x:Name=\"{name}\"", StringComparison.Ordinal);
            Assert.True(start >= 0, $"Кнопка {name} не найдена в разметке.");
            var end = xaml.IndexOf("</Button>", start, StringComparison.Ordinal);
            Assert.True(end > start, $"Разметка кнопки {name} не закрыта.");
            return xaml[start..end];
        }

        // «В главное меню» — нижний левый угол, чёрный кистевой мазок при наведении/фокусе.
        var mainMenu = ButtonBlock("MainMenuButton");
        Assert.Contains("Classes=\"brush-button\"", mainMenu);
        Assert.Contains("Canvas.Left=\"40\" Canvas.Top=\"942\"", mainMenu);
        Assert.Contains("Width=\"360\" Height=\"88\"", mainMenu);
        Assert.Contains("Click=\"OnMainMenu\"", mainMenu);
        Assert.Contains("AutomationProperties.Name=\"В главное меню\"", mainMenu);
        Assert.Contains("Text=\"В главное меню\"", mainMenu);
        Assert.Contains("Classes=\"typo-display brush-button-label\"", mainMenu);
        Assert.Contains("MatchSetupAssets.ButtonBack", mainMenu);
        Assert.Contains("Classes=\"button-paper-wash\"", mainMenu);
        Assert.DoesNotContain("washi-", mainMenu, StringComparison.Ordinal);

        // «Реванш» — нижний правый угол, киноварный мазок при наведении/фокусе.
        var rematch = ButtonBlock("RematchButton");
        Assert.Contains("Classes=\"brush-button\"", rematch);
        Assert.Contains("Canvas.Left=\"1520\" Canvas.Top=\"942\"", rematch);
        Assert.Contains("Width=\"360\" Height=\"88\"", rematch);
        Assert.Contains("Click=\"OnRematch\"", rematch);
        Assert.Contains("IsEnabled=\"{Binding CanRequestRematch}\"", rematch);
        Assert.Contains("AutomationProperties.Name=\"{Binding RematchButtonLabel}\"", rematch);
        Assert.Contains("Text=\"{Binding RematchButtonLabel}\"", rematch);
        var localResults = new ResultsViewModel(
            CreateFinalSnapshot(MatchOutcome.Knockout(PlayerId.Player1)),
            "Ая",
            "Рэн");
        Assert.True(localResults.CanRequestRematch);
        Assert.Equal("Реванш", localResults.RematchButtonLabel);
        Assert.Contains("Classes=\"typo-display brush-button-label\"", rematch);
        Assert.Contains("MatchSetupAssets.ButtonStart", rematch);
        Assert.Contains("Classes=\"button-paper-wash\"", rematch);
        Assert.DoesNotContain("washi-", rematch, StringComparison.Ordinal);

        // Необязательный повтор остаётся скрытым до интеграции записи повтора.
        var replay = ButtonBlock("ReplayButton");
        Assert.Contains("Classes=\"brush-button\"", replay);
        Assert.Contains("IsVisible=\"{Binding CanReplay}\"", replay);
        Assert.Contains("Click=\"OnReplay\"", replay);
        Assert.Contains("AutomationProperties.Name=\"Смотреть повтор\"", replay);
        Assert.Contains("Text=\"Смотреть повтор\"", replay);
        Assert.Contains("Classes=\"typo-display brush-button-label\"", replay);

        Assert.Equal(3, CountOccurrences(xaml, "Classes=\"brush-button\""));
        Assert.Equal(3, CountOccurrences(xaml, "Classes=\"button-paper-wash\""));
        Assert.DoesNotContain("washi-btn", xaml, StringComparison.Ordinal);
        Assert.DoesNotContain("washi-underline-btn", xaml, StringComparison.Ordinal);
        Assert.DoesNotContain("ToolTip", xaml, StringComparison.Ordinal);

        // Состояния кнопок повторяют утверждённую подготовку боя: покой — только тушь,
        // наведение/фокус — мазок и светлая подпись, нажатие — приглушение.
        foreach (var selector in new[]
                 {
                     "Button.brush-button",
                     "Button.brush-button Image.brush-surface",
                     "Button.brush-button:pointerover Image.brush-surface",
                     "Button.brush-button:focus-visible Image.brush-surface",
                     "Button.brush-button:pressed Image.brush-surface",
                     "Button.brush-button:disabled Image.brush-surface",
                     "Button.brush-button:pointerover TextBlock.brush-button-label",
                     "Button.brush-button:focus-visible TextBlock.brush-button-label",
                     "Button.brush-button:pressed TextBlock.brush-button-label",
                     "Button.brush-button:disabled TextBlock.brush-button-label",
                     "TextBlock.brush-button-label",
                     "Ellipse.button-paper-wash"
                 })
        {
            Assert.Contains($"<Style Selector=\"{selector}\">", xaml);
        }
        Assert.Contains("<Setter Property=\"Opacity\" Value=\"1\" />", xaml);
        Assert.Contains("<Setter Property=\"Opacity\" Value=\"0.90\" />", xaml);
        Assert.Contains("<Setter Property=\"Foreground\" Value=\"#F3E2C2\" />", xaml);
        Assert.Contains("<Setter Property=\"Foreground\" Value=\"#DCC39A\" />", xaml);
        Assert.Contains("<Setter Property=\"FontSize\" Value=\"56\" />", xaml);

        // События навигации и фокус сохранены; Esc по-прежнему обрабатывает MainWindow.
        Assert.Contains("RematchRequested?.Invoke(this, new RoutedEventArgs())", code);
        Assert.Contains("MainMenuRequested?.Invoke(this, new RoutedEventArgs())", code);
        Assert.Contains("DataContext is ResultsViewModel { CanReplay: true }", code);
        Assert.Contains("ReplayRequested?.Invoke(this, new RoutedEventArgs())", code);
        Assert.Contains("RematchButton.Focus(NavigationMethod.Unspecified)", code);
        Assert.Contains("ReplayButton.Focus(NavigationMethod.Unspecified)", code);
        Assert.DoesNotContain("WashiStroke", code, StringComparison.Ordinal);
        Assert.DoesNotContain("Key.Escape", code, StringComparison.Ordinal);

        // Порядок вкладок и подписанные кнопки доступны из разметки.
        foreach (var button in new[] { "MainMenuButton", "RematchButton", "ReplayButton" })
            Assert.NotNull(NamedElement(document, button));
    }

    private static XElement NamedElement(XDocument document, string name) =>
        document.Descendants().Single(element =>
            (string?)element.Attribute(XName.Get("Name", "http://schemas.microsoft.com/winfx/2006/xaml")) == name);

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
