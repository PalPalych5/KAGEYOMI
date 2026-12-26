using System;
using System.Collections.Generic;
using System.Threading;
using Kageyomi.App.Models;

namespace Kageyomi.App.Audio;

/// <summary>
/// Потокобезопасный программный микшер PCM 16-bit stereo: циклы музыки/окружения
/// с кроссфейдами, одноразовые эффекты с ограничением полифонии и частоты запуска,
/// раздельные шины громкости, плавное приглушение на паузе и защита от переполнения.
/// Не зависит от Avalonia и аудиоустройства; вывод обеспечивает <see cref="IAudioOutput"/>.
/// </summary>
internal class AudioMixer : IAudioSampleSource
{
    public const int MaxVoices = 32;
    public const double PauseDuckGain = 0.35;
    public const int PauseRampMilliseconds = 120;

    private readonly object _gate = new();
    private readonly List<Voice> _voices = new();
    private readonly Dictionary<string, Voice> _loopVoices = new(StringComparer.Ordinal);
    private readonly Dictionary<string, LastStart> _lastStartMs = new(StringComparer.Ordinal);
    private readonly Func<long> _clockMs;
    private readonly int _outputRate;

    private AudioSettings _settings = AudioSettings.Default;
    private bool _paused;
    private double _pauseDuck;
    private float[] _mixLeft = Array.Empty<float>();
    private float[] _mixRight = Array.Empty<float>();
    private long _startedOneShots;
    private long _rejectedOneShots;

    public AudioMixer(int outputSampleRate = AudioFormat.OutputSampleRate, Func<long>? clockMs = null)
    {
        if (outputSampleRate <= 0)
            throw new ArgumentOutOfRangeException(nameof(outputSampleRate));
        _outputRate = outputSampleRate;
        _clockMs = clockMs ?? (() => Environment.TickCount64);
    }

    public int OutputSampleRate => _outputRate;
    public bool IsPaused
    {
        get
        {
            lock (_gate)
                return _paused;
        }
    }

    internal AudioSettings Settings
    {
        get
        {
            lock (_gate)
                return _settings;
        }
    }
    internal int ActiveVoiceCount
    {
        get
        {
            lock (_gate)
                return _voices.Count;
        }
    }

    internal long StartedOneShotCount => Interlocked.Read(ref _startedOneShots);
    internal long RejectedOneShotCount => Interlocked.Read(ref _rejectedOneShots);

    public void SetSettings(AudioSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        lock (_gate)
            _settings = settings.Normalized();
    }

    internal double GetBusGain(AudioBus bus)
    {
        lock (_gate)
            return ComputeBusGain(bus, _settings, _paused ? 1.0 : _pauseDuck);
    }

    public void SetPaused(bool paused)
    {
        lock (_gate)
        {
            if (_paused == paused)
                return;
            _paused = paused;
            if (!paused)
                return;

            int fadeFrames = Math.Max(1, AudioCatalog.PauseCombatFadeMs * _outputRate / 1000);
            foreach (var voice in _voices)
            {
                if (!voice.Loop && voice.Bus == AudioBus.CombatSfx && !voice.Retiring)
                    voice.Retire(fadeFrames);
            }
        }
    }

    /// <summary>Запускает одноразовый звук с проверкой дублей и перегрузки голосов.</summary>
    public bool PlayOneShot(
        PcmClip clip,
        AudioBus bus,
        float gain,
        int maxVoices,
        int minIntervalMs) =>
        PlayOneShot(clip, bus, gain, maxVoices, minIntervalMs, ownership: null);

    internal bool PlayOneShot(
        PcmClip clip,
        AudioBus bus,
        float gain,
        int maxVoices,
        int minIntervalMs,
        AudioCueOwnership? ownership)
    {
        if (clip is null)
            return false;

        lock (_gate)
        {
            if (bus == AudioBus.CombatSfx && _paused)
            {
                Interlocked.Increment(ref _rejectedOneShots);
                return false;
            }

            long now = _clockMs();
            if (minIntervalMs > 0 &&
                _lastStartMs.TryGetValue(clip.Id, out var lastStart) &&
                SharesCooldownScope(lastStart.Ownership, ownership) &&
                now >= lastStart.TimeMs &&
                now - lastStart.TimeMs < minIntervalMs)
            {
                Interlocked.Increment(ref _rejectedOneShots);
                return false;
            }

            int activeSame = 0;
            int activeTotal = 0;
            foreach (var voice in _voices)
            {
                activeTotal++;
                if (!voice.Retiring && !voice.Loop && ReferenceEquals(voice.Clip, clip))
                    activeSame++;
            }

            if (activeTotal >= MaxVoices || activeSame >= Math.Max(1, maxVoices))
            {
                Interlocked.Increment(ref _rejectedOneShots);
                return false;
            }

            _voices.Add(new Voice(clip, bus, gain, _outputRate, loop: false, fadeInFrames: 0, ownership: ownership));
            _lastStartMs[clip.Id] = new LastStart(now, ownership);
            Interlocked.Increment(ref _startedOneShots);
            return true;
        }
    }

