using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;
using Kageyomi.Core;

namespace Kageyomi.App.Multiplayer;

/// <summary>
/// Последовательное воспроизведение неизменяемых снимков Core.
/// Все операции выполняются в контексте владельца (в приложении — UI-поток).
/// Не рассчитывает игровые правила, не зависит от Avalonia и не хранит GameState.
/// </summary>
internal sealed class FramePlaybackController
{
    private static readonly double FrameIntervalMs =
        1000.0 / SimulationConstants.FramesPerSecond;

    private readonly Func<TimeSpan, CancellationToken, Task> _delay;
    private TaskCompletionSource<bool>? _resume;
    private long _pauseRevision;

    public FramePlaybackController(
        Func<TimeSpan, CancellationToken, Task>? delay = null)
    {
        _delay = delay ?? ((duration, token) => Task.Delay(duration, token));
    }

    public bool IsPlaying { get; private set; }
    public bool IsPaused => _resume is not null;

    public void SetPaused(bool paused)
    {
        if (paused == IsPaused)
            return;

        _pauseRevision++;
        if (paused)
        {
            _resume = new TaskCompletionSource<bool>(
                TaskCreationOptions.RunContinuationsAsynchronously);
        }
        else
        {
            var resume = _resume;
            _resume = null;
            resume!.TrySetResult(true);
        }
    }

    private async Task WaitUntilResumedAsync(CancellationToken token)
    {
        while (_resume is { } resume)
            await resume.Task.WaitAsync(token);

        token.ThrowIfCancellationRequested();
    }

    /// <summary>
    /// Публикует все снимки по порядку, без пропуска логических кадров.
    /// При перегрузке воспроизведение может замедлиться: не выдаём длинную
    /// очередь кадров мгновенно, пытаясь догнать настенные часы.
    /// </summary>
    public async Task PlayAsync(
        IReadOnlyList<FrameSnapshot> frames,
        Action<FrameSnapshot> publish,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(frames);
        ArgumentNullException.ThrowIfNull(publish);
        cancellationToken.ThrowIfCancellationRequested();

        if (IsPlaying)
            throw new InvalidOperationException("Воспроизведение уже выполняется.");

        IsPlaying = true;
        try
        {
            var clock = Stopwatch.StartNew();
            double deadline = 0;
            long pauseRevision = _pauseRevision;

            foreach (var frame in frames)
            {
                await WaitUntilResumedAsync(cancellationToken);
                if (pauseRevision != _pauseRevision)
                {
                    deadline = clock.Elapsed.TotalMilliseconds;
                    pauseRevision = _pauseRevision;
                }

                deadline += FrameIntervalMs;
                double now = clock.Elapsed.TotalMilliseconds;
                if (deadline <= now)
                    deadline = now + FrameIntervalMs;

                await _delay(TimeSpan.FromMilliseconds(
                    Math.Max(1.0, deadline - now)), cancellationToken);

                await WaitUntilResumedAsync(cancellationToken);
                if (pauseRevision != _pauseRevision)
                {
                    deadline = clock.Elapsed.TotalMilliseconds;
                    pauseRevision = _pauseRevision;
                }

                cancellationToken.ThrowIfCancellationRequested();
                publish(frame);
            }
        }
        finally
        {
            IsPlaying = false;
        }
    }
}
