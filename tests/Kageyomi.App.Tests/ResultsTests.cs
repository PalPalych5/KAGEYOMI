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