    /// <summary>
    /// Плавно завершает одноразовые боевые эффекты и стингеры, чей контекст запуска
    /// больше не актуален для текущего состояния. Музыка, атмосфера и UI не затрагиваются.
    /// </summary>
    internal int RetireStaleOneShots(AudioCueContext current, int fadeMs)
    {
        lock (_gate)
        {
            int fadeFrames = Math.Max(1, fadeMs * _outputRate / 1000);
            int retired = 0;
            foreach (var voice in _voices)
            {
                if (voice.Loop || voice.Retiring || voice.Ownership is not { } ownership)
                    continue;
                if (ownership.Category == AudioCueCategory.Ui)
                    continue;
                if (AudioCuePolicy.IsStillRelevant(ownership.Category, ownership.Context, current))
                    continue;
                voice.Retire(fadeFrames);
                retired++;
            }

            return retired;
        }
    }

    /// <summary>
    /// Устанавливает/сменяет циклический голос в слоте (например, music/ambience).
    /// Повторный вызов с тем же клипом идемпотентен и не перезапускает трек.
    /// </summary>
    public void SetLoop(
        string slot,
        PcmClip? clip,
        AudioBus bus,
        float gain,
        int crossfadeMs)
    {
        if (string.IsNullOrWhiteSpace(slot))
            throw new ArgumentException("Loop slot is required.", nameof(slot));

        lock (_gate)
        {
            int crossfadeFrames = Math.Max(0, crossfadeMs * _outputRate / 1000);
            if (_loopVoices.TryGetValue(slot, out var existing))
            {
                if (clip is not null && ReferenceEquals(existing.Clip, clip) && existing.Bus == bus)
                {
                    existing.Gain = gain;
                    return;
                }

                _loopVoices.Remove(slot);
                existing.Retire(Math.Max(1, crossfadeFrames));
            }

            if (clip is null)
                return;

            var voice = new Voice(clip, bus, gain, _outputRate, loop: true, fadeInFrames: crossfadeFrames, ownership: null);
            _voices.Add(voice);
            _loopVoices[slot] = voice;
        }
    }

    public void Reset()
    {
        lock (_gate)
        {
            _voices.Clear();
            _loopVoices.Clear();
            _lastStartMs.Clear();
            _paused = false;
            _pauseDuck = 0.0;
        }
    }

    public void Render(Span<short> destination)
    {
        int frames = destination.Length / 2;
        if (frames <= 0)
            return;

        lock (_gate)
        {
            EnsureScratch(frames);
            Array.Clear(_mixLeft, 0, frames);
            Array.Clear(_mixRight, 0, frames);

            double targetDuck = _paused ? 1.0 : 0.0;
            double rampFrames = PauseRampMilliseconds * _outputRate / 1000.0;
            double maxStep = rampFrames > 0 ? frames / rampFrames : 1.0;
            _pauseDuck = MoveTowards(_pauseDuck, targetDuck, maxStep);

            for (int i = _voices.Count - 1; i >= 0; i--)
            {
                var voice = _voices[i];
                double busGain = ComputeBusGain(voice.Bus, _settings, _pauseDuck);
                bool finished = RenderVoice(voice, frames, busGain, _mixLeft, _mixRight);
                if (finished || (voice.Retiring && voice.FadeGain <= 0f))
                    _voices.RemoveAt(i);
            }

            for (int i = 0; i < frames; i++)
            {
                destination[i * 2] = ToPcm(_mixLeft[i]);
                destination[i * 2 + 1] = ToPcm(_mixRight[i]);
            }
        }
    }

    private void EnsureScratch(int frames)
    {
        if (_mixLeft.Length >= frames)
            return;
        int capacity = Math.Max(frames, _mixLeft.Length == 0 ? 2048 : _mixLeft.Length * 2);
        _mixLeft = new float[capacity];
        _mixRight = new float[capacity];
    }

    private double ComputeBusGain(AudioBus bus, AudioSettings settings, double pauseDuck)
    {
        double gain = bus switch
        {
            AudioBus.Music => settings.EffectiveMusicGain,
            AudioBus.Ambience => settings.EffectiveAmbienceGain,
            AudioBus.CombatSfx => settings.EffectiveCombatSfxGain,
            AudioBus.UiSfx => settings.EffectiveUiSfxGain,
            _ => 0.0
        };

        if (bus is AudioBus.Music or AudioBus.Ambience)
            gain *= 1.0 - pauseDuck * (1.0 - PauseDuckGain);
        else if (bus == AudioBus.CombatSfx)
            gain *= 1.0 - pauseDuck;

        return gain;
    }

