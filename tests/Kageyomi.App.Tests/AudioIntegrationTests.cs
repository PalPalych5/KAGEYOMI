using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Kageyomi.App.Audio;
using Kageyomi.App.Models;
using Kageyomi.App.Multiplayer;
using Kageyomi.App.ViewModels;
using Kageyomi.Core;
using Kageyomi.Core.Multiplayer;
using Xunit;

namespace Kageyomi.App.Tests;

[Collection(AvaloniaUiTestCollection.Name)]
public sealed class AudioIntegrationTests : IDisposable
{
    private readonly List<string> _paths = new();

    private string CreateSettingsPath()
    {
        string path = Path.Combine(Path.GetTempPath(), $"kageyomi-audio-it-{Guid.NewGuid():N}.json");
        _paths.Add(path);
        return path;
    }

    [Fact]
    public void CoordinatorFollowsNavigationPauseAndLocalRestart()
    {
        var model = new MainViewModel(CreateSettingsPath());
        var audio = new RecordingGameAudio();
        try
        {
            model.AttachGameAudio(audio);
            Assert.Equal(new[] { AudioMusicTrack.Menu }, audio.Music);
            Assert.Equal(new[] { AudioAmbienceTrack.Menu }, audio.Ambience);
            Assert.Single(audio.AppliedSettings);
            Assert.Equal(AudioSettings.Default, audio.AppliedSettings[0]);

            Assert.True(model.OpenMatchSetup(training: false));
            Assert.All(audio.Music, track => Assert.Equal(AudioMusicTrack.Menu, track));
            Assert.All(audio.Ambience, track => Assert.Equal(AudioAmbienceTrack.Menu, track));

            model.StartPreparedLocal(timeLimitFrames: 1);
            Assert.Equal(AppScreen.Battle, model.CurrentScreen);
            Assert.Equal(AudioMusicTrack.Battle, audio.Music[^1]);
            Assert.Equal(AudioAmbienceTrack.Battle, audio.Ambience[^1]);
            Assert.Equal(1, audio.CombatCues.Count(cue => cue == AudioCombatCue.MatchStart));

            model.IsBattleMenuOpen = true;
            Assert.True(audio.PauseStates[^1]);
            model.Battle!.RestartMatch();
            Assert.Equal(1, audio.CombatCues.Count(cue => cue == AudioCombatCue.MatchStart));

            model.IsBattleMenuOpen = false;
            Assert.False(audio.PauseStates[^1]);
            Assert.Equal(2, audio.CombatCues.Count(cue => cue == AudioCombatCue.MatchStart));

            model.IsBattleMenuOpen = true;
            model.ReturnToMenu();
            Assert.Equal(AppScreen.MainMenu, model.CurrentScreen);
            Assert.Equal(AudioMusicTrack.Menu, audio.Music[^1]);
            Assert.Equal(AudioAmbienceTrack.Menu, audio.Ambience[^1]);
            Assert.False(audio.PauseStates[^1]);
            Assert.Null(model.Battle);
        }
        finally
        {
            model.Dispose();
        }
        Assert.True(audio.IsDisposed);
    }

    [Fact]
    public void FinishedMatchAndRematchTriggerOutcomeAndStartOnce() => UiTestThread.Run(async () =>
    {
        var model = new MainViewModel(CreateSettingsPath());
        var audio = new RecordingGameAudio();
        try
        {
            model.AttachGameAudio(audio);
            model.StartPreparedLocal(timeLimitFrames: 1);
            var battle = model.Battle!;
            Assert.Equal(1, audio.CombatCues.Count(cue => cue == AudioCombatCue.MatchStart));

            await CompleteWaitTurnAsync(battle);
            Assert.True(battle.IsMatchFinished);
            Assert.Equal(1, audio.CombatCues.Count(cue => cue == AudioCombatCue.MatchDraw));

            battle.PlayerOneName = "Новое имя";
            Assert.Equal(1, audio.CombatCues.Count(cue => cue == AudioCombatCue.MatchDraw));

            var results = new ResultsViewModel(
                battle.Snapshot,
                battle.PlayerOneName,
                battle.PlayerTwoName);
            model.ShowResults(results);
            Assert.Equal(AppScreen.Results, model.CurrentScreen);
            Assert.Equal(AudioMusicTrack.Menu, audio.Music[^1]);
            Assert.Equal(AudioAmbienceTrack.Menu, audio.Ambience[^1]);

            battle.RestartMatch();
            Assert.Equal(1, audio.CombatCues.Count(cue => cue == AudioCombatCue.MatchStart));
            model.DismissResults();
            Assert.Equal(AppScreen.Battle, model.CurrentScreen);
            Assert.Equal(AudioMusicTrack.Battle, audio.Music[^1]);
            Assert.Equal(2, audio.CombatCues.Count(cue => cue == AudioCombatCue.MatchStart));
        }
        finally
        {
            model.Dispose();
        }
    });

