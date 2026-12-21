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
    private readonly object _controlGate = new();
    private readonly object _pendingGate = new();
    private readonly HashSet<Task> _pending = new();
    private readonly AudioMixer _mixer;
    private readonly AudioClipRepository _clips;
    private readonly IAudioOutput _output;
    private readonly bool _available;
    private bool _disposed;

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
        _clips = new AudioClipRepository(provider);
        _output = output;
        try
        {
            _available = _output.TryStart(_mixer, AudioFormat.Output);
        }
        catch (Exception error)
        {
            Trace.TraceWarning($"Audio output is unavailable: {error.Message}");
            _available = false;
        }
    }

    public static GameAudioDirector CreateDefault() =>
        new(new AvaloniaAudioAssetProvider(), AudioOutputFactory.CreateDefault());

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
        CancellationTokenSource cts;
        lock (_controlGate)
        {
            if (_disposed || !IsPlayableLocked || _preloadCts is not null)
                return;
            cts = new CancellationTokenSource();
            _preloadCts = cts;
        }

        Track(PreloadCuesAsync(cts));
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
            lock (_controlGate)
            {
                if (!IsPlayableLocked)
                    return;
                spec = AudioCatalog.GetUi(cue);
                if (_clips.TryGetCached(spec.RelativePath, out var clip) && clip is not null)
                {
                    _mixer.PlayOneShot(clip, spec.Bus, spec.Gain, spec.MaxVoices, spec.MinIntervalMs);
                    return;
                }
            }

            Track(LoadAndPlayCueAsync(spec));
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
            lock (_controlGate)
            {
                if (!IsPlayableLocked)
                    return;
                spec = AudioCatalog.GetCombat(cue);
                if (_clips.TryGetCached(spec.RelativePath, out var clip) && clip is not null)
                {
                    _mixer.PlayOneShot(clip, spec.Bus, spec.Gain, spec.MaxVoices, spec.MinIntervalMs);
                    return;
                }
            }

            Track(LoadAndPlayCueAsync(spec));
        }
        catch (Exception error)
        {
            Trace.TraceWarning($"Audio combat cue failed: {error.Message}");
        }
    }

    private async Task LoadAndPlayCueAsync(AudioCueSpec spec)
    {
        try
        {
            var clip = await _clips.LoadAsync(spec.RelativePath).ConfigureAwait(false);
            if (clip is null)
                return;

            lock (_controlGate)
            {
                if (!IsPlayableLocked)
                    return;
                _mixer.PlayOneShot(clip, spec.Bus, spec.Gain, spec.MaxVoices, spec.MinIntervalMs);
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
                _mixer.SetPaused(paused);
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
        lock (_controlGate)
        {
            if (_disposed)
                return;
            _disposed = true;
            musicCts = _musicLoadCts;
            _musicLoadCts = null;
            ambienceCts = _ambienceLoadCts;
            _ambienceLoadCts = null;
            preloadCts = _preloadCts;
            _preloadCts = null;
        }

        CancelQuietly(musicCts);
        CancelQuietly(ambienceCts);
        CancelQuietly(preloadCts);

        try
        {
            _output.Dispose();
        }
        catch (Exception error)
        {
            Trace.TraceWarning($"Audio output shutdown failed: {error.Message}");
        }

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
}
