using Xunit;
using Kageyomi.App.Multiplayer;
using Kageyomi.App.ViewModels;
using Kageyomi.Core;

namespace Kageyomi.App.Tests;

public sealed class BattleLifecycleTests
{
    private static BattleViewModel CreateBattle(int timeLimit = SimulationConstants.DefaultMatchTimeLimitFrames) =>
        new(() => new LocalMatchSession(timeLimitFrames: timeLimit),
            () => new FramePlaybackController((_, _) => Task.CompletedTask));

    private static Task SubmitWait(BattleViewModel battle)
    {
        battle.SelectAction(battle.ActionGroups.SelectMany(g => g.Options).Single(a => a.Key == "wait"));
        Assert.True(battle.CanLockIn);
        return battle.LockInAsync();
    }

    [Fact]
    public async Task PauseBlocksInputAndHandoffWithoutLosingSelection()
    {
        using var battle = CreateBattle();
        var wait = battle.ActionGroups.SelectMany(g => g.Options).Single(a => a.Key == "wait");
        battle.SelectAction(wait);
        battle.SetPlaybackPaused(true);
        Assert.False(battle.CanEdit);
        Assert.False(battle.CanLockIn);
        await battle.LockInAsync();
        Assert.Equal(0, battle.Frame);
        Assert.False(battle.IsHandoff);
        battle.SetPlaybackPaused(false);
        Assert.Same(wait, battle.SelectedAction);
        Assert.True(battle.CanLockIn);
        await battle.LockInAsync();
        Assert.True(battle.IsHandoff);
        battle.SetPlaybackPaused(true);
        Assert.False(battle.CanAcceptHandoff);
        battle.AcceptHandoff();
        Assert.True(battle.IsHandoff);
        battle.SetPlaybackPaused(false);
        battle.AcceptHandoff();
        Assert.True(battle.IsRedActive);
        Assert.Null(battle.SelectedAction);
    }

    [Fact]
    public async Task RestartClearsHiddenChoicesAndPauseStateIsPreserved()
    {
        using var battle = CreateBattle();
        await SubmitWait(battle);
        Assert.True(battle.IsHandoff);
        battle.SetPlaybackPaused(true);
        battle.RestartMatch();
        Assert.False(battle.IsHandoff);
        Assert.False(battle.CanEdit);
        Assert.Equal(0, battle.Frame);
        Assert.Equal(1, battle.Turn);
        Assert.Equal(MatchClockExpectation.AtElapsedFrame(), battle.Timer);
        battle.SetPlaybackPaused(false);
        Assert.True(battle.IsBlueActive);
        await SubmitWait(battle);
        battle.AcceptHandoff();
        await SubmitWait(battle);
        Assert.Equal(6, battle.Frame);
        Assert.Equal(2, battle.Turn);
    }