    [Fact]
    public void AttachedAudioReceivesVolumeUpdatesAndSettingsSurviveRestart()
    {
        string settingsPath = CreateSettingsPath();
        var first = new RecordingGameAudio();
        var model = new MainViewModel(settingsPath);
        model.AttachGameAudio(first);
        try
        {
            Assert.Single(first.AppliedSettings);
            Assert.Equal(AudioSettings.Default, first.AppliedSettings[0]);

            model.Settings.MusicVolume = 33;
            model.Settings.CombatSfxVolume = 44;
            model.Settings.UiSfxVolume = 55;
            Assert.Equal(4, first.AppliedSettings.Count);
            Assert.Equal(33, first.AppliedSettings[^1].MusicVolume);
            Assert.Equal(44, first.AppliedSettings[^1].CombatSfxVolume);
            Assert.Equal(55, first.AppliedSettings[^1].UiSfxVolume);
            model.FlushPendingSettingsSave();
        }
        finally
        {
            model.Dispose();
        }

        var second = new RecordingGameAudio();
        using (var reloaded = new MainViewModel(settingsPath))
        {
            reloaded.AttachGameAudio(second);
            Assert.Equal(33, second.AppliedSettings[0].MusicVolume);
            Assert.Equal(44, second.AppliedSettings[0].CombatSfxVolume);
            Assert.Equal(55, second.AppliedSettings[0].UiSfxVolume);
        }
    }

    [Fact]
    public async Task BattleViewModelPublishesEachCombatEventAndFrameOnlyOnce()
    {
        var engine = new SimulationEngine();
        var state = CreateCloseState(engine);
        var battle = new BattleViewModel(
            () => new LocalMatchSession(engine, state.Clone()),
            () => new FramePlaybackController((_, _) => Task.CompletedTask));

        var frameIndices = new List<int>();
        var events = new List<CombatEvent>();
        battle.FrameDisplayed += frame => frameIndices.Add(frame.FrameIndex);
        battle.CombatEventsPublished += published => events.AddRange(published);
        try
        {
            battle.SelectAction(FindAction(battle, "quick-strike"));
            await battle.LockInAsync();
            Assert.True(battle.IsHandoff);
            battle.AcceptHandoff();
            battle.SelectAction(FindAction(battle, "wait"));
            await battle.LockInAsync();

            Assert.NotEmpty(frameIndices);
            Assert.Contains(events, combatEvent => combatEvent.Type == CombatEventType.Hit);
            int frameCount = frameIndices.Count;
            int eventCount = events.Count;

            battle.PlayerOneName = "Переименован";
            Assert.Equal(frameCount, frameIndices.Count);
            Assert.Equal(eventCount, events.Count);
            Assert.Equal(events.Count, events.Distinct().Count());
        }
        finally
        {
            battle.Stop();
        }
    }

    [Fact]
    public void RealCombatFramesDriveAttackAndHitCuesThroughBattleAudioFeed() => UiTestThread.Run(async () =>
    {
        var engine = new SimulationEngine();
        var state = CreateCloseState(engine);
        var battle = new BattleViewModel(
            () => new LocalMatchSession(engine, state.Clone()),
            () => new FramePlaybackController((_, _) => Task.CompletedTask));
        var audio = new RecordingGameAudio();
        var feed = new BattleAudioFeed(audio);
        battle.FrameDisplayed += feed.OnFrameDisplayed;
        battle.CombatEventsPublished += feed.OnCombatEvents;
        try
        {
            battle.SelectAction(FindAction(battle, "quick-strike"));
            await battle.LockInAsync();
            battle.AcceptHandoff();
            battle.SelectAction(FindAction(battle, "wait"));
            await battle.LockInAsync();

            Assert.Equal(1, audio.CombatCues.Count(cue => cue == AudioCombatCue.AttackLight));
            Assert.Equal(1, audio.CombatCues.Count(cue => cue == AudioCombatCue.HitLight));
        }
        finally
        {
            battle.Stop();
        }
    });

