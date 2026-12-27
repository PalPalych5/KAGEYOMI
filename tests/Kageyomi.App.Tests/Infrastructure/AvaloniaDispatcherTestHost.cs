using System;
using System.Reflection;
using System.Threading;
using Avalonia.Threading;

namespace Kageyomi.App.Tests.Infrastructure;

/// <summary>
/// Поднимает реальный Avalonia Dispatcher на выделенном UI-потоке для проверки
/// маршалинга событий через production-путь Dispatcher.UIThread.Post.
/// </summary>
internal static class AvaloniaDispatcherTestHost
{
    private static readonly Lock Gate = new();
    private static bool _started;
    private static Exception? _startupError;

    internal static int ThreadId { get; private set; }

    internal static void EnsureStarted()
    {
        lock (Gate)
        {
            if (_started)
            {
                if (_startupError is not null)
                    throw new InvalidOperationException("Avalonia Dispatcher test host failed.", _startupError);
                return;
            }

            ResetDispatcherForTests();

            using var ready = new ManualResetEventSlim(false);
            var thread = new Thread(() =>
            {
                try
                {
                    var dispatcher = Dispatcher.UIThread;
                    AvaloniaSynchronizationContext.InstallIfNeeded();
                    ThreadId = Environment.CurrentManagedThreadId;
                    ready.Set();
                    dispatcher.MainLoop(CancellationToken.None);
                }
                catch (Exception error)
                {
                    _startupError = error;
                    ready.Set();
                }
            })
            {
                IsBackground = true,
                Name = "Kageyomi.Tests.AvaloniaDispatcher"
            };
            thread.Start();

            if (!ready.Wait(TimeSpan.FromSeconds(10)))
                _startupError = new TimeoutException("Avalonia Dispatcher test host did not start.");
            _started = true;
            if (_startupError is not null)
                throw new InvalidOperationException("Avalonia Dispatcher test host failed.", _startupError);
        }
    }

    private static void ResetDispatcherForTests()
    {
        var method = typeof(Dispatcher).GetMethod(
            "ResetForUnitTests",
            BindingFlags.Static | BindingFlags.NonPublic)
            ?? typeof(Dispatcher).GetMethod(
                "ResetBeforeUnitTests",
                BindingFlags.Static | BindingFlags.NonPublic);
        method?.Invoke(null, null);
    }
}
