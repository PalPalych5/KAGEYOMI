using System;

namespace Kageyomi.App.Audio;

/// <summary>Источник interleaved PCM 16-bit буфера для аудиовыхода.</summary>
internal interface IAudioSampleSource
{
    void Render(Span<short> destination);
}

/// <summary>Платформенный вывод звука. Ошибки открытия устройства не должны ронять приложение.</summary>
internal interface IAudioOutput : IDisposable
{
    bool IsRunning { get; }
    bool TryStart(IAudioSampleSource source, AudioFormat format);
}

/// <summary>Заглушка вывода для платформ без аудиобэкенда, диагностики и тестов.</summary>
internal sealed class NullAudioOutput : IAudioOutput
{
    public bool IsRunning => false;
    public bool TryStart(IAudioSampleSource source, AudioFormat format) => false;
    public void Dispose()
    {
    }
}

internal static class AudioOutputFactory
{
    public static IAudioOutput CreateDefault() =>
        OperatingSystem.IsWindows() ? new WaveOutAudioOutput() :
        OperatingSystem.IsLinux() ? new PulseAudioOutput() : new NullAudioOutput();
}