    [Fact]
    public void RealBlockEventDrivesBlockCueThroughBattleAudioFeed() => UiTestThread.Run(async () =>
    {
        var engine = new SimulationEngine();
        var state = CreateCloseState(engine);
        var battle = new BattleViewModel(
            () => new LocalMatchSession(engine, state.Clone()),
            () => new FramePlaybackController((_, _) => Task.CompletedTask));
        var audio = new RecordingGameAudio();
        var feed = new BattleAudioFeed(audio);
        battle.FrameDisplayed += feed.OnFrameDisplayed;
        battle.CombatEventsPublished += feed.OnCombatEvents;
        try
        {
            battle.SelectAction(FindAction(battle, "quick-strike"));
            await battle.LockInAsync();
            battle.AcceptHandoff();
            battle.SelectAction(FindAction(battle, "high-block"));
            await battle.LockInAsync();

            Assert.Contains(AudioCombatCue.AttackLight, audio.CombatCues);
            Assert.Contains(AudioCombatCue.Block, audio.CombatCues);
            Assert.DoesNotContain(AudioCombatCue.HitLight, audio.CombatCues);
        }
        finally
        {
            battle.Stop();
        }
    });

    [Fact]
    public void CoordinatorForwardsRealLocalBattleAttackCue() => UiTestThread.Run(async () =>
    {
        var model = new MainViewModel(CreateSettingsPath());
        var audio = new RecordingGameAudio();
        try
        {
            model.AttachGameAudio(audio);
            model.StartPreparedLocal(timeLimitFrames: 120);
            var battle = model.Battle!;
            battle.SelectAction(FindAction(battle, "quick-strike"));
            Assert.True(battle.CanLockIn);
            await battle.LockInAsync();
            Assert.True(battle.IsHandoff);
            battle.AcceptHandoff();
            Assert.True(battle.CanEdit);
            battle.SelectAction(FindAction(battle, "wait"));
            Assert.True(battle.CanLockIn);
            await battle.LockInAsync();

            Assert.Null(battle.TurnError);
            Assert.Contains(AudioCombatCue.AttackLight, audio.CombatCues);
            Assert.DoesNotContain(AudioCombatCue.HitLight, audio.CombatCues);
        }
        finally
        {
            model.Dispose();
        }
    });

    [Fact]
    public void NetworkInputRejectionPlaysDeniedThroughCoordinator() => UiTestThread.Run(async () =>
    {
        var engine = new SimulationEngine();
        var initial = engine.CreateSnapshot(engine.CreateInitialState());
        var session = new FakeNetworkMatchSession(initial, PlayerId.Player1)
        {
            SubmitHandler = (_, _, _) =>
                Task.FromResult(ValidationResult.Fail(UnavailableReason.NotInDecisionWindow, "Отклонено хостом."))
        };
        var model = new MainViewModel(CreateSettingsPath());
        var audio = new RecordingGameAudio();
        try
        {
            model.AttachGameAudio(audio);
            model.StartPreparedLan(session, action => action());
            var battle = model.Battle!;
            Assert.True(battle.IsNetworked);
            Assert.Equal(PlayerId.Player1, battle.LocalPlayerId);

            battle.SelectAction(FindAction(battle, "wait"));
            Assert.True(battle.CanLockIn);
            await battle.LockInAsync();

            Assert.Contains(AudioUiCue.Denied, audio.UiCues);
        }
        finally
        {
            model.Dispose();
        }
    });

    [Fact]
    public void NetworkChoiceRejectedEventPlaysDeniedThroughCoordinator() => UiTestThread.Run(() =>
    {
        var engine = new SimulationEngine();
        var initial = engine.CreateSnapshot(engine.CreateInitialState());
        var session = new FakeNetworkMatchSession(initial, PlayerId.Player1);
        var model = new MainViewModel(CreateSettingsPath());
        var audio = new RecordingGameAudio();
        try
        {
            model.AttachGameAudio(audio);
            model.StartPreparedLan(session, action => action());
            var battle = model.Battle!;
            Assert.True(battle.IsNetworked);

            session.RaiseChoiceRejected("Отклонено хостом.");
            Assert.Contains(AudioUiCue.Denied, audio.UiCues);
        }
        finally
        {
            model.Dispose();
        }
    });

