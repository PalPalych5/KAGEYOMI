using System;
using Kageyomi.App.Models.Replay;
using Kageyomi.App.ViewModels;
using Kageyomi.Core;

namespace Kageyomi.App.Audio;

/// <summary>
/// Связывает логические события приложения (экраны, пауза, матч, боевые события)
/// со звуковой подсистемой. Не читает состояние UI при отрисовке и не влияет
/// на симуляцию/сетевой обмен.
/// </summary>
internal sealed class AudioCoordinator : IDisposable
{
    private readonly MainViewModel _model;
    private readonly IGameAudio _audio;
    private readonly BattleAudioFeed _feed;
    private BattleViewModel? _battle;
    private ReplayViewModel? _replay;
    private ReplayAudioAdapter? _replayAdapter;
    private bool _paused;
    private bool _pendingMatchStart;
    private AudioCombatCue? _pendingOutcomeCue;
    private bool _disposed;
    private AudioPlaybackContext _context = new(0, 0, IsBattleScreen: false, AudioMatchPhase.None);

    public AudioCoordinator(MainViewModel model, IGameAudio audio)
    {
        ArgumentNullException.ThrowIfNull(model);
        ArgumentNullException.ThrowIfNull(audio);
        _model = model;
        _audio = audio;
        _feed = new BattleAudioFeed(audio);

        _paused = model.IsBattleMenuOpen;
        _context = _context with
        {
            IsBattleScreen = model.CurrentScreen == AppScreen.Battle,
            IsReplay = model.CurrentScreen == AppScreen.Replay
        };
        PublishPlaybackContext();
        _feed.SetPaused(_paused);
        _audio.SetPaused(_paused);

        _model.ScreenChanged += OnScreenChanged;
        _model.BattleChanged += OnBattleChanged;
        _model.BattlePauseChanged += OnPauseChanged;
        _model.ReplayChanged += OnReplayChanged;

        ApplyTracks(model.CurrentScreen);
        AttachBattle(model.Battle);
        if (model.Replay is not null)
            AttachReplay(model.Replay);
    }

    private void PublishPlaybackContext() => _audio.UpdatePlaybackContext(_context);

    private void OnScreenChanged(AppScreen from, AppScreen to)
    {
        if (_disposed)
            return;
        _context = _context with
        {
            NavigationGeneration = _context.NavigationGeneration + 1,
            IsBattleScreen = to == AppScreen.Battle,
            IsReplay = to == AppScreen.Replay
        };
        PublishPlaybackContext();
        ApplyTracks(to);
        if (to != AppScreen.Battle && _paused)
            ApplyPaused(false);
        PlayPendingOutcome();
        TryPlayPendingMatchStart();
    }

    private void OnReplayChanged(ReplayViewModel? replay)
    {
        if (_disposed)
            return;
        AttachReplay(replay);
    }

    private void AttachReplay(ReplayViewModel? replay)
    {
        DetachReplay();
        _replay = replay;
        _context = _context with { ReplayGeneration = _context.ReplayGeneration + 1 };
        if (replay is not null)
        {
            _replayAdapter = new ReplayAudioAdapter(_audio, replay);
            replay.PositionReset += OnReplayPositionReset;
            replay.PlaybackStateChanged += OnReplayPlaybackStateChanged;
        }
        PublishPlaybackContext();
    }

    private void DetachReplay()
    {
        if (_replay is not null)
        {
            _replay.PositionReset -= OnReplayPositionReset;
            _replay.PlaybackStateChanged -= OnReplayPlaybackStateChanged;
        }
        _replayAdapter?.Dispose();
        _replayAdapter = null;
        _replay = null;
    }

    private void OnReplayPositionReset(ReplayPresentationFrame frame)
    {
        if (_disposed)
            return;
        _context = _context with { ReplayGeneration = _context.ReplayGeneration + 1 };
        PublishPlaybackContext();
    }

    private void OnReplayPlaybackStateChanged(bool playing)
    {
        if (_disposed)
            return;
        // Естественное достижение финального кадра не отменяет звуки последнего кадра;
        // пользовательская пауза, перемотка/рестарт и выход обрабатываются отдельно.
        if (!playing && _replay is { CanPlay: false })
            return;
        _context = _context with { ReplayGeneration = _context.ReplayGeneration + 1 };
        PublishPlaybackContext();
    }

    private void OnBattleChanged(BattleViewModel? battle)
    {
        if (_disposed)
            return;
        AttachBattle(battle);
    }

