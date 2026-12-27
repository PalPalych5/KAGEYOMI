using System;
using System.Diagnostics;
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
    private readonly Lock _sync = new();
    private readonly SemaphoreSlim _operationGate = new(1, 1);
    private readonly Func<LanEndpointSettings, CancellationToken, Task<INetworkMatchSession>> _establishSession;
    private INetworkMatchSession? _establishedSession;

    private volatile bool _disposed;

    internal event Action<int>? HostListening;

    public LanMatchConnector()
    {
        _establishSession = EstablishDefaultAsync;
    }

    internal LanMatchConnector(Func<LanEndpointSettings, CancellationToken, Task<INetworkMatchSession>> establishSession)
    {
        ArgumentNullException.ThrowIfNull(establishSession);
        _establishSession = establishSession;
    }

    public async Task ConnectAsync(LanEndpointSettings settings, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(settings);

        await _operationGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            await DiscardEstablishedSessionLockedAsync().ConfigureAwait(false);

            INetworkMatchSession? created = null;
            try
            {
                created = await _establishSession(settings, cancellationToken).ConfigureAwait(false);

                if (cancellationToken.IsCancellationRequested)
                {
                    await DisposeSafelyAsync(created).ConfigureAwait(false);
                    created = null;
                    cancellationToken.ThrowIfCancellationRequested();
                }

                bool disposedDuringEstablish = false;
                lock (_sync)
                {
                    if (_disposed)
                    {
                        disposedDuringEstablish = true;
                    }
                    else
                    {
                        _establishedSession = created;
                        created = null;
                    }
                }

                if (disposedDuringEstablish)
                {
                    await DisposeSafelyAsync(created).ConfigureAwait(false);
                    created = null;
                    throw new ObjectDisposedException(nameof(LanMatchConnector));
                }
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                await DisposeSafelyAsync(created).ConfigureAwait(false);
                throw;
            }
            catch (LanConnectionException)
            {
                await DisposeSafelyAsync(created).ConfigureAwait(false);
                throw;
            }
            catch (Exception error)
            {
                await DisposeSafelyAsync(created).ConfigureAwait(false);
                throw new LanConnectionException(MapConnectionError(settings.Mode, settings.Port, error), error);
            }
        }
        finally
        {
            _operationGate.Release();
        }
    }

    private async Task<INetworkMatchSession> EstablishDefaultAsync(
        LanEndpointSettings settings,
        CancellationToken cancellationToken)
    {
        INetworkMatchSession? created = null;
        try
        {
            if (settings.Mode == LanSetupMode.Host)
            {
                var host = new LanMatchHost(settings.PlayerName);
                created = host;
                host.StartListening(IPAddress.Any, settings.Port);
                try
                {
                    HostListening?.Invoke(host.BoundPort);
                }
                catch (Exception error)
                {
                    // Наблюдательный хук не должен срывать установление соединения.
                    Trace.TraceWarning($"HostListening subscriber failed: {error.Message}");
                }
                await host.AcceptClientAsync(cancellationToken: cancellationToken).ConfigureAwait(false);
                return host;
            }

            if (settings.Mode == LanSetupMode.Join)
            {
                var client = new LanMatchClient(settings.PlayerName);
                created = client;
                await client.ConnectAsync(settings.Address, settings.Port, cancellationToken: cancellationToken).ConfigureAwait(false);
                return client;
            }

            throw new ArgumentOutOfRangeException(nameof(settings), settings.Mode, "Неизвестный режим LAN-подключения.");
        }
        catch
        {
            await DisposeSafelyAsync(created).ConfigureAwait(false);
            throw;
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
        await _operationGate.WaitAsync().ConfigureAwait(false);
        try
        {
            await DiscardEstablishedSessionLockedAsync().ConfigureAwait(false);
        }
        finally
        {
            _operationGate.Release();
        }
    }

    private async Task DiscardEstablishedSessionLockedAsync()
    {
        INetworkMatchSession? pending;
        lock (_sync)
        {
            pending = _establishedSession;
            _establishedSession = null;
        }

        await DisposeSafelyAsync(pending).ConfigureAwait(false);
    }

    public async ValueTask DisposeAsync()
    {
        // Не освобождаем _operationGate (SemaphoreSlim), так как конкурентные ожидающие ConnectAsync
        // могут всё ещё ждать WaitAsync; _disposed предотвращает запуск новых подключений.
        lock (_sync)
            _disposed = true;
        await DiscardPendingSessionAsync().ConfigureAwait(false);
    }

    internal static string MapConnectionError(LanSetupMode mode, int port, Exception error)
    {
        var socketError = error as SocketException
                          ?? (error as IOException)?.InnerException as SocketException;
        if (socketError is not null)
        {
            return socketError.SocketErrorCode switch
            {
                SocketError.AddressAlreadyInUse =>
                    $"Порт {port} уже занят другим приложением. Выберите другой порт.",
                SocketError.AccessDenied => mode == LanSetupMode.Host
                    ? $"Нет прав для открытия порта {port} (порт может быть зарезервирован системой или ограничен политикой безопасности). Попробуйте другой порт."
                    : $"Система отклонила подключение к порту {port}. Проверьте права доступа, порт и правила сетевой безопасности.",
                SocketError.ConnectionRefused =>
                    $"Хост не принимает подключения на порту {port}. Убедитесь, что соперник создал матч и указал этот же порт.",
                SocketError.HostNotFound or SocketError.HostUnreachable or SocketError.NetworkUnreachable =>
                    "Не удалось достичь хоста в сети. Проверьте IP-адрес и убедитесь, что оба компьютера в одной сети.",
                SocketError.NetworkDown or SocketError.NetworkReset or SocketError.AddressNotAvailable =>
                    "Сетевой интерфейс недоступен или был отключён. Проверьте подключение к сети и попробуйте снова.",
                SocketError.TimedOut =>
                    "Истекло время ожидания подключения. Проверьте IP-адрес, порт, общую сеть и правила брандмауэра.",
                SocketError.ConnectionReset or SocketError.ConnectionAborted =>
                    "Соединение было прервано во время установки связи.",
                _ => mode == LanSetupMode.Host
                    ? "Не удалось открыть порт для ожидания соперника."
                    : "Не удалось подключиться к хосту."
            };
        }

        if (error is OperationCanceledException or TimeoutException)
            return "Истекло время ожидания подключения. Проверьте IP-адрес, порт, общую сеть и правила брандмауэра.";

        if (error is ArgumentOutOfRangeException)
            return "Указан некорректный порт. Используйте значение от 1 до 65535.";

        if (error is ArgumentException)
            return "Указан некорректный IP-адрес хоста.";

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
        catch (Exception error)
        {
            // Освобождение отменённой или сбойной сессии не должно скрывать исходную ошибку.
            Trace.TraceWarning($"Failed to dispose LAN session cleanly: {error.Message}");
        }
    }
}