    [Fact]
    public void NetworkOutcomeUsesLocalPlayerPerspectiveAndPlaysCombatCues() => UiTestThread.Run(async () =>
    {
        var engine = new SimulationEngine();
        var initial = engine.CreateSnapshot(engine.CreateInitialState());
        var session = new FakeNetworkMatchSession(initial, PlayerId.Player2);
        var model = new MainViewModel(CreateSettingsPath());
        var audio = new RecordingGameAudio();
        try
        {
            model.AttachGameAudio(audio);
            model.StartPreparedLan(session, action => action());
            var battle = model.Battle!;
            Assert.True(battle.IsNetworked);
            Assert.Equal(PlayerId.Player2, battle.LocalPlayerId);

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
            var finalSnapshot = SnapshotMapper.CreateSnapshot(
                finishedState,
                events: new[] { hit });
            var resolved = new NetworkResolvedTurn(
                initial.ActiveDecisionWindow!,
                Array.Empty<PlayerChoice>(),
                new[] { finalSnapshot },
                new[] { hit },
                SimulationStopReason.MatchFinished,
                finishedState.Outcome);
            session.RaiseTurnResolved(resolved);

            await WaitUntilAsync(() => battle.IsMatchFinished, TimeSpan.FromSeconds(3));
            Assert.Equal(1, audio.CombatCues.Count(cue => cue == AudioCombatCue.MatchDefeat));
            Assert.Equal(0, audio.CombatCues.Count(cue => cue == AudioCombatCue.MatchVictory));
            Assert.Equal(1, audio.CombatCues.Count(cue => cue == AudioCombatCue.HitLight));
            Assert.Equal(AudioMusicTrack.Battle, audio.Music[^1]);
            Assert.Equal(AudioAmbienceTrack.Battle, audio.Ambience[^1]);
        }
        finally
        {
            model.Dispose();
        }
    });

    [Fact]
    public void RestartAndMatchResetStartupSnapshotsSuppressAudioEvents()
    {
        var engine = new SimulationEngine();
        var session1 = new FakeBattleSession(CreateSnapshotWithHit(engine, frameIndex: 1))
        {
            IsNetworked = false,
            CanRestartInMatch = true
        };
        var session2 = new FakeBattleSession(CreateSnapshotWithHit(engine, frameIndex: 2))
        {
            IsNetworked = false
        };
        int created = 0;
        var battle = new BattleViewModel(
            () => created++ == 0 ? session1 : session2,
            () => new FramePlaybackController((_, _) => Task.CompletedTask));

        int displayedFrames = 0;
        var publishedEvents = new List<CombatEvent>();
        int restartEvents = 0;
        battle.FrameDisplayed += _ => displayedFrames++;
        battle.CombatEventsPublished += events => publishedEvents.AddRange(events);
        battle.MatchRestarted += () => restartEvents++;
        try
        {
            battle.RestartMatch();
            Assert.Equal(1, restartEvents);
            Assert.Equal(0, displayedFrames);
            Assert.Empty(publishedEvents);
            Assert.Contains(battle.BattleHistory, entry => entry.EventText.Contains("Быстрый удар"));

            session2.Snapshot = CreateSnapshotWithHit(engine, frameIndex: 2);
            session2.RaiseMatchReset();

            Assert.Equal(0, displayedFrames);
            Assert.Empty(publishedEvents);
            Assert.Single(battle.BattleHistory, entry => entry.EventText.Contains("Быстрый удар"));
        }
        finally
        {
            battle.Stop();
        }
    }

    private static FrameSnapshot CreateSnapshotWithHit(SimulationEngine engine, int frameIndex)
    {
        var state = engine.CreateInitialState();
        state.FrameIndex = frameIndex;
        state.PendingDecisionWindow = null;
        state.Player1.CurrentMoveId = "quick_strike";
        state.Player1.MoveFrame = 1;
        return engine.CreateSnapshot(state, events: new[]
        {
            new CombatEvent
            {
                FrameIndex = frameIndex,
                Type = CombatEventType.Hit,
                ActorId = PlayerId.Player1,
                TargetId = PlayerId.Player2,
                ActionId = "quick_strike",
                DamageDealt = 6
            }
        });
    }