    private void AttachBattle(BattleViewModel? battle)
    {
        if (ReferenceEquals(_battle, battle))
            return;

        if (_battle is not null)
        {
            _battle.FrameDisplayed -= OnFrameDisplayed;
            _battle.CombatEventsPublished -= OnCombatEventsPublished;
            _battle.MatchFinished -= OnMatchFinished;
            _battle.MatchReset -= OnMatchReset;
            _battle.InputRejected -= OnInputRejected;
            _battle.MatchRestarted -= OnMatchRestarted;
        }

        _battle = battle;
        _context = _context with
        {
            MatchGeneration = _context.MatchGeneration + 1,
            MatchPhase = battle is null
                ? AudioMatchPhase.None
                : battle.Snapshot.MatchStatus == MatchStatus.Finished
                    ? AudioMatchPhase.Finished
                    : AudioMatchPhase.InProgress
        };
        PublishPlaybackContext();
        _feed.Reset();
        _pendingMatchStart = battle is not null;
        _pendingOutcomeCue = null;

        if (battle is not null)
        {
            battle.FrameDisplayed += OnFrameDisplayed;
            battle.CombatEventsPublished += OnCombatEventsPublished;
            battle.MatchFinished += OnMatchFinished;
            battle.MatchReset += OnMatchReset;
            battle.InputRejected += OnInputRejected;
            battle.MatchRestarted += OnMatchRestarted;
        }

        TryPlayPendingMatchStart();
    }

    private void OnPauseChanged(bool paused)
    {
        if (_disposed)
            return;
        ApplyPaused(paused);
        if (!paused)
        {
            PlayPendingOutcome();
            TryPlayPendingMatchStart();
        }
    }

    private void ApplyPaused(bool paused)
    {
        if (_paused == paused)
            return;
        _paused = paused;
        _audio.SetPaused(paused);
        _feed.SetPaused(paused);
    }

    private void OnFrameDisplayed(FrameSnapshot frame)
    {
        if (_disposed)
            return;
        _feed.OnFrameDisplayed(frame);
    }

    private void OnCombatEventsPublished(System.Collections.Generic.IReadOnlyList<CombatEvent> events)
    {
        if (_disposed)
            return;
        _feed.OnCombatEvents(events);
    }

    private void OnMatchFinished(MatchOutcome outcome)
    {
        if (_disposed)
            return;
        _context = _context with
        {
            MatchGeneration = _context.MatchGeneration + 1,
            MatchPhase = AudioMatchPhase.Finished
        };
        PublishPlaybackContext();
        var cue = ResolveOutcomeCue(
            outcome,
            _battle?.IsNetworked == true,
            _battle?.LocalPlayerId);
        if (_paused)
        {
            _pendingOutcomeCue = cue;
            return;
        }
        _audio.PlayCombat(cue);
    }

    internal static AudioCombatCue ResolveOutcomeCue(
        MatchOutcome outcome,
        bool isNetworked,
        PlayerId? localPlayerId)
    {
        if (outcome.Type == MatchOutcomeType.Draw || outcome.Winner is not { } winner)
            return AudioCombatCue.MatchDraw;

        if (isNetworked && localPlayerId is { } local && local != winner)
            return AudioCombatCue.MatchDefeat;

        return AudioCombatCue.MatchVictory;
    }

    private void OnMatchReset()
    {
        if (_disposed)
            return;
        BeginNewMatch();
    }

    private void OnMatchRestarted()
    {
        if (_disposed)
            return;
        BeginNewMatch();
    }

    private void BeginNewMatch()
    {
        _context = _context with
        {
            MatchGeneration = _context.MatchGeneration + 1,
            MatchPhase = _battle?.Snapshot.MatchStatus == MatchStatus.Finished
                ? AudioMatchPhase.Finished
                : _battle is null
                    ? AudioMatchPhase.None
                    : AudioMatchPhase.InProgress
        };
        PublishPlaybackContext();
        _feed.Reset();
        _pendingMatchStart = _battle is not null;
        _pendingOutcomeCue = null;
        TryPlayPendingMatchStart();
    }

    private void OnInputRejected()
    {
        if (_disposed)
            return;
        _audio.PlayUi(AudioUiCue.Denied);
    }

    private void PlayPendingOutcome()
    {
        if (_pendingOutcomeCue is not { } cue)
            return;
        _pendingOutcomeCue = null;
        _audio.PlayCombat(cue);
    }

    private void TryPlayPendingMatchStart()
    {
        if (_disposed ||
            !_pendingMatchStart ||
            _battle is null ||
            _paused ||
            _model.CurrentScreen != AppScreen.Battle)
        {
            return;
        }

        _pendingMatchStart = false;
        _audio.PlayCombat(AudioCombatCue.MatchStart);
    }

    private void ApplyTracks(AppScreen screen)
    {
        bool battle = screen is AppScreen.Battle or AppScreen.Replay;
        _audio.SetMusic(battle ? AudioMusicTrack.Battle : AudioMusicTrack.Menu);
        _audio.SetAmbience(battle ? AudioAmbienceTrack.Battle : AudioAmbienceTrack.Menu);
    }

    public void Dispose()
    {
        if (_disposed)
            return;
        _disposed = true;
        _model.ScreenChanged -= OnScreenChanged;
        _model.BattleChanged -= OnBattleChanged;
        _model.BattlePauseChanged -= OnPauseChanged;
        _model.ReplayChanged -= OnReplayChanged;
        DetachReplay();
        if (_battle is not null)
        {
            _battle.FrameDisplayed -= OnFrameDisplayed;
            _battle.CombatEventsPublished -= OnCombatEventsPublished;
            _battle.MatchFinished -= OnMatchFinished;
            _battle.MatchReset -= OnMatchReset;
            _battle.InputRejected -= OnInputRejected;
            _battle.MatchRestarted -= OnMatchRestarted;
            _battle = null;
        }
    }
}
