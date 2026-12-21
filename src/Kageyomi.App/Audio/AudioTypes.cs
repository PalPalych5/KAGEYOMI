using System;
using System.Collections.Generic;

namespace Kageyomi.App.Audio;

/// <summary>Логические шины громкости звуковой подсистемы.</summary>
internal enum AudioBus
{
    Music,
    Ambience,
    CombatSfx,
    UiSfx
}

/// <summary>Семантические звуки взаимодействия с интерфейсом.</summary>
public enum AudioUiCue
{
    Click,
    Confirm,
    Back,
    Denied,
    Adjust
}

/// <summary>Семантические боевые звуки и стингеры матча.</summary>
public enum AudioCombatCue
{
    AttackLight,
    AttackHeavy,
    AttackSuper,
    HitLight,
    HitHeavy,
    Block,
    Parry,
    Clash,
    Burst,
    Knockdown,
    Cancel,
    MatchStart,
    MatchVictory,
    MatchDefeat,
    MatchDraw
}

/// <summary>Фоновая музыкальная тема.</summary>
public enum AudioMusicTrack
{
    None,
    Menu,
    Battle
}

/// <summary>Атмосферный цикл игрового окружения.</summary>
public enum AudioAmbienceTrack
{
    None,
    Menu,
    Battle
}

/// <summary>Формат микширования и вывода (interleaved PCM 16-bit).</summary>
internal readonly record struct AudioFormat(int SampleRate, int Channels)
{
    public const int OutputSampleRate = 44100;
    public const int OutputChannels = 2;

    public static AudioFormat Output { get; } = new(OutputSampleRate, OutputChannels);

    public int BytesPerFrame => Channels * sizeof(short);
}

/// <summary>Декодированный PCM-клип, общий для голосов микшера.</summary>
internal sealed class PcmClip
{
    public PcmClip(string id, short[] samples, int sampleRate, int channels)
    {
        if (string.IsNullOrWhiteSpace(id))
            throw new ArgumentException("Clip id is required.", nameof(id));
        ArgumentNullException.ThrowIfNull(samples);
        if (sampleRate <= 0)
            throw new ArgumentOutOfRangeException(nameof(sampleRate));
        if (channels is not (1 or 2))
            throw new ArgumentOutOfRangeException(nameof(channels), "Only mono and stereo PCM clips are supported.");
        if (samples.Length % channels != 0)
            throw new ArgumentException("Sample count must be divisible by channel count.", nameof(samples));

        Id = id;
        Samples = samples;
        SampleRate = sampleRate;
        Channels = channels;
    }

    public string Id { get; }
    public short[] Samples { get; }
    public int SampleRate { get; }
    public int Channels { get; }
    public int FrameCount => Samples.Length / Channels;

    public double MonoSample(int frame)
    {
        var index = frame * Channels;
        return Channels == 1
            ? Samples[index] / 32768.0
            : (Samples[index] + Samples[index + 1]) / 65536.0;
    }

    public (double Left, double Right) StereoSample(int frame)
    {
        var index = frame * Channels;
        if (Channels == 1)
        {
            var value = Samples[index] / 32768.0;
            return (value, value);
        }

        return (Samples[index] / 32768.0, Samples[index + 1] / 32768.0);
    }
}

/// <summary>Описание ресурса и правил его воспроизведения.</summary>
internal sealed record AudioCueSpec(
    string RelativePath,
    AudioBus Bus,
    float Gain,
    int MaxVoices,
    int MinIntervalMs);