    [Fact]
    public void AuthoritativeFinishedSnapshotOnDisconnectDoesNotEmitLateFrameOrCombatCues()
    {
        var engine = new SimulationEngine();
        var initial = engine.CreateSnapshot(engine.CreateInitialState());
        var session = new FakeBattleSession(initial)
        {
            LocalPlayerId = PlayerId.Player1
        };
        var battle = new BattleViewModel(
            session,
            () => new FramePlaybackController((_, _) => Task.CompletedTask));

        int displayedFrames = 0;
        var publishedEvents = new List<CombatEvent>();
        var finishedOutcomes = new List<MatchOutcome>();
        battle.FrameDisplayed += _ => displayedFrames++;
        battle.CombatEventsPublished += events => publishedEvents.AddRange(events);
        battle.MatchFinished += outcome => finishedOutcomes.Add(outcome);
        try
        {
            var finishedState = engine.CreateInitialState();
            finishedState.FrameIndex = 1;
            finishedState.MatchStatus = MatchStatus.Finished;
            finishedState.Outcome = MatchOutcome.Knockout(PlayerId.Player1);
            finishedState.PendingDecisionWindow = null;
            finishedState.Player1.CurrentMoveId = "quick_strike";
            finishedState.Player1.MoveFrame = 1;
            var finalSnapshot = engine.CreateSnapshot(finishedState, events: new[]
            {
                new CombatEvent
                {
                    FrameIndex = 1,
                    Type = CombatEventType.Hit,
                    ActorId = PlayerId.Player1,
                    TargetId = PlayerId.Player2,
                    ActionId = "quick_strike",
                    DamageDealt = 6
                }
            });
            session.Snapshot = finalSnapshot;
            session.RaiseDisconnected("Соперник покинул матч.");

            Assert.Equal(0, displayedFrames);
            Assert.Empty(publishedEvents);
            Assert.Single(finishedOutcomes);
            Assert.Contains(battle.BattleHistory, entry => entry.EventText.Contains("Быстрый удар"));
        }
        finally
        {
            battle.Stop();
        }
    }

