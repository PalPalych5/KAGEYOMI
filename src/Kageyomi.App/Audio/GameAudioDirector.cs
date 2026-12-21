using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Kageyomi.App.Models;

namespace Kageyomi.App.Audio;

/// <summary>
/// Интерфейс звуковой подсистемы для прикладного слоя. Не влияет на симуляцию,
/// сетевой протокол и детерминизм: только принимает семантические команды.
/// </summary>
internal interface IGameAudio : IAudioSettingsObserver, IDisposable
{
    void UpdatePlaybackContext(AudioPlaybackContext context);
    void SetMusic(AudioMusicTrack track);
    void SetAmbience(AudioAmbienceTrack track);
    void PlayUi(AudioUiCue cue);
    void PlayCombat(AudioCombatCue cue);
    void SetPaused(bool paused);
}

/// <summary>Беззвучная реализация для тестов, дизайнера и диагностических запусков.</summary>
internal sealed class NullGameAudio : IGameAudio
{
    public static NullGameAudio Instance { get; } = new();

    private NullGameAudio()
    {
    }

    public void Apply(AudioSettings settings)
    {
    }

    public void UpdatePlaybackContext(AudioPlaybackContext context)
    {
    }

    public void SetMusic(AudioMusicTrack track)
    {
    }

    public void SetAmbience(AudioAmbienceTrack track)
    {
    }

    public void PlayUi(AudioUiCue cue)
    {
    }

    public void PlayCombat(AudioCombatCue cue)
    {
    }

    public void SetPaused(bool paused)
    {
    }

    public void Dispose()
    {
    }
}

/// <summary>
/// Реализация звуковой подсистемы: принимает семантические команды, загружает PCM-ресурсы
/// в фоне, применяет настройки громкости и передаёт команды микшеру. Декодирование не
/// выполняется на UI-потоке и не удерживает управляющие блокировки. Ошибки устройства
/// или загрузки переводятся в тихое отключение соответствующего звука.
/// </summary>
internal sealed class GameAudioDirector : IGameAudio
{
    private enum CueCategory
    {
        Ui,
        Combat,
        Stinger
    }

    private readonly record struct CueRequestToken(
        long NavigationGeneration,
        long MatchGeneration,
        long PauseGeneration,
        bool IsBattleScreen,
        AudioMatchPhase MatchPhase,
        bool Paused,
        bool IsReplay,
        long ReplayGeneration);

    private readonly record struct DeferredStinger(
        AudioCueSpec Spec,
        PcmClip Clip,
        long MatchGeneration);

    private readonly object _controlGate = new();
    private readonly object _pendingGate = new();
    private readonly HashSet<Task> _pending = new();
    private readonly List<DeferredStinger> _deferredStingers = new();
    private readonly AudioMixer _mixer;
    private readonly AudioClipRepository _clips;
    private readonly IAudioOutput _output;
    private bool _disposed;
    private bool _available;
    private bool _initializationInProgress = true;
    private bool _initializationCompleted;
    private bool _outputDisposeClaimed;
    private bool _preloadRequested;
    private AudioPlaybackContext _lifecycle = AudioPlaybackContext.Initial;
    private bool _paused;
    private long _pauseGeneration;

    private AudioMusicTrack _music = AudioMusicTrack.None;
    private AudioAmbienceTrack _ambience = AudioAmbienceTrack.None;
    private bool _musicLoaded;
    private bool _ambienceLoaded;
    private long _musicRequestId;
    private long _ambienceRequestId;
    private CancellationTokenSource? _musicLoadCts;
    private CancellationTokenSource? _ambienceLoadCts;
    private CancellationTokenSource? _preloadCts;

    public GameAudioDirector(
        IAudioAssetProvider provider,
        IAudioOutput output,
        Func<long>? clockMs = null)
    {
        ArgumentNullException.ThrowIfNull(provider);
        ArgumentNullException.ThrowIfNull(output);
        _mixer = new AudioMixer(AudioFormat.OutputSampleRate, clockMs);
        _clips = new AudioClipRepository(provider, clockMs);
        _output = output;
        Track(Task.Run(InitializeOutput));
    }

