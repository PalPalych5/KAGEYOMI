using System;
using System.Diagnostics;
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
/// Реализация звуковой подсистемы: загружает PCM-ресурсы, применяет настройки громкости
/// и передаёт команды микшеру. Любая ошибка загрузки/устройства переводится в тихое
/// отключение звука и не прерывает работу игры.
/// </summary>
internal sealed class GameAudioDirector : IGameAudio
{
    private readonly object _controlGate = new();
    private readonly AudioMixer _mixer;
    private readonly AudioClipRepository _clips;
    private readonly IAudioOutput _output;
    private readonly bool _available;
    private bool _disposed;
    private AudioMusicTrack _music = AudioMusicTrack.None;
    private AudioAmbienceTrack _ambience = AudioAmbienceTrack.None;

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

    internal bool IsAvailable => _available && !_disposed;
    private bool IsPlayable => _available && !_disposed && _output.IsRunning;
    internal AudioMusicTrack CurrentMusic => _music;
    internal AudioAmbienceTrack CurrentAmbience => _ambience;
    internal AudioMixer Mixer => _mixer;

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
        try
        {
            lock (_controlGate)
            {
                if (_disposed || _music == track)
                    return;
                _music = track;
                if (!IsPlayable)
                    return;

                var spec = AudioCatalog.GetMusic(track);
                if (spec is null)
                {
                    _mixer.SetLoop("music", null, AudioBus.Music, 1f, AudioCatalog.LoopCrossfadeMs);
                    return;
                }

                var clip = _clips.Get(spec.RelativePath);
                _mixer.SetLoop("music", clip, AudioBus.Music, spec.Gain, AudioCatalog.LoopCrossfadeMs);
            }
        }
        catch (Exception error)
        {
            Trace.TraceWarning($"Audio music switch failed: {error.Message}");
        }
    }

    public void SetAmbience(AudioAmbienceTrack track)
    {
        try
        {
            lock (_controlGate)
            {
                if (_disposed || _ambience == track)
                    return;
                _ambience = track;
                if (!IsPlayable)
                    return;

                var spec = AudioCatalog.GetAmbience(track);
                if (spec is null)
                {
                    _mixer.SetLoop("ambience", null, AudioBus.Ambience, 1f, AudioCatalog.LoopCrossfadeMs);
                    return;
                }

                var clip = _clips.Get(spec.RelativePath);
                _mixer.SetLoop("ambience", clip, AudioBus.Ambience, spec.Gain, AudioCatalog.LoopCrossfadeMs);
            }
        }
        catch (Exception error)
        {
            Trace.TraceWarning($"Audio ambience switch failed: {error.Message}");
        }
    }

    public void PlayUi(AudioUiCue cue)
    {
        try
        {
            lock (_controlGate)
            {
                if (!IsPlayable)
                    return;
                var spec = AudioCatalog.GetUi(cue);
                var clip = _clips.Get(spec.RelativePath);
                if (clip is not null)
                    _mixer.PlayOneShot(clip, spec.Bus, spec.Gain, spec.MaxVoices, spec.MinIntervalMs);
            }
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
            lock (_controlGate)
            {
                if (!IsPlayable)
                    return;
                var spec = AudioCatalog.GetCombat(cue);
                var clip = _clips.Get(spec.RelativePath);
                if (clip is not null)
                    _mixer.PlayOneShot(clip, spec.Bus, spec.Gain, spec.MaxVoices, spec.MinIntervalMs);
            }
        }
        catch (Exception error)
        {
            Trace.TraceWarning($"Audio combat cue failed: {error.Message}");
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

    public void Dispose()
    {
        try
        {
            lock (_controlGate)
            {
                if (_disposed)
                    return;
                _disposed = true;
                _output.Dispose();
                _clips.Dispose();
                _mixer.Reset();
            }
        }
        catch (Exception error)
        {
            Trace.TraceWarning($"Audio shutdown failed: {error.Message}");
        }
    }
}
