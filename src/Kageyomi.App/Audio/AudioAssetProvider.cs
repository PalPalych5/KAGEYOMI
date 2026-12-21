using System;
using System.Collections.Generic;
using System.IO;
using Avalonia.Platform;

namespace Kageyomi.App.Audio;

/// <summary>Источник аудиофайлов. Позволяет подменять упакованные ресурсы в тестах.</summary>
internal interface IAudioAssetProvider
{
    Stream Open(string relativePath);
}

/// <summary>Загружает WAV-файлы из Avalonia-ресурсов сборки приложения.</summary>
internal sealed class AvaloniaAudioAssetProvider : IAudioAssetProvider
{
    public Stream Open(string relativePath) =>
        AssetLoader.Open(new Uri(AudioCatalog.AssetRoot + relativePath));
}

/// <summary>Кэш декодированных PCM-клипов с безопасной обработкой ошибок загрузки.</summary>
internal sealed class AudioClipRepository
{
    private readonly IAudioAssetProvider _provider;
    private readonly object _gate = new();
    private readonly Dictionary<string, PcmClip?> _clips = new(StringComparer.Ordinal);
    private bool _disposed;

    public AudioClipRepository(IAudioAssetProvider provider)
    {
        ArgumentNullException.ThrowIfNull(provider);
        _provider = provider;
    }

    /// <summary>
    /// Возвращает клип по относительному пути или null, если ресурс отсутствует/повреждён.
    /// Ошибка загрузки не выбрасывается наружу и кэшируется, чтобы не повторять её каждый кадр.
    /// </summary>
    public PcmClip? Get(string relativePath)
    {
        if (string.IsNullOrWhiteSpace(relativePath))
            return null;

        lock (_gate)
        {
            if (_disposed)
                return null;
            if (_clips.TryGetValue(relativePath, out var cached))
                return cached;

            PcmClip? clip = null;
            try
            {
                using var stream = _provider.Open(relativePath);
                clip = WavPcmDecoder.Decode(stream, relativePath);
            }
            catch (Exception error)
            {
                System.Diagnostics.Trace.TraceWarning(
                    $"Audio asset '{relativePath}' is unavailable: {error.Message}");
            }

            _clips[relativePath] = clip;
            return clip;
        }
    }

    public void Dispose()
    {
        lock (_gate)
        {
            if (_disposed)
                return;
            _disposed = true;
            _clips.Clear();
        }
    }
}