    private static bool RenderVoice(
        Voice voice,
        int frames,
        double busGain,
        float[] mixLeft,
        float[] mixRight)
    {
        var clip = voice.Clip;
        var samples = clip.Samples;
        int clipFrames = clip.FrameCount;
        if (clipFrames <= 0)
            return true;

        int channels = clip.Channels;
        double position = voice.PositionFrames;
        double step = voice.Step;
        float fade = voice.FadeGain;
        float fadeDelta = voice.FadeDelta;
        float gain = (float)(busGain * voice.Gain);
        bool finished = false;

        for (int i = 0; i < frames; i++)
        {
            if (fadeDelta != 0f)
            {
                fade += fadeDelta;
                if (voice.Retiring)
                {
                    if (fade <= 0f)
                    {
                        fade = 0f;
                        finished = true;
                        break;
                    }
                }
                else if (fade >= 1f)
                {
                    fade = 1f;
                    fadeDelta = 0f;
                }
            }

            int index = (int)position;
            if (index >= clipFrames)
            {
                if (voice.Loop)
                {
                    position %= clipFrames;
                    index = (int)position;
                }
                else
                {
                    finished = true;
                    break;
                }
            }

            double frac = position - index;
            int next = index + 1;
            if (next >= clipFrames)
                next = voice.Loop ? 0 : index;

            double left0, right0, left1, right1;
            if (channels == 1)
            {
                left0 = right0 = samples[index] / 32768.0;
                left1 = right1 = samples[next] / 32768.0;
            }
            else
            {
                int baseIndex = index * 2;
                left0 = samples[baseIndex] / 32768.0;
                right0 = samples[baseIndex + 1] / 32768.0;
                int nextIndex = next * 2;
                left1 = samples[nextIndex] / 32768.0;
                right1 = samples[nextIndex + 1] / 32768.0;
            }

            double amplitude = gain * fade;
            if (frac <= 0.0)
            {
                mixLeft[i] += (float)(left0 * amplitude);
                mixRight[i] += (float)(right0 * amplitude);
            }
            else
            {
                mixLeft[i] += (float)((left0 + (left1 - left0) * frac) * amplitude);
                mixRight[i] += (float)((right0 + (right1 - right0) * frac) * amplitude);
            }

            position += step;
            if (position >= clipFrames)
            {
                if (voice.Loop)
                {
                    if (position >= clipFrames * 2.0)
                        position %= clipFrames;
                    else
                        position -= clipFrames;
                }
                else
                {
                    finished = true;
                    break;
                }
            }
        }

        voice.PositionFrames = position;
        voice.FadeGain = fade;
        voice.FadeDelta = fadeDelta;
        return finished;
    }

    private static double MoveTowards(double current, double target, double maxDelta)
    {
        if (Math.Abs(target - current) <= maxDelta)
            return target;
        return current + Math.Sign(target - current) * maxDelta;
    }

    private static short ToPcm(float value)
    {
        if (float.IsNaN(value))
            return 0;
        int sample = (int)Math.Round(Math.Clamp(value, -1f, 1f) * 32767.0);
        return (short)Math.Clamp(sample, short.MinValue, short.MaxValue);
    }

    private readonly record struct LastStart(long TimeMs, AudioCueOwnership? Ownership);

    private static bool SharesCooldownScope(AudioCueOwnership? left, AudioCueOwnership? right)
    {
        if (left is null || right is null)
            return left is null && right is null;
        if (left.Value.Category != right.Value.Category)
            return false;

        var first = left.Value.Context;
        var second = right.Value.Context;
        return left.Value.Category switch
        {
            AudioCueCategory.Ui =>
                first.NavigationGeneration == second.NavigationGeneration &&
                first.MatchGeneration == second.MatchGeneration,
            AudioCueCategory.Stinger =>
                first.MatchGeneration == second.MatchGeneration &&
                first.IsReplay == second.IsReplay,
            _ => first == second
        };
    }

    private sealed class Voice
    {
        public Voice(
            PcmClip clip,
            AudioBus bus,
            float gain,
            int outputSampleRate,
            bool loop,
            int fadeInFrames,
            AudioCueOwnership? ownership)
        {
            Clip = clip;
            Bus = bus;
            Gain = gain;
            Loop = loop;
            Ownership = ownership;
            Step = clip.SampleRate / (double)outputSampleRate;
            FadeGain = fadeInFrames > 0 ? 0f : 1f;
            FadeDelta = fadeInFrames > 0 ? 1f / fadeInFrames : 0f;
        }

        public PcmClip Clip { get; }
        public AudioBus Bus { get; }
        public bool Loop { get; }
        public AudioCueOwnership? Ownership { get; }
        public double Step { get; }
        public double PositionFrames;
        public float Gain;
        public float FadeGain;
        public float FadeDelta;
        public bool Retiring;

        public void Retire(int fadeFrames)
        {
            if (Retiring)
                return;
            Retiring = true;
            float current = Math.Max(FadeGain, 0f);
            if (current <= 0f || fadeFrames <= 0)
            {
                FadeGain = 0f;
                FadeDelta = 0f;
                return;
            }

            FadeDelta = -current / fadeFrames;
        }
    }
}
