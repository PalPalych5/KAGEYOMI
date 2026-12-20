using System;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Threading;
using System.Threading.Tasks;
using Kageyomi.App.Models;
using Kageyomi.Core.Multiplayer;

namespace Kageyomi.App.Multiplayer;

/// <summary>
/// Реализация <see cref="ILanMatchConnector"/> поверх <see cref="LanMatchHost"/>
/// и <see cref="LanMatchClient"/> из <c>Kageyomi.Core.Multiplayer</c>.
/// Создаёт и валидирует сетевую сессию, переводит технические ошибки в понятные
/// пользователю сообщения и передаёт владение готовой сессией оркестратору UI.
/// </summary>
internal sealed class LanMatchConnector : ILanMatchConnector, IAsyncDisposable
{
    private readonly object _sync = new();
    private INetworkMatchSession? _establishedSession;
    private Task _pendingCleanup = Task.CompletedTask;

    public async Task ConnectAsync(LanEndpointSettings settings, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(settings);

        await WaitForPendingCleanupAsync().ConfigureAwait(false);
        await DiscardPendingSessionAsync().ConfigureAwait(false);

        INetworkMatchSession? created = null;
        try
        {
            if (settings.Mode == LanSetupMode.Host)
            {
                var host = new LanMatchHost(settings.PlayerName);
                created = host;
                host.StartListening(IPAddress.Any, settings.Port);
                await host.AcceptClientAsync(cancellationToken).ConfigureAwait(false);
            }
            else if (settings.Mode == LanSetupMode.Join)
            {
                var client = new LanMatchClient(settings.PlayerName);
                created = client;
                await client.ConnectAsync(settings.Address, settings.Port, cancellationToken).ConfigureAwait(false);
            }
            else
            {
                throw new ArgumentOutOfRangeException(nameof(settings), settings.Mode, "Неизвестный режим LAN-подключения.");
            }

            if (cancellationToken.IsCancellationRequested)
            {
                await DisposeSafelyAsync(created).ConfigureAwait(false);
                created = null;
                cancellationToken.ThrowIfCancellationRequested();
            }

            lock (_sync)
            {
                _establishedSession = created;
                created = null;
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            TrackCleanup(created);
            await WaitForPendingCleanupAsync().ConfigureAwait(false);
            throw;
        }
        catch (LanConnectionException)
        {
            TrackCleanup(created);
            await WaitForPendingCleanupAsync().ConfigureAwait(false);
            throw;
        }
        catch (Exception error)
        {
            TrackCleanup(created);
            await WaitForPendingCleanupAsync().ConfigureAwait(false);
            throw new LanConnectionException(MapConnectionError(settings.Mode, settings.Port, error), error);
        }
    }

    /// <summary>
    /// Атомарно передаёт владение установленной сетевой сессией вызывающей стороне.
    /// </summary>
    public bool TryTakeEstablishedSession(out INetworkMatchSession? session)
    {
        lock (_sync)
        {
            session = _establishedSession;
            _establishedSession = null;
            return session is not null;
        }
    }

    /// <summary>
    /// Освобождает незабранную готовую сессию (например, при закрытии окна или отмене перехода).
    /// </summary>
    public async Task DiscardPendingSessionAsync()
    {
        INetworkMatchSession? pending;
        lock (_sync)
        {
            pending = _establishedSession;
            _establishedSession = null;
        }

        TrackCleanup(pending);
        await WaitForPendingCleanupAsync().ConfigureAwait(false);
    }

    private void TrackCleanup(INetworkMatchSession? session)
    {
        if (session is null)
            return;

        lock (_sync)
        {
            var previous = _pendingCleanup;
            _pendingCleanup = DisposeAfterAsync(previous, session);
        }
    }

    private async Task WaitForPendingCleanupAsync()
    {
        Task cleanup;
        lock (_sync)
            cleanup = _pendingCleanup;

        await cleanup.ConfigureAwait(false);
    }

    private static async Task DisposeAfterAsync(Task previous, INetworkMatchSession session)
    {
        try { await previous.ConfigureAwait(false); } catch { }
        await DisposeSafelyAsync(session).ConfigureAwait(false);
    }

    public async ValueTask DisposeAsync()
    {
        await DiscardPendingSessionAsync().ConfigureAwait(false);
    }

    internal static string MapConnectionError(LanSetupMode mode, int port, Exception error)
    {
        if (error is SocketException socketError)
        {
            return socketError.SocketErrorCode switch
            {
                SocketError.AddressAlreadyInUse => $"Порт {port} уже занят. Выберите другой порт.",
                SocketError.AccessDenied => $"Нет прав для использования порта {port}.",
                SocketError.ConnectionRefused => "Хост не отвечает или порт закрыт. Проверьте адрес и порт.",
                SocketError.HostNotFound or SocketError.HostUnreachable or SocketError.NetworkUnreachable =>
                    "Не удалось достичь указанного адреса в сети.",
                SocketError.TimedOut => "Истекло время ожидания ответа от соперника.",
                SocketError.ConnectionReset or SocketError.ConnectionAborted =>
                    "Соединение было прервано во время установки связи.",
                _ => mode == LanSetupMode.Host
                    ? "Не удалось открыть порт для ожидания соперника."
                    : "Не удалось подключиться к хосту."
            };
        }

        if (error is OperationCanceledException or TimeoutException)
            return "Истекло время ожидания ответа от соперника.";

        if (error is EndOfStreamException)
            return "Соперник закрыл соединение во время рукопожатия.";

        if (error is InvalidOperationException invalid && !string.IsNullOrWhiteSpace(invalid.Message))
            return invalid.Message.Trim();

        if (error is InvalidDataException)
            return "Получены некорректные данные при установке соединения.";

        return mode == LanSetupMode.Host
            ? "Не удалось создать матч. Попробуйте ещё раз."
            : "Не удалось подключиться. Попробуйте ещё раз.";
    }

    private static async Task DisposeSafelyAsync(INetworkMatchSession? session)
    {
        if (session is null)
            return;

        try
        {
            await session.DisposeAsync().ConfigureAwait(false);
        }
        catch
        {
            // Освобождение отменённой или сбойной сессии не должно скрывать исходную ошибку.
        }
    }
}
