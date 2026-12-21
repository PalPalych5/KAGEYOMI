using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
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

/// <summary>
/// Потокобезопасный кэш декодированных PCM-клипов с фоновой загрузкой.
/// Декодирование выполняется вне UI-потока и вне блокировок; одновременные запросы
/// одного файла объединяются, временная ошибка не кэшируется и допускает повтор.
/// </summary>
internal sealed class AudioClipRepository : IDisposable
{
    private readonly IAudioAssetProvider _provider;
    private readonly object _gate = new();
    private readonly Dictionary<string, PcmClip> _clips = new(StringComparer.Ordinal);
    private readonly Dictionary<string, Task<PcmClip?>> _inFlight = new(StringComparer.Ordinal);
    private bool _disposed;

    public AudioClipRepository(IAudioAssetProvider provider)
    {
        ArgumentNullException.ThrowIfNull(provider);
        _provider = provider;
    }

    public bool TryGetCached(string relativePath, out PcmClip? clip)
    {
        if (string.IsNullOrWhiteSpace(relativePath))
        {
            clip = null;
            return false;
        }

        lock (_gate)
        {
            if (_disposed)
            {
                clip = null;
                return false;
            }
            return _clips.TryGetValue(relativePath, out clip);
        }
    }

    /// <summary>
    /// Загружает и декодирует клип в фоне. Одинаковые запросы разделяют одну загрузку.
    /// Отмена <paramref name="cancellationToken"/> отменяет только ожидание вызывающего;
    /// уже начатая загрузка может завершиться и пополнить кэш для будущих запросов.
    /// </summary>
    public Task<PcmClip?> LoadAsync(string relativePath, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(relativePath))
            return Task.FromResult<PcmClip?>(null);
        cancellationToken.ThrowIfCancellationRequested();

        Task<PcmClip?> task;
        lock (_gate)
        {
            if (_disposed)
                return Task.FromResult<PcmClip?>(null);
            if (_clips.TryGetValue(relativePath, out var cached))
                return Task.FromResult<PcmClip?>(cached);
            if (!_inFlight.TryGetValue(relativePath, out task!))
            {
                task = Task.Run(() => LoadCore(relativePath));
                _inFlight[relativePath] = task;
            }
        }

        return cancellationToken.CanBeCanceled ? task.WaitAsync(cancellationToken) : task;
    }

    private PcmClip? LoadCore(string relativePath)
    {
        PcmClip? clip = null;
        try
        {
            if (!IsDisposed())
            {
                using var stream = _provider.Open(relativePath);
                if (!IsDisposed())
                    clip = WavPcmDecoder.Decode(stream, relativePath);
            }
        }
        catch (Exception error)
        {
            System.Diagnostics.Trace.TraceWarning(
                $"Audio asset '{relativePath}' is unavailable: {error.Message}");
            clip = null;
        }

        lock (_gate)
        {
            _inFlight.Remove(relativePath);
            if (_disposed)
                return null;
            if (clip is not null)
                _clips[relativePath] = clip;
            return clip;
        }
    }

    private bool IsDisposed()
    {
        lock (_gate)
            return _disposed;
    }

    public void Dispose()
    {
        lock (_gate)
        {
            if (_disposed)
                return;
            _disposed = true;
            _clips.Clear();
            _inFlight.Clear();
        }
    }
}