    public static GameAudioDirector CreateDefault() =>
        new(new AvaloniaAudioAssetProvider(), AudioOutputFactory.CreateDefault());

    private void InitializeOutput()
    {
        bool disposedBeforeStart;
        lock (_controlGate)
            disposedBeforeStart = _disposed;

        if (disposedBeforeStart)
        {
            CompleteDisposedInitialization();
            return;
        }

        bool started = false;
        try
        {
            started = _output.TryStart(_mixer, AudioFormat.Output);
        }
        catch (Exception error)
        {
            Trace.TraceWarning($"Audio output is unavailable: {error.Message}");
            started = false;
        }

        bool disposeOutput = false;
        bool startPreload = false;
        bool startMusic = false;
        bool startAmbience = false;
        long musicRequestId = 0;
        long ambienceRequestId = 0;
        AudioMusicTrack musicTrack = AudioMusicTrack.None;
        AudioAmbienceTrack ambienceTrack = AudioAmbienceTrack.None;
        AudioLoopSpec? musicSpec = null;
        AudioLoopSpec? ambienceSpec = null;
        CancellationTokenSource? musicCts = null;
        CancellationTokenSource? ambienceCts = null;

        lock (_controlGate)
        {
            _initializationInProgress = false;
            _initializationCompleted = true;
            if (_disposed)
            {
                _available = false;
                if (!_outputDisposeClaimed)
                {
                    _outputDisposeClaimed = true;
                    disposeOutput = true;
                }
            }
            else if (!started)
            {
                _available = false;
                _preloadRequested = false;
            }
            else
            {
                _available = true;
                startPreload = _preloadRequested;
                _preloadRequested = false;

                if (_music != AudioMusicTrack.None &&
                    !_musicLoaded &&
                    _musicLoadCts is null &&
                    AudioCatalog.GetMusic(_music) is { } pendingMusicSpec)
                {
                    musicCts = new CancellationTokenSource();
                    _musicLoadCts = musicCts;
                    musicRequestId = _musicRequestId;
                    musicTrack = _music;
                    musicSpec = pendingMusicSpec;
                    startMusic = true;
                }

                if (_ambience != AudioAmbienceTrack.None &&
                    !_ambienceLoaded &&
                    _ambienceLoadCts is null &&
                    AudioCatalog.GetAmbience(_ambience) is { } pendingAmbienceSpec)
                {
                    ambienceCts = new CancellationTokenSource();
                    _ambienceLoadCts = ambienceCts;
                    ambienceRequestId = _ambienceRequestId;
                    ambienceTrack = _ambience;
                    ambienceSpec = pendingAmbienceSpec;
                    startAmbience = true;
                }
            }
        }

        if (disposeOutput)
        {
            DisposeOutputSafely();
            return;
        }

        if (startMusic && musicCts is not null && musicSpec is not null)
            Track(ApplyMusicAsync(musicRequestId, musicTrack, musicSpec, musicCts));
        if (startAmbience && ambienceCts is not null && ambienceSpec is not null)
            Track(ApplyAmbienceAsync(ambienceRequestId, ambienceTrack, ambienceSpec, ambienceCts));
        if (startPreload)
            StartPreload();
    }

    private void CompleteDisposedInitialization()
    {
        bool disposeOutput = false;
        lock (_controlGate)
        {
            _initializationInProgress = false;
            _initializationCompleted = true;
            _available = false;
            if (!_outputDisposeClaimed)
            {
                _outputDisposeClaimed = true;
                disposeOutput = true;
            }
        }

        if (disposeOutput)
            DisposeOutputSafely();
    }

    internal bool IsAvailable
    {
        get
        {
            lock (_controlGate)
                return _available && !_disposed;
        }
    }

    private bool IsPlayableLocked => _available && !_disposed && _output.IsRunning;

    internal AudioMusicTrack CurrentMusic
    {
        get
        {
            lock (_controlGate)
                return _music;
        }
    }

    internal AudioAmbienceTrack CurrentAmbience
    {
        get
        {
            lock (_controlGate)
                return _ambience;
        }
    }

    internal AudioMixer Mixer => _mixer;

