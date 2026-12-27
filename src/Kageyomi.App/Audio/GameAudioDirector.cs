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
internal class NullGameAudio : IGameAudio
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
internal class GameAudioDirector : IGameAudio
{
    private readonly record struct DeferredStinger(
        AudioCueSpec Spec,
        PcmClip Clip,
        AudioCueContext Context);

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

    private sealed class LoopChannel<TTrack> where TTrack : struct, Enum
    {
        public string Slot { get; }
        public AudioBus Bus { get; }
        public Func<TTrack, AudioLoopSpec?> SpecLookup { get; }
        public TTrack Current;
        public bool Loaded;
        public long RequestId;
        public CancellationTokenSource? LoadCts;

        public LoopChannel(string slot, AudioBus bus, Func<TTrack, AudioLoopSpec?> specLookup)
        {
            Slot = slot;
            Bus = bus;
            SpecLookup = specLookup;
        }
    }

    private readonly LoopChannel<AudioMusicTrack> _musicChannel = new("music", AudioBus.Music, AudioCatalog.GetMusic);
    private readonly LoopChannel<AudioAmbienceTrack> _ambienceChannel = new("ambience", AudioBus.Ambience, AudioCatalog.GetAmbience);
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
        (long RequestId, AudioMusicTrack Track, AudioLoopSpec Spec, CancellationTokenSource Cts)? pendingMusic = null;
        (long RequestId, AudioAmbienceTrack Track, AudioLoopSpec Spec, CancellationTokenSource Cts)? pendingAmbience = null;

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