    [Fact]
    public async Task TimeoutPublishesOutcomeAndRestartAllowsNewMatch()
    {
        using var battle = CreateBattle(4);
        await SubmitWait(battle);
        battle.AcceptHandoff();
        await SubmitWait(battle);
        Assert.Equal(4, battle.Frame);
        Assert.Equal("00:00", battle.Timer);
        Assert.True(battle.IsMatchFinished);
        Assert.True(battle.ShowTerminalStatus);
        Assert.False(battle.ShowResolutionStatus);
        Assert.Equal("Время вышло. Ничья.", battle.TerminalStatus);
        Assert.False(battle.CanEdit);
        Assert.False(battle.CanAcceptHandoff);
        battle.RestartMatch();
        Assert.False(battle.IsMatchFinished);
        Assert.False(battle.ShowTerminalStatus);
        Assert.True(battle.IsBlueActive);
        Assert.Equal(0, battle.Frame);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task CancelDuringPlaybackNeverPublishesOldFrames(bool restart)
    {
        var entered = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        int players = 0;
        var battle = new BattleViewModel(() => new LocalMatchSession(), () =>
        {
            if (++players > 1) return new FramePlaybackController((_, _) => Task.CompletedTask);
            return new FramePlaybackController(async (_, token) =>
            {
                entered.TrySetResult(true);
                await release.Task.WaitAsync(token);
            });
        });
        await SubmitWait(battle);
        battle.AcceptHandoff();
        var pending = SubmitWait(battle);
        try
        {
            await entered.Task.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
            Assert.True(battle.IsTurnRunning);
            Assert.True(battle.ShowResolutionStatus);
            Assert.False(battle.CanEdit);
            Assert.Equal(0, battle.Frame);
            if (restart) battle.RestartMatch();
            else battle.Stop();
            await pending.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
            Assert.Equal(0, battle.Frame);
            Assert.False(battle.IsTurnRunning);
            Assert.False(battle.ShowResolutionStatus);
            Assert.Equal(restart, battle.CanEdit);
            Assert.Null(battle.TurnError);
            if (restart)
            {
                await SubmitWait(battle);
                battle.AcceptHandoff();
                await SubmitWait(battle);
                Assert.Equal(6, battle.Frame);
            }
        }
        finally
        {
            release.TrySetResult(true);
            battle.Stop();
        }
    }

    [Fact]
    public async Task RestartDuringCoreCalculationDoesNotWaitForOldWorker()
    {
        using var simulator = new BlockingSimulator();
        int sessions = 0;
        using var battle = new BattleViewModel(() => ++sessions == 1
                ? new LocalMatchSession(simulator) : new LocalMatchSession(),
            () => new FramePlaybackController((_, _) => Task.CompletedTask));
        await SubmitWait(battle);
        battle.AcceptHandoff();
        var pending = SubmitWait(battle);
        try
        {
            await simulator.Entered.Task.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
            Assert.True(battle.IsTurnRunning);
            battle.RestartMatch();
            // Фоновый расчёт намеренно остаётся заблокированным.
            await pending.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
            Assert.True(battle.IsBlueActive);
            Assert.Equal(0, battle.Frame);
            await SubmitWait(battle);
            battle.AcceptHandoff();
            await SubmitWait(battle);
            Assert.Equal(6, battle.Frame);
            simulator.Release.Set();
            await simulator.Completed.Task.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
            Assert.Equal(6, battle.Frame);
            Assert.Equal(2, battle.Turn);
            Assert.Null(battle.TurnError);
        }
        finally
        {
            simulator.Release.Set();
            battle.Stop();
        }
    }

    [Fact]
    public async Task SimulationFailureRequiresRestartAndShowsAnError()
    {
        using var simulator = new BlockingSimulator { ThrowOnResolve = true };
        simulator.Release.Set();
        int sessions = 0;
        using var battle = new BattleViewModel(() => ++sessions == 1
                ? new LocalMatchSession(simulator) : new LocalMatchSession(),
            () => new FramePlaybackController((_, _) => Task.CompletedTask));
        await SubmitWait(battle);
        battle.AcceptHandoff();
        await SubmitWait(battle);
        Assert.NotNull(battle.TurnError);
        Assert.True(battle.ShowTerminalStatus);
        Assert.False(battle.ShowResolutionStatus);
        Assert.False(battle.IsMatchFinished);
        Assert.False(battle.CanEdit);
        Assert.Equal(0, battle.Frame);
        battle.RestartMatch();
        Assert.Null(battle.TurnError);
        Assert.True(battle.CanEdit);
    }

    private sealed class BlockingSimulator : IGameSimulator, IDisposable
    {
        private readonly SimulationEngine _engine = new();
        public TaskCompletionSource<bool> Entered { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource<bool> Completed { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public ManualResetEventSlim Release { get; } = new(false);
        public bool ThrowOnResolve { get; init; }
        public void Dispose() => Release.Dispose();

        public GameState CreateInitialState(int timeLimitFrames = SimulationConstants.DefaultMatchTimeLimitFrames) =>
            _engine.CreateInitialState(timeLimitFrames);
        public FrameSnapshot CreateSnapshot(GameState state, IReadOnlyList<CombatEvent>? events = null) =>
            _engine.CreateSnapshot(state, events);
        public IReadOnlyList<AvailableChoice> GetAvailableChoices(GameState state, PlayerId playerId) =>
            _engine.GetAvailableChoices(state, playerId);
        public ValidationResult ValidateChoice(GameState state, PlayerId playerId, DecisionChoice choice) =>
            _engine.ValidateChoice(state, playerId, choice);
        public PredictionResult Predict(PredictionRequest request) => _engine.Predict(request);
        public SimulationResult ApplyChoicesAndSimulate(GameState state, IReadOnlyList<PlayerChoice> choices)
        {
            Entered.TrySetResult(true);
            try
            {
                if (!Release.Wait(TimeSpan.FromSeconds(15))) throw new TimeoutException();
                if (ThrowOnResolve) throw new InvalidOperationException("Test simulation failure");
                return _engine.ApplyChoicesAndSimulate(state, choices);
            }
            finally { Completed.TrySetResult(true); }
        }
    }
}
