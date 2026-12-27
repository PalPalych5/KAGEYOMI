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
/// одного файла объединяются, неудачная загрузка временно кэшируется с ограниченным
/// экспоненциальным backoff и после истечения задержки допускает повтор.
/// </summary>
internal sealed class AudioClipRepository : IDisposable
{
    private readonly IAudioAssetProvider _provider;
    private readonly Lock _gate = new();
    private readonly Dictionary<string, PcmClip> _clips = [with(StringComparer.Ordinal)];
    // Активный и затухающий голос микшера владеет PCM. После затухания
    // не удерживаем 22 МиБ музыки боя до закрытия приложения.
    private static readonly string BattleMusicPath = AudioCatalog.GetMusic(AudioMusicTrack.Battle)!.RelativePath;
    private WeakReference<PcmClip>? _battleMusic;
    private readonly Dictionary<string, Task<PcmClip?>> _inFlight = [with(StringComparer.Ordinal)];
    private readonly Dictionary<string, FailureState> _failures = [with(StringComparer.Ordinal)];
    private readonly Func<long> _clockMs;
    private bool _disposed;

    internal const int BaseRetryDelayMs = 500;
    internal const int MaxRetryDelayMs = 8000;

    public AudioClipRepository(IAudioAssetProvider provider, Func<long>? clockMs = null)
    {
        ArgumentNullException.ThrowIfNull(provider);
        _provider = provider;
        _clockMs = clockMs ?? (() => Environment.TickCount64);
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
            return TryGetCachedLocked(relativePath, out clip);
        }
    }

    private bool TryGetCachedLocked(string path, out PcmClip? clip)
    {
        if (_battleMusic is not null && path == BattleMusicPath)
            return _battleMusic.TryGetTarget(out clip);
        return _clips.TryGetValue(path, out clip);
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
            if (TryGetCachedLocked(relativePath, out var cached))
                return Task.FromResult<PcmClip?>(cached);
            long now = _clockMs();
            if (_failures.TryGetValue(relativePath, out var failure) && now < failure.RetryAfterMs)
                return Task.FromResult<PcmClip?>(null);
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
        string? errorMessage = null;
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
            errorMessage = error.Message;
            clip = null;
        }

        lock (_gate)
        {
            _inFlight.Remove(relativePath);
            if (_disposed)
                return null;
            if (clip is not null)
            {
                if (relativePath == BattleMusicPath)
                    _battleMusic = new(clip);
                else
                    _clips[relativePath] = clip;
                _failures.Remove(relativePath);
                return clip;
            }

            int failureCount = _failures.TryGetValue(relativePath, out var previous)
                ? previous.Count + 1
                : 1;
            long now = _clockMs();
            _failures[relativePath] = new FailureState(
                failureCount,
                now + RetryDelayMs(failureCount));
            if (failureCount == 1 && errorMessage is not null)
            {
                System.Diagnostics.Trace.TraceWarning(
                    $"Audio asset '{relativePath}' is unavailable: {errorMessage}");
            }
            return null;
        }
    }

    internal static int RetryDelayMs(int failureCount)
    {
        int shift = Math.Clamp(failureCount - 1, 0, 4);
        return Math.Min(MaxRetryDelayMs, BaseRetryDelayMs << shift);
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
            _battleMusic = null;
            _inFlight.Clear();
            _failures.Clear();
        }
    }

    private readonly record struct FailureState(int Count, long RetryAfterMs);
}
