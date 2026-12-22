using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Avalonia.Threading;
using Kageyomi.App.Audio;
using Kageyomi.App.Models;
using Kageyomi.App.ViewModels;
using Kageyomi.Core;
using Kageyomi.Core.Multiplayer;
using Xunit;

namespace Kageyomi.App.Tests;

[CollectionDefinition("AvaloniaDispatcher", DisableParallelization = true)]
public sealed class AvaloniaDispatcherCollection
{
}

[Collection("AvaloniaDispatcher")]
public sealed class AvaloniaDispatcherAudioTests
{
    [Fact]
    public async Task NetworkEventsFromBackgroundThreadAreMarshaledThroughRealAvaloniaDispatcher()
    {
        AvaloniaDispatcherTestHost.EnsureStarted();
        string settingsPath = System.IO.Path.Combine(
            System.IO.Path.GetTempPath(),
            $"kageyomi-dispatcher-{Guid.NewGuid():N}.json");
        var model = new MainViewModel(settingsPath);
        var audio = new RecordingGameAudio();
        var finished = new TaskCompletionSource<MatchOutcome>(
            TaskCreationOptions.RunContinuationsAsynchronously);
        FakeNetworkMatchSession? session = null;
        NetworkResolvedTurn? resolved = null;

        try
        {
            Dispatcher.UIThread.Invoke(() =>
            {
                Assert.True(Dispatcher.UIThread.CheckAccess());
                model.AttachGameAudio(audio);
                var engine = new SimulationEngine();
                var initial = engine.CreateSnapshot(engine.CreateInitialState());
                session = new FakeNetworkMatchSession(initial, PlayerId.Player2);
                model.StartPreparedLan(session);
                model.Battle!.MatchFinished += outcome => finished.TrySetResult(outcome);

                var hit = new CombatEvent
                {
                    FrameIndex = 1,
                    Type = CombatEventType.Hit,
                    ActorId = PlayerId.Player1,
                    TargetId = PlayerId.Player2,
                    ActionId = "quick_strike",
                    DamageDealt = 6
                };
                var finishedState = engine.CreateInitialState();
                finishedState.FrameIndex = 1;
                finishedState.TurnIndex = 2;
                finishedState.MatchStatus = MatchStatus.Finished;
                finishedState.Outcome = MatchOutcome.Knockout(PlayerId.Player1);
                finishedState.PendingDecisionWindow = null;
                var finalSnapshot = SnapshotMapper.CreateSnapshot(finishedState, events: new[] { hit });
                resolved = new NetworkResolvedTurn(
                    initial.ActiveDecisionWindow!,
                    Array.Empty<PlayerChoice>(),
                    new[] { finalSnapshot },
                    new[] { hit },
                    SimulationStopReason.MatchFinished,
                    finishedState.Outcome);
            });

            Exception? backgroundFailure = null;
            var background = new Thread(() =>
            {
                try
                {
                    session!.RaiseTurnResolved(resolved!);
                }
                catch (Exception error)
                {
                    backgroundFailure = error;
                }
            });
            background.Start();
            Assert.True(background.Join(TimeSpan.FromSeconds(5)));
            Assert.Null(backgroundFailure);
            await finished.Task.WaitAsync(TimeSpan.FromSeconds(5));

            Dispatcher.UIThread.Invoke(() =>
            {
                Assert.True(model.Battle!.IsMatchFinished);
                Assert.Equal(1, audio.CombatCues.Count(cue => cue == AudioCombatCue.HitLight));
                Assert.Equal(1, audio.CombatCues.Count(cue => cue == AudioCombatCue.MatchDefeat));
                Assert.NotEmpty(audio.CombatThreadIds);
                Assert.All(audio.CombatThreadIds, id => Assert.Equal(AvaloniaDispatcherTestHost.ThreadId, id));
                Assert.Contains(audio.PlaybackContexts, context => context.MatchPhase == AudioMatchPhase.Finished);
            });
        }
        finally
        {
            Dispatcher.UIThread.Invoke(() => model.Dispose());
            try
            {
                if (System.IO.File.Exists(settingsPath))
                    System.IO.File.Delete(settingsPath);
            }
            catch (System.IO.IOException)
            {
            }
        }
    }

    private sealed class FakeNetworkMatchSession : INetworkMatchSession
    {
        public FakeNetworkMatchSession(FrameSnapshot snapshot, PlayerId localPlayerId)
        {
            CurrentSnapshot = snapshot;
            LocalPlayerId = localPlayerId;
        }

        public NetworkSessionRole Role => NetworkSessionRole.Client;
        public PlayerId LocalPlayerId { get; }
        public string HostPlayerName => "Хост";
        public string ClientPlayerName => "Клиент";
        public NetworkSessionStatus Status { get; set; } = NetworkSessionStatus.InMatch;
        public FrameSnapshot? CurrentSnapshot { get; set; }
        public DecisionWindow? CurrentWindow => CurrentSnapshot?.ActiveDecisionWindow;
        public bool IsFinished { get; set; }
        public bool IsAwaitingLocalChoice { get; set; } = true;
        public bool HasSubmittedLocalChoice { get; set; }
        public bool IsOpponentReady => false;
        public bool LocalRematchRequested => false;
        public bool OpponentRematchRequested => false;
        public string? LastError => null;
        public GameState? GetPublicStateCopy() => null;
        public MatchRecord? GetMatchRecordCopy() => null;

        public event Action? StateChanged { add { } remove { } }
        public event Action<NetworkResolvedTurn>? TurnResolved;
        public event Action<string>? ChoiceRejected { add { } remove { } }
        public event Action? MatchReset { add { } remove { } }
        public event Action<string>? Disconnected { add { } remove { } }

        public void RaiseTurnResolved(NetworkResolvedTurn turn)
        {
            CurrentSnapshot = turn.FinalSnapshot;
            IsFinished = turn.FinalSnapshot.MatchStatus == MatchStatus.Finished;
            IsAwaitingLocalChoice = false;
            TurnResolved?.Invoke(turn);
        }

        public Task<ValidationResult> SubmitLocalChoiceAsync(
            int turnIndex,
            int frameIndex,
            DecisionChoice choice,
            CancellationToken cancellationToken = default) =>
            Task.FromResult(ValidationResult.Ok());

        public Task RequestRematchAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task DeclineRematchAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task DisconnectAsync(string? reason = null) => Task.CompletedTask;
        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }
}