    /// <summary>
    /// Запускает фоновую предзагрузку коротких эффектов и стингеров. Музыка и атмосфера
    /// загружаются асинхронно при соответствующем переключении экрана.
    /// </summary>
    public void StartPreload()
    {
        CancellationTokenSource? cts = null;
        lock (_controlGate)
        {
            if (_disposed || _preloadCts is not null)
                return;
            if (!_available)
            {
                if (!_initializationCompleted)
                    _preloadRequested = true;
                return;
            }
            if (!IsPlayableLocked)
                return;
            cts = new CancellationTokenSource();
            _preloadCts = cts;
        }

        Track(PreloadCuesAsync(cts!));
    }

    public void UpdatePlaybackContext(AudioPlaybackContext context)
    {
        lock (_controlGate)
        {
            if (_disposed)
                return;
            bool matchChanged = _lifecycle.MatchGeneration != context.MatchGeneration ||
                                _lifecycle.MatchPhase != context.MatchPhase ||
                                _lifecycle.IsReplay != context.IsReplay ||
                                _lifecycle.ReplayGeneration != context.ReplayGeneration;
            _lifecycle = context;
            if (matchChanged)
                _deferredStingers.Clear();
        }
    }

    private async Task PreloadCuesAsync(CancellationTokenSource cts)
    {
        try
        {
            foreach (var path in AudioCatalog.PreloadPaths)
            {
                cts.Token.ThrowIfCancellationRequested();
                await _clips.LoadAsync(path, cts.Token).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception error)
        {
            Trace.TraceWarning($"Audio preload failed: {error.Message}");
        }
        finally
        {
            lock (_controlGate)
            {
                if (ReferenceEquals(_preloadCts, cts))
                    _preloadCts = null;
            }
            cts.Dispose();
        }
    }

    public void Apply(AudioSettings settings)
    {
        try
        {
            lock (_controlGate)
            {
                if (_disposed)
                    return;
                _mixer.SetSettings(settings);
            }
        }
        catch (Exception error)
        {
            Trace.TraceWarning($"Audio settings update failed: {error.Message}");
        }
    }

    public void SetMusic(AudioMusicTrack track)
    {
        CancellationTokenSource? previous;
        AudioLoopSpec? spec = null;
        long requestId;
        bool stopCurrent;
        lock (_controlGate)
        {
            if (_disposed)
                return;
            if (_music == track && (_musicLoaded || _musicLoadCts is not null))
                return;

            previous = _musicLoadCts;
            _musicLoadCts = null;
            _music = track;
            _musicLoaded = false;
            requestId = ++_musicRequestId;
            if (!IsPlayableLocked ||
                track == AudioMusicTrack.None ||
                (spec = AudioCatalog.GetMusic(track)) is null)
            {
                stopCurrent = true;
            }
            else
            {
                stopCurrent = false;
            }
        }

        CancelQuietly(previous);
        if (stopCurrent)
        {
            TrySetLoop("music", null, AudioBus.Music, 1f);
            return;
        }

        var cts = new CancellationTokenSource();
        lock (_controlGate)
        {
            if (_disposed || _musicRequestId != requestId || _music != track)
            {
                cts.Dispose();
                return;
            }
            _musicLoadCts = cts;
        }

        Track(ApplyMusicAsync(requestId, track, spec!, cts));
    }

    private async Task ApplyMusicAsync(
        long requestId,
        AudioMusicTrack track,
        AudioLoopSpec spec,
        CancellationTokenSource cts)
    {
        try
        {
            var clip = await _clips.LoadAsync(spec.RelativePath, cts.Token).ConfigureAwait(false);
            if (cts.Token.IsCancellationRequested)
                return;

            lock (_controlGate)
            {
                if (_disposed || _musicRequestId != requestId || _music != track || !IsPlayableLocked)
                    return;
                if (clip is null)
                {
                    _mixer.SetLoop("music", null, AudioBus.Music, 1f, AudioCatalog.LoopCrossfadeMs);
                    if (ReferenceEquals(_musicLoadCts, cts))
                        _musicLoadCts = null;
                    return;
                }
                _mixer.SetLoop("music", clip, AudioBus.Music, spec.Gain, AudioCatalog.LoopCrossfadeMs);
                _musicLoaded = true;
                if (ReferenceEquals(_musicLoadCts, cts))
                    _musicLoadCts = null;
            }
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception error)
        {
            Trace.TraceWarning($"Audio music switch failed: {error.Message}");
        }
        finally
        {
            lock (_controlGate)
            {
                if (ReferenceEquals(_musicLoadCts, cts))
                    _musicLoadCts = null;
            }
            cts.Dispose();
        }
    }

    public void SetAmbience(AudioAmbienceTrack track)
    {
        CancellationTokenSource? previous;
        AudioLoopSpec? spec = null;
        long requestId;
        bool stopCurrent;
        lock (_controlGate)
        {
            if (_disposed)
                return;
            if (_ambience == track && (_ambienceLoaded || _ambienceLoadCts is not null))
                return;

            previous = _ambienceLoadCts;
            _ambienceLoadCts = null;
            _ambience = track;
            _ambienceLoaded = false;
            requestId = ++_ambienceRequestId;
            if (!IsPlayableLocked ||
                track == AudioAmbienceTrack.None ||
                (spec = AudioCatalog.GetAmbience(track)) is null)
            {
                stopCurrent = true;
            }
            else
            {
                stopCurrent = false;
            }
        }

        CancelQuietly(previous);
        if (stopCurrent)
        {
            TrySetLoop("ambience", null, AudioBus.Ambience, 1f);
            return;
        }

        var cts = new CancellationTokenSource();
        lock (_controlGate)
        {
            if (_disposed || _ambienceRequestId != requestId || _ambience != track)
            {
                cts.Dispose();
                return;
            }
            _ambienceLoadCts = cts;
        }

        Track(ApplyAmbienceAsync(requestId, track, spec!, cts));
    }

    private async Task ApplyAmbienceAsync(
        long requestId,
        AudioAmbienceTrack track,
        AudioLoopSpec spec,
        CancellationTokenSource cts)
    {
        try
        {
            var clip = await _clips.LoadAsync(spec.RelativePath, cts.Token).ConfigureAwait(false);
            if (cts.Token.IsCancellationRequested)
                return;

            lock (_controlGate)
            {
                if (_disposed || _ambienceRequestId != requestId || _ambience != track || !IsPlayableLocked)
                    return;
                if (clip is null)
                {
                    _mixer.SetLoop("ambience", null, AudioBus.Ambience, 1f, AudioCatalog.LoopCrossfadeMs);
                    if (ReferenceEquals(_ambienceLoadCts, cts))
                        _ambienceLoadCts = null;
                    return;
                }
                _mixer.SetLoop("ambience", clip, AudioBus.Ambience, spec.Gain, AudioCatalog.LoopCrossfadeMs);
                _ambienceLoaded = true;
                if (ReferenceEquals(_ambienceLoadCts, cts))
                    _ambienceLoadCts = null;
            }
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception error)
        {
            Trace.TraceWarning($"Audio ambience switch failed: {error.Message}");
        }
        finally
        {
            lock (_controlGate)
            {
                if (ReferenceEquals(_ambienceLoadCts, cts))
                    _ambienceLoadCts = null;
            }
            cts.Dispose();
        }
    }

    public void PlayUi(AudioUiCue cue)
    {
        try
        {
            AudioCueSpec spec;
            CueRequestToken token;
            lock (_controlGate)
            {
                if (!IsPlayableLocked)
                    return;
                spec = AudioCatalog.GetUi(cue);
                token = CaptureRequestTokenLocked();
                if (!IsRequestRelevantLocked(CueCategory.Ui, token))
                    return;
                if (_clips.TryGetCached(spec.RelativePath, out var clip) && clip is not null)
                {
                    PlayOneShotLocked(CueCategory.Ui, spec, clip, token);
                    return;
                }
            }

            Track(LoadAndPlayCueAsync(spec, CueCategory.Ui, token));
        }
        catch (Exception error)
        {
            Trace.TraceWarning($"Audio UI cue failed: {error.Message}");
        }
    }

    public void PlayCombat(AudioCombatCue cue)
    {
        try
        {
            AudioCueSpec spec;
            CueRequestToken token;
            var category = IsStinger(cue) ? CueCategory.Stinger : CueCategory.Combat;
            lock (_controlGate)
            {
                if (!IsPlayableLocked)
                    return;
                spec = AudioCatalog.GetCombat(cue);
                token = CaptureRequestTokenLocked();
                if (!IsRequestRelevantLocked(category, token))
                    return;
                if (_clips.TryGetCached(spec.RelativePath, out var clip) && clip is not null)
                {
                    PlayOneShotLocked(category, spec, clip, token);
                    return;
                }
            }

            Track(LoadAndPlayCueAsync(spec, category, token));
        }
        catch (Exception error)
        {
            Trace.TraceWarning($"Audio combat cue failed: {error.Message}");
        }
    }

    private static bool IsStinger(AudioCombatCue cue) =>
        cue is AudioCombatCue.MatchStart
            or AudioCombatCue.MatchVictory
            or AudioCombatCue.MatchDefeat
            or AudioCombatCue.MatchDraw;

    private CueRequestToken CaptureRequestTokenLocked() =>
        new(
            _lifecycle.NavigationGeneration,
            _lifecycle.MatchGeneration,
            _pauseGeneration,
            _lifecycle.IsBattleScreen,
            _lifecycle.MatchPhase,
            _paused,
            _lifecycle.IsReplay,
            _lifecycle.ReplayGeneration);

    private static bool IsRequestRelevantLocked(CueCategory category, CueRequestToken token) =>
        category switch
        {
            CueCategory.Ui => true,
            CueCategory.Stinger => !token.IsReplay && token.MatchPhase != AudioMatchPhase.None,
            _ => !token.Paused &&
                 (token.IsReplay
                     ? token.MatchPhase != AudioMatchPhase.None
                     : token.IsBattleScreen && token.MatchPhase == AudioMatchPhase.InProgress)
        };

    private bool IsCueStillRelevantLocked(CueCategory category, CueRequestToken token)
    {
        if (!IsPlayableLocked)
            return false;

        return category switch
        {
            CueCategory.Ui =>
                token.NavigationGeneration == _lifecycle.NavigationGeneration &&
                token.MatchGeneration == _lifecycle.MatchGeneration,
            CueCategory.Stinger =>
                token.MatchGeneration == _lifecycle.MatchGeneration &&
                token.IsReplay == _lifecycle.IsReplay &&
                _lifecycle.MatchPhase != AudioMatchPhase.None,
            _ =>
                token.NavigationGeneration == _lifecycle.NavigationGeneration &&
                token.MatchGeneration == _lifecycle.MatchGeneration &&
                token.IsReplay == _lifecycle.IsReplay &&
                token.ReplayGeneration == _lifecycle.ReplayGeneration &&
                token.PauseGeneration == _pauseGeneration &&
                !token.Paused &&
                !_paused &&
                (token.IsReplay
                    ? _lifecycle.MatchPhase != AudioMatchPhase.None
                    : token.IsBattleScreen &&
                      _lifecycle.IsBattleScreen &&
                      token.MatchPhase == AudioMatchPhase.InProgress &&
                      _lifecycle.MatchPhase == AudioMatchPhase.InProgress)
        };
    }

    private void PlayOneShotLocked(
        CueCategory category,
        AudioCueSpec spec,
        PcmClip clip,
        CueRequestToken token)
    {
        if (category == CueCategory.Stinger && _paused)
        {
            _deferredStingers.Add(new DeferredStinger(spec, clip, token.MatchGeneration));
            return;
        }

        _mixer.PlayOneShot(clip, spec.Bus, spec.Gain, spec.MaxVoices, spec.MinIntervalMs);
    }

    private async Task LoadAndPlayCueAsync(
        AudioCueSpec spec,
        CueCategory category,
        CueRequestToken token)
    {
        try
        {
            var clip = await _clips.LoadAsync(spec.RelativePath).ConfigureAwait(false);
            if (clip is null)
                return;

            lock (_controlGate)
            {
                if (!IsCueStillRelevantLocked(category, token))
                    return;
                PlayOneShotLocked(category, spec, clip, token);
            }
        }
        catch (Exception error)
        {
            Trace.TraceWarning($"Audio cue load failed: {error.Message}");
        }
    }

    public void SetPaused(bool paused)
    {
        try
        {
            lock (_controlGate)
            {
                if (_disposed)
                    return;
                if (_paused != paused)
                {
                    _paused = paused;
                    _pauseGeneration++;
                }
                _mixer.SetPaused(paused);

                if (!paused && _deferredStingers.Count > 0)
                {
                    var deferred = _deferredStingers.ToArray();
                    _deferredStingers.Clear();
                    if (!IsPlayableLocked)
                        return;

                    foreach (var pending in deferred)
                    {
                        if (pending.MatchGeneration != _lifecycle.MatchGeneration ||
                            _lifecycle.MatchPhase == AudioMatchPhase.None)
                        {
                            continue;
                        }

                        _mixer.PlayOneShot(
                            pending.Clip,
                            pending.Spec.Bus,
                            pending.Spec.Gain,
                            pending.Spec.MaxVoices,
                            pending.Spec.MinIntervalMs);
                    }
                }
            }
        }
        catch (Exception error)
        {
            Trace.TraceWarning($"Audio pause update failed: {error.Message}");
        }
    }

    private static void CancelQuietly(CancellationTokenSource? source)
    {
        if (source is null)
            return;
        try
        {
            source.Cancel();
        }
        catch (ObjectDisposedException)
        {
            // Фоновая загрузка уже завершилась и освободила источник отмены.
        }
    }

    /// <summary>Ожидает завершения всех текущих фоновых загрузок (для тестов и диагностики).</summary>
    internal async Task WaitForPendingLoadsAsync()
    {
        while (true)
        {
            Task[] snapshot;
            lock (_pendingGate)
                snapshot = _pending.ToArray();
            if (snapshot.Length == 0)
                return;
            await Task.WhenAll(snapshot).ConfigureAwait(false);
        }
    }

    private void Track(Task task)
    {
        lock (_pendingGate)
            _pending.Add(task);
        _ = task.ContinueWith(
            completed =>
            {
                lock (_pendingGate)
                    _pending.Remove(completed);
            },
            CancellationToken.None,
            TaskContinuationOptions.ExecuteSynchronously,
            TaskScheduler.Default);
    }

    private void TrySetLoop(string slot, PcmClip? clip, AudioBus bus, float gain)
    {
        try
        {
            lock (_controlGate)
            {
                if (_disposed)
                    return;
                _mixer.SetLoop(slot, clip, bus, gain, AudioCatalog.LoopCrossfadeMs);
            }
        }
        catch (Exception error)
        {
            Trace.TraceWarning($"Audio loop update failed: {error.Message}");
        }
    }

    public void Dispose()
    {
        CancellationTokenSource? musicCts;
        CancellationTokenSource? ambienceCts;
        CancellationTokenSource? preloadCts;
        bool disposeOutputNow = false;
        lock (_controlGate)
        {
            if (_disposed)
                return;
            _disposed = true;
            _available = false;
            musicCts = _musicLoadCts;
            _musicLoadCts = null;
            ambienceCts = _ambienceLoadCts;
            _ambienceLoadCts = null;
            preloadCts = _preloadCts;
            _preloadCts = null;
            _preloadRequested = false;
            _deferredStingers.Clear();
            if (!_initializationInProgress && !_outputDisposeClaimed)
            {
                _outputDisposeClaimed = true;
                disposeOutputNow = true;
            }
        }

        CancelQuietly(musicCts);
        CancelQuietly(ambienceCts);
        CancelQuietly(preloadCts);

        if (disposeOutputNow)
            DisposeOutputSafely();

        try
        {
            _clips.Dispose();
        }
        catch (Exception error)
        {
            Trace.TraceWarning($"Audio clip cache shutdown failed: {error.Message}");
        }

        try
        {
            _mixer.Reset();
        }
        catch (Exception error)
        {
            Trace.TraceWarning($"Audio mixer shutdown failed: {error.Message}");
        }
    }

    private void DisposeOutputSafely()
    {
        try
        {
            _output.Dispose();
        }
        catch (Exception error)
        {
            Trace.TraceWarning($"Audio output shutdown failed: {error.Message}");
        }
    }
}