    [Fact]
    public void UiAudioRoutingDispatchesButtonClicksAndRoutedRequestsWithResolvedCues()
    {
        var cues = new List<AudioUiCue>();
        var panel = new Panel();
        var button = new Button { Name = "ConfirmDecision" };
        var view = new UserControl();
        panel.Children.Add(button);
        panel.Children.Add(view);
        UiAudioRouting.Attach(panel, cue => cues.Add(cue));

        typeof(Button).GetMethod(
            "OnClick",
            System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!
            .Invoke(button, null);
        UiAudio.Request(view, AudioUiCue.Confirm);
        UiAudio.Request(button, AudioUiCue.Back);

        Assert.Equal(
            new[] { AudioUiCue.Confirm, AudioUiCue.Confirm, AudioUiCue.Back },
            cues);
    }

    [Fact]
    public void RecordingGameAudioNullImplementationIsSafe()
    {
        var audio = NullGameAudio.Instance;
        audio.Apply(AudioSettings.Default);
        audio.SetMusic(AudioMusicTrack.Menu);
        audio.SetAmbience(AudioAmbienceTrack.Battle);
        audio.PlayUi(AudioUiCue.Click);
        audio.PlayCombat(AudioCombatCue.HitLight);
        audio.SetPaused(true);
        audio.Dispose();
    }

    private static GameState CreateCloseState(SimulationEngine engine)
    {
        var state = engine.CreateInitialState();
        state.Player1.Position = new IntVector2(-600, state.Arena.FloorY);
        state.Player2.Position = new IntVector2(600, state.Arena.FloorY);
        state.Player1.Facing = FacingDirection.Right;
        state.Player2.Facing = FacingDirection.Left;
        return state;
    }

    private static ActionOption FindAction(BattleViewModel battle, string key) =>
        battle.ActionGroups.SelectMany(group => group.Options).Single(option => option.Key == key);

    private static async Task CompleteWaitTurnAsync(BattleViewModel battle)
    {
        battle.SelectAction(FindAction(battle, "wait"));
        await battle.LockInAsync();
        Assert.True(battle.IsHandoff);
        battle.AcceptHandoff();
        battle.SelectAction(FindAction(battle, "wait"));
        await battle.LockInAsync();
    }

    private static async Task WaitUntilAsync(Func<bool> condition, TimeSpan timeout)
    {
        var deadline = DateTime.UtcNow + timeout;
        while (!condition())
        {
            if (DateTime.UtcNow >= deadline)
                Assert.Fail("Условие не выполнилось за отведённое время.");
            await Task.Delay(10, TestContext.Current.CancellationToken);
        }
    }

    private sealed class FakeBattleSession : IBattleSession
    {
        public FakeBattleSession(FrameSnapshot snapshot) => Snapshot = snapshot;

        public FrameSnapshot Snapshot { get; set; }
        public DecisionWindow? CurrentWindow => Snapshot.ActiveDecisionWindow;
        public bool IsFinished => Snapshot.MatchStatus == MatchStatus.Finished;
        public bool IsNetworked { get; set; } = true;
        public bool IsTraining => false;
        public bool IsResolving => false;
        public bool IsHandoff => false;
        public bool CanSubmit { get; set; } = true;
        public bool CanResolve => false;
        public bool CanRestartInMatch { get; set; }
        public PlayerId? ActivePlayer => CanSubmit ? LocalPlayerId : null;
        public PlayerId? LocalPlayerId { get; set; } = PlayerId.Player1;
        public PlayerId? NextPlayer => null;
        public bool IsWaitingForOpponent => false;
        public bool HasSubmittedLocalChoice => false;
        public bool IsOpponentReady => false;
        public bool LocalRematchRequested => false;
        public bool OpponentRematchRequested => false;
        public bool IsDisconnected { get; set; }
        public string? DisconnectReason { get; set; }
        public Func<int, int, PlayerId, DecisionChoice, Task<ValidationResult>>? SubmitHandler { get; set; }

        public event Action? StateChanged { add { } remove { } }
        public event Action<ResolvedMatchTurn>? TurnResolved { add { } remove { } }
        public event Action<string>? ChoiceRejected { add { } remove { } }
        public event Action? MatchReset;
        public event Action<string>? Disconnected;

        public void RaiseDisconnected(string reason) => Disconnected?.Invoke(reason);
        public void RaiseMatchReset() => MatchReset?.Invoke();

        public Task<ValidationResult> SubmitChoiceAsync(
            int turnIndex,
            int frameIndex,
            PlayerId player,
            DecisionChoice choice,
            CancellationToken cancellationToken = default) =>
            SubmitHandler is not null
                ? SubmitHandler(turnIndex, frameIndex, player, choice)
                : Task.FromResult(ValidationResult.Ok());

        public bool AcceptHandoff() => false;
        public Task<ResolvedMatchTurn> ResolveAsync(CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();
        public Task RequestRematchAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task DeclineRematchAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task DisconnectAsync(string? reason = null) => Task.CompletedTask;
        public GameState? GetPublicStateCopy() => null;
        public MatchRecord? GetMatchRecordCopy() => null;
        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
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
        public Func<int, int, DecisionChoice, Task<ValidationResult>>? SubmitHandler { get; set; }
        public GameState? GetPublicStateCopy() => null;
        public MatchRecord? GetMatchRecordCopy() => null;

        public event Action? StateChanged { add { } remove { } }
        public event Action<NetworkResolvedTurn>? TurnResolved;
        public event Action<string>? ChoiceRejected;
        public event Action? MatchReset { add { } remove { } }
        public event Action<string>? Disconnected { add { } remove { } }

        public void RaiseTurnResolved(NetworkResolvedTurn turn)
        {
            CurrentSnapshot = turn.FinalSnapshot;
            IsFinished = turn.FinalSnapshot.MatchStatus == MatchStatus.Finished;
            IsAwaitingLocalChoice = false;
            TurnResolved?.Invoke(turn);
        }

        public void RaiseChoiceRejected(string reason) => ChoiceRejected?.Invoke(reason);

        public Task<ValidationResult> SubmitLocalChoiceAsync(
            int turnIndex,
            int frameIndex,
            DecisionChoice choice,
            CancellationToken cancellationToken = default) =>
            SubmitHandler is not null
                ? SubmitHandler(turnIndex, frameIndex, choice)
                : Task.FromResult(ValidationResult.Ok());

        public Task RequestRematchAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task DeclineRematchAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task DisconnectAsync(string? reason = null) => Task.CompletedTask;
        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }

    private static void TryDelete(string path)
    {
        try
        {
            if (File.Exists(path))
                File.Delete(path);
        }
        catch (IOException)
        {
        }
    }

    public void Dispose()
    {
        foreach (var path in _paths)
        {
            TryDelete(path);
            TryDelete(path + ".tmp");
        }
    }
}