                pendingMusic = TryStartPendingLoopLocked(_musicChannel);
                pendingAmbience = TryStartPendingLoopLocked(_ambienceChannel);
            }
        }

        if (disposeOutput)
        {
            DisposeOutputSafely();
            return;
        }

        if (pendingMusic is { } m)
            Track(ApplyLoopAsync(_musicChannel, m.RequestId, m.Track, m.Spec, m.Cts));
        if (pendingAmbience is { } a)
            Track(ApplyLoopAsync(_ambienceChannel, a.RequestId, a.Track, a.Spec, a.Cts));
        if (startPreload)
            StartPreload();
    }

    private static (long RequestId, TTrack Track, AudioLoopSpec Spec, CancellationTokenSource Cts)? TryStartPendingLoopLocked<TTrack>(
        LoopChannel<TTrack> channel) where TTrack : struct, Enum
    {
        if (EqualityComparer<TTrack>.Default.Equals(channel.Current, default) ||
            channel.Loaded ||
            channel.LoadCts is not null ||
            channel.SpecLookup(channel.Current) is not { } spec)
        {
            return null;
        }

        var cts = new CancellationTokenSource();
        channel.LoadCts = cts;
        return (channel.RequestId, channel.Current, spec, cts);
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
                return _musicChannel.Current;
        }
    }

    internal AudioAmbienceTrack CurrentAmbience
    {
        get
        {
            lock (_controlGate)
                return _ambienceChannel.Current;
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
            var current = CaptureRequestTokenLocked();
            _mixer.RetireStaleOneShots(current, AudioCatalog.ContextRetireFadeMs);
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

    public void SetMusic(AudioMusicTrack track) => SetLoopTrack(_musicChannel, track);

    public void SetAmbience(AudioAmbienceTrack track) => SetLoopTrack(_ambienceChannel, track);

    private void SetLoopTrack<TTrack>(LoopChannel<TTrack> channel, TTrack track) where TTrack : struct, Enum
    {
        var spec = channel.SpecLookup(track);
        CancellationTokenSource? previous;
        long requestId;
        bool stopCurrent;
        lock (_controlGate)
        {
            if (_disposed)
                return;
            if (EqualityComparer<TTrack>.Default.Equals(channel.Current, track) && (channel.Loaded || channel.LoadCts is not null))
                return;

            previous = channel.LoadCts;
            channel.LoadCts = null;
            channel.Current = track;
            channel.Loaded = false;
            requestId = ++channel.RequestId;
            stopCurrent = !IsPlayableLocked || EqualityComparer<TTrack>.Default.Equals(track, default) || spec is null;
        }

        CancelQuietly(previous);
        if (stopCurrent)
        {
            TrySetLoop(channel.Slot, null, channel.Bus, 1f);
            return;
        }

        var cts = new CancellationTokenSource();
        lock (_controlGate)
        {
            if (_disposed || channel.RequestId != requestId || !EqualityComparer<TTrack>.Default.Equals(channel.Current, track))
            {
                cts.Dispose();
                return;
            }
            channel.LoadCts = cts;
        }

        Track(ApplyLoopAsync(channel, requestId, track, spec!, cts));
    }

    private async Task ApplyLoopAsync<TTrack>(
        LoopChannel<TTrack> channel,
        long requestId,
        TTrack track,
        AudioLoopSpec spec,
        CancellationTokenSource cts) where TTrack : struct, Enum
    {
        try
        {
            var clip = await _clips.LoadAsync(spec.RelativePath, cts.Token).ConfigureAwait(false);
            if (cts.Token.IsCancellationRequested)
                return;

            lock (_controlGate)
            {
                if (_disposed ||
                    channel.RequestId != requestId ||
                    !EqualityComparer<TTrack>.Default.Equals(channel.Current, track) ||
                    !IsPlayableLocked)
                {
                    return;
                }

                if (clip is null)
                {
                    _mixer.SetLoop(channel.Slot, null, channel.Bus, 1f, AudioCatalog.LoopCrossfadeMs);
                    if (ReferenceEquals(channel.LoadCts, cts))
                        channel.LoadCts = null;
                    return;
                }

                _mixer.SetLoop(channel.Slot, clip, channel.Bus, spec.Gain, AudioCatalog.LoopCrossfadeMs);
                channel.Loaded = true;
                if (ReferenceEquals(channel.LoadCts, cts))
                    channel.LoadCts = null;
            }
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception error)
        {
            Trace.TraceWarning($"Audio {channel.Slot} switch failed: {error.Message}");
        }
        finally
        {
            lock (_controlGate)
            {
                if (ReferenceEquals(channel.LoadCts, cts))
                    channel.LoadCts = null;
            }
            cts.Dispose();
        }
    }

    public void PlayUi(AudioUiCue cue)
    {
        try
        {
            AudioCueSpec spec;
            AudioCueContext token;
            lock (_controlGate)
            {
                if (!IsPlayableLocked)
                    return;
                spec = AudioCatalog.GetUi(cue);
                token = CaptureRequestTokenLocked();
                if (!IsRequestRelevantLocked(AudioCueCategory.Ui, token))
                    return;
                if (_clips.TryGetCached(spec.RelativePath, out var clip) && clip is not null)
                {
                    PlayOneShotLocked(AudioCueCategory.Ui, spec, clip, token);
                    return;
                }
            }

            Track(LoadAndPlayCueAsync(spec, AudioCueCategory.Ui, token));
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
            AudioCueContext token;
            var category = IsStinger(cue) ? AudioCueCategory.Stinger : AudioCueCategory.Combat;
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

    private AudioCueContext CaptureRequestTokenLocked() =>
        new(
            NavigationGeneration: _lifecycle.NavigationGeneration,
            MatchGeneration: _lifecycle.MatchGeneration,
            IsBattleScreen: _lifecycle.IsBattleScreen,
            MatchPhase: _lifecycle.MatchPhase,
            IsReplay: _lifecycle.IsReplay,
            ReplayGeneration: _lifecycle.ReplayGeneration,
            PauseGeneration: _pauseGeneration,
            Paused: _paused);

    private static bool IsRequestRelevantLocked(AudioCueCategory category, AudioCueContext token) =>
        AudioCuePolicy.IsRequestRelevant(category, token);

    private bool IsCueStillRelevantLocked(AudioCueCategory category, AudioCueContext token)
    {
        if (!IsPlayableLocked)
            return false;

        return AudioCuePolicy.IsStillRelevant(category, token, CaptureRequestTokenLocked());
    }

    private void PlayOneShotLocked(
        AudioCueCategory category,
        AudioCueSpec spec,
        PcmClip clip,
        AudioCueContext token)
    {
        if (category == AudioCueCategory.Stinger && _paused)
        {
            _deferredStingers.Add(new DeferredStinger(spec, clip, token));
            return;
        }

        _mixer.PlayOneShot(
            clip,
            spec.Bus,
            spec.Gain,
            spec.MaxVoices,
            spec.MinIntervalMs,
            new AudioCueOwnership(category, token));
    }

    private async Task LoadAndPlayCueAsync(
        AudioCueSpec spec,
        AudioCueCategory category,
        AudioCueContext token)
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
                var playToken = CaptureRequestTokenLocked();
                PlayOneShotLocked(category, spec, clip, playToken);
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

                    var current = CaptureRequestTokenLocked();
                    foreach (var pending in deferred)
                    {
                        if (!AudioCuePolicy.IsStillRelevant(
                                AudioCueCategory.Stinger,
                                pending.Context,
                                current))
                        {
                            continue;
                        }

                        PlayOneShotLocked(AudioCueCategory.Stinger, pending.Spec, pending.Clip, current);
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
            musicCts = _musicChannel.LoadCts;
            _musicChannel.LoadCts = null;
            ambienceCts = _ambienceChannel.LoadCts;
            _ambienceChannel.LoadCts = null;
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
