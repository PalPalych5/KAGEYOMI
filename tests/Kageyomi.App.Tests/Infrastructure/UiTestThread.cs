using System;
using System.Collections.Concurrent;
using System.Runtime.ExceptionServices;
using System.Threading;
using System.Threading.Tasks;

namespace Kageyomi.App.Tests.Infrastructure;

/// <summary>
/// Запускает тестовый сценарий на выделенном потоке с однопоточным
/// SynchronizationContext, имитируя UI-поток Avalonia: продолжения await
/// возвращаются на тот же поток, что позволяет проверять owner-thread контракты.
/// </summary>
internal static class UiTestThread
{
    public static void Run(Func<Task> action)
    {
        Exception? failure = null;
        var thread = new Thread(() =>
        {
            var context = new SingleThreadSynchronizationContext();
            var previous = SynchronizationContext.Current;
            SynchronizationContext.SetSynchronizationContext(context);
            try
            {
                var task = action();
                context.PumpUntilCompleted(task);
            }
            catch (Exception error)
            {
                failure = error;
            }
            finally
            {
                SynchronizationContext.SetSynchronizationContext(previous);
            }
        })
        {
            IsBackground = true,
            Name = "Kageyomi.Tests.UiThread"
        };
        thread.Start();
        if (!thread.Join(TimeSpan.FromSeconds(30)))
            throw new TimeoutException("UI-тест не завершился за 30 секунд.");
        if (failure is not null)
            ExceptionDispatchInfo.Capture(failure).Throw();
    }

    public static void Run(Action action) => Run(() =>
    {
        action();
        return Task.CompletedTask;
    });

    private sealed class SingleThreadSynchronizationContext : SynchronizationContext
    {
        private readonly BlockingCollection<(SendOrPostCallback Callback, object? State)> _queue = [];
        private readonly int _ownerThreadId = Environment.CurrentManagedThreadId;
        private volatile bool _completed;

        private bool TryPost(SendOrPostCallback d, object? state)
        {
            if (_completed)
                return false;
            try
            {
                _queue.Add((d, state));
                return true;
            }
            catch (InvalidOperationException)
            {
                // Очередь уже закрыта после завершения сценария.
                return false;
            }
        }

        public override void Post(SendOrPostCallback d, object? state)
        {
            ArgumentNullException.ThrowIfNull(d);
            _ = TryPost(d, state);
        }

        public override void Send(SendOrPostCallback d, object? state)
        {
            ArgumentNullException.ThrowIfNull(d);
            if (Environment.CurrentManagedThreadId == _ownerThreadId)
            {
                d(state);
                return;
            }

            // TaskCompletionSource вместо ManualResetEventSlim: после таймаута Wait(10s)
            // нет объекта ОС, который можно преждевременно Dispose() до выполнения делегата.
            var completion = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            bool posted = TryPost(_ =>
            {
                try
                {
                    d(state);
                    completion.TrySetResult();
                }
                catch (Exception caught)
                {
                    completion.TrySetException(caught);
                }
            }, null);

            if (!posted)
                throw new InvalidOperationException("UI test thread synchronization context has already completed.");

            if (!completion.Task.Wait(TimeSpan.FromSeconds(10)))
                throw new TimeoutException("UI test thread Send() timed out waiting for the owner thread.");

            completion.Task.GetAwaiter().GetResult();
        }

        public void PumpUntilCompleted(Task task)
        {
            task.ContinueWith(
                _ => _completed = true,
                CancellationToken.None,
                TaskContinuationOptions.ExecuteSynchronously,
                TaskScheduler.Default);

            ExceptionDispatchInfo? callbackError = null;
            while (!_completed || _queue.Count > 0)
            {
                if (!_queue.TryTake(out var work, 10))
                {
                    if (_completed)
                        break;
                    continue;
                }

                try
                {
                    work.Callback(work.State);
                }
                catch (Exception error)
                {
                    callbackError ??= ExceptionDispatchInfo.Capture(error);
                }
            }

            try
            {
                task.GetAwaiter().GetResult();
                callbackError?.Throw();
            }
            finally
            {
                _completed = true;
                _queue.CompleteAdding();
            }
        }
    }
}
