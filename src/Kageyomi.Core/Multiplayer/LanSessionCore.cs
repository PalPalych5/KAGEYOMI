using System;
using System.Collections.Generic;
using System.IO;
using System.Net.Sockets;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace Kageyomi.Core.Multiplayer
{
   /// <summary>
   /// Общий компонент транспорта, жизненного цикла и записи матча для <see cref="LanMatchHost"/>
   /// и <see cref="LanMatchClient"/>. Переиспользуется через композицию, без наследования ролей.
   /// </summary>
   internal sealed class LanSessionCore(IActionCatalog catalog)
   {
      private readonly List<DecisionLogEntry> _decisionLog = [];
      private readonly List<FrameSnapshot> _recordedSnapshots = [];
      private readonly List<CombatEvent> _recordedEvents = [];
      private readonly AsyncLocal<bool> _inReceiveLoop = new();

      public object Sync { get; } = new();
      public SemaphoreSlim SendLock { get; } = new(1, 1);
      public JsonSerializerOptions JsonOptions { get; } = TcpMessageFramer.CreateOptions(catalog);

      public TcpClient? Client;
      public NetworkStream? Stream;
      public CancellationTokenSource? SessionCts;
      public Task? ReceiveLoop;
      public TaskCompletionSource? Disconnect;
      public string? DisconnectReason;

      public NetworkSessionStatus Status = NetworkSessionStatus.Idle;
      public GameState? InitialState;
      public GameState? State;
      public FrameSnapshot? CurrentSnapshot;
      public string? LastError;
      public DisconnectKind DisconnectKind = DisconnectKind.None;
      public bool LocalRematchRequested;
      public bool OpponentRematchRequested;
      public bool Disposed;

      public static bool IsTransportAbort(Exception error) =>
          error is IOException
          {
             InnerException: SocketException
             {
                SocketErrorCode: SocketError.ConnectionAborted or SocketError.ConnectionReset
             }
          };

      public static string NormalizeName(string? name, string fallback)
      {
         string trimmed = (name ?? string.Empty).Trim();
         return string.IsNullOrEmpty(trimmed) ? fallback : trimmed;
      }

      public static NetworkEnvelope CreateDisconnectEnvelope(string reason) => new()
      {
         Type = NetworkMessageType.Disconnect,
         Disconnect = new DisconnectPayload(reason)
      };

      public Task SendAsync(NetworkStream stream, NetworkEnvelope envelope, CancellationToken cancellationToken) =>
          TcpMessageFramer.WriteMessageAsync(stream, envelope, SendLock, cancellationToken, JsonOptions);

      public Task<NetworkEnvelope?> ReadAsync(NetworkStream stream, CancellationToken cancellationToken) =>
          TcpMessageFramer.ReadMessageAsync(stream, cancellationToken, JsonOptions);

      public void InitializeMatchStateLocked(GameState initialState, FrameSnapshot initialSnapshot)
      {
         InitialState = initialState.Clone();
         State = initialState;
         CurrentSnapshot = initialSnapshot;
         _decisionLog.Clear();
         _recordedSnapshots.Clear();
         _recordedEvents.Clear();
         _recordedSnapshots.Add(initialSnapshot);
         _recordedEvents.AddRange(initialSnapshot.Events);
         LocalRematchRequested = false;
         OpponentRematchRequested = false;
         Status = NetworkSessionStatus.InMatch;
      }

      public void RecordResolvedTurnLocked(ResolvedTurn turn, GameState resultState)
      {
         State = resultState;
         CurrentSnapshot = turn.FinalSnapshot;

         foreach (var choice in turn.AppliedChoices)
            _decisionLog.Add(new DecisionLogEntry(turn.ResolvedWindow.TurnIndex, turn.ResolvedWindow.FrameIndex, choice.PlayerId, choice.Choice));
         _recordedSnapshots.AddRange(turn.FrameSnapshots);
         _recordedEvents.AddRange(turn.CombatEvents);

         if (resultState.MatchStatus == MatchStatus.Finished)
            Status = NetworkSessionStatus.Finished;
      }

      public GameState? GetPublicStateCopy()
      {
         lock (Sync)
            return State?.Clone();
      }

      public MatchRecord? GetMatchRecordCopy()
      {
         lock (Sync)
         {
            if (InitialState is null || State is null)
               return null;

            return new MatchRecord
            {
               RulesetVersion = NetworkProtocolConstants.RulesetVersion,
               InitialState = InitialState.Clone(),
               DecisionLog = [.. _decisionLog],
               FrameSnapshots = [.. _recordedSnapshots],
               CombatEvents = [.. _recordedEvents],
               Outcome = State.Outcome
            };
         }
      }

      public async Task DeclineRematchAsync(
          Action onStateChanged,
          Func<NetworkSessionStatus, string, DisconnectKind, Task> onFault,
          CancellationToken cancellationToken = default)
      {
         NetworkStream? stream;
         lock (Sync)
         {
            if (Status != NetworkSessionStatus.Finished || Stream is null)
               return;

            LocalRematchRequested = false;
            OpponentRematchRequested = false;
            stream = Stream;
         }

         try
         {
            await SendAsync(stream, new NetworkEnvelope { Type = NetworkMessageType.RematchDeclined }, cancellationToken)
                .ConfigureAwait(false);
            onStateChanged();
         }
         catch (Exception ex)
         {
            await onFault(NetworkSessionStatus.Faulted, ex.Message, DisconnectKind.TransportError).ConfigureAwait(false);
         }
      }

      public Task DisconnectAsync(
          string? reason,
          Func<NetworkStream, string?, Task> send,
          bool cancelDuringHandshake,
          Func<NetworkSessionStatus, string, DisconnectKind, TaskCompletionSource?, Task> terminate)
      {
         NetworkStream? stream;
         CancellationTokenSource? sessionCts = null;
         TaskCompletionSource completion;
         bool inHandshake;
         lock (Sync)
         {
            if (Status is NetworkSessionStatus.Disconnected or NetworkSessionStatus.Faulted)
               return Task.CompletedTask;
            if (Disconnect is not null)
               return _inReceiveLoop.Value ? Task.CompletedTask : Disconnect.Task;

            // Клиент во время рукопожатия не отправляет Disconnect по сети и сразу отменяет ожидание,
            // чтобы ConnectAsync завершился OperationCanceledException, а не ObjectDisposedException.
            inHandshake = cancelDuringHandshake &&
                Status is NetworkSessionStatus.Connecting or NetworkSessionStatus.Handshaking;
            stream = inHandshake ? null : Stream;
            sessionCts = inHandshake ? SessionCts : null;
            DisconnectReason = reason ?? "Сессия завершена.";
            completion = Disconnect = new(TaskCreationOptions.RunContinuationsAsynchronously);
         }

         var kind = inHandshake ? DisconnectKind.CancelledBeforeStart : DisconnectKind.SessionClosed;
         try { sessionCts?.Cancel(); } catch (ObjectDisposedException) { }
         return DisconnectCoreAsync(stream, reason, kind, completion, send, terminate);
      }

      public async Task SendDisconnectAsync(NetworkStream stream, string? reason, string defaultReason)
      {
         using var sendCts = new CancellationTokenSource(TimeSpan.FromSeconds(1));
         await SendAsync(stream, CreateDisconnectEnvelope(reason ?? defaultReason), sendCts.Token).ConfigureAwait(false);
      }

      private static async Task DisconnectCoreAsync(
          NetworkStream? stream,
          string? reason,
          DisconnectKind kind,
          TaskCompletionSource completion,
          Func<NetworkStream, string?, Task> send,
          Func<NetworkSessionStatus, string, DisconnectKind, TaskCompletionSource?, Task> terminate)
      {
         var outcome = NetworkSessionStatus.Disconnected;
         try
         {
            if (stream is not null)
               await send(stream, reason).ConfigureAwait(false);
         }
         catch (Exception ex) when (ex is OperationCanceledException or ObjectDisposedException ||
                                    IsTransportAbort(ex) ||
                                    ex is IOException { InnerException: SocketException { SocketErrorCode: SocketError.Shutdown } })
         {
            // При встречном закрытии сокета Linux может вернуть EPIPE (Shutdown) при отправке
            // последнего сообщения. Только здесь, при локальном отключении, это штатный исход.
         }
         catch (Exception ex)
         {
            outcome = NetworkSessionStatus.Faulted;
            kind = DisconnectKind.TransportError;
            reason = ex.Message;
         }

         try
         {
            await terminate(outcome, reason ?? "Сессия завершена.", kind, completion).ConfigureAwait(false);
         }
         finally
         {
            completion.TrySetResult();
         }
      }

      public async ValueTask DisposeAsync(Func<string, Task> disconnectAsync)
      {
         lock (Sync)
         {
            if (Disposed) return;
            Disposed = true;
         }

         await disconnectAsync("Сессия закрыта.").ConfigureAwait(false);

         Task? receiveLoop;
         lock (Sync)
            receiveLoop = ReceiveLoop;

         if (!_inReceiveLoop.Value && receiveLoop is not null)
         {
            try { await receiveLoop.ConfigureAwait(false); } catch { }
         }

         SendLock.Dispose();
      }

      public async Task RunReceiveLoopAsync(
          NetworkStream stream,
          CancellationTokenSource sessionCts,
          string peerEofReason,
          string peerDisconnectDefaultReason,
          Func<NetworkStream, NetworkEnvelope, CancellationToken, Task> handleMessageAsync,
          Action onStateChanged,
          Func<NetworkSessionStatus, string, DisconnectKind, NetworkStream?, bool, Task> terminateAsync)
      {
         _inReceiveLoop.Value = true;
         var token = sessionCts.Token;

         try
         {
            while (!token.IsCancellationRequested)
            {
               NetworkEnvelope? envelope;
               try
               {
                  envelope = await ReadAsync(stream, token).ConfigureAwait(false);
               }
               catch (IOException ex) when (IsTransportAbort(ex))
               {
                  await terminateAsync(NetworkSessionStatus.Faulted, $"Сетевая ошибка: {ex.Message}", DisconnectKind.TransportError, stream, true)
                      .ConfigureAwait(false);
                  return;
               }

               if (envelope is null)
               {
                  await terminateAsync(NetworkSessionStatus.Disconnected, peerEofReason, DisconnectKind.PeerLeft, stream, false)
                      .ConfigureAwait(false);
                  return;
               }

               switch (envelope.Type)
               {
                  case NetworkMessageType.RematchDeclined:
                     lock (Sync)
                     {
                        LocalRematchRequested = false;
                        OpponentRematchRequested = false;
                     }
                     onStateChanged();
                     break;

                  case NetworkMessageType.Disconnect:
                     await terminateAsync(
                         NetworkSessionStatus.Disconnected,
                         envelope.Disconnect?.Reason ?? peerDisconnectDefaultReason,
                         DisconnectKind.PeerLeft,
                         stream,
                         false).ConfigureAwait(false);
                     return;

                  default:
                     await handleMessageAsync(stream, envelope, token).ConfigureAwait(false);
                     break;
               }
            }
         }
         catch (OperationCanceledException) when (token.IsCancellationRequested)
         {
         }
         catch (Exception ex) when (ex is InvalidDataException or JsonException)
         {
            await terminateAsync(NetworkSessionStatus.Faulted, $"Ошибка протокола: {ex.Message}", DisconnectKind.ProtocolError, stream, false)
                .ConfigureAwait(false);
         }
         catch (Exception ex)
         {
            await terminateAsync(NetworkSessionStatus.Faulted, $"Сетевая ошибка: {ex.Message}", DisconnectKind.TransportError, stream, false)
                .ConfigureAwait(false);
         }
         finally
         {
            sessionCts.Dispose();
         }
      }

      public async Task TerminateSessionAsync(
          NetworkSessionStatus status,
          string reason,
          Action? onResetLocked,
          Func<Action?>? detachExtraLocked,
          Action<string> onDisconnected,
          Action onStateChanged,
          DisconnectKind kind = DisconnectKind.SessionClosed,
          NetworkStream? source = null,
          bool abortedRead = false,
          TaskCompletionSource? closing = null)
      {
         TcpClient? client;
         CancellationTokenSource? cts;
         Task? receiveLoop;
         Action? cleanupExtra;
         bool notify;

         lock (Sync)
         {
            if ((closing is not null && closing != Disconnect) ||
                (source is not null && source != Stream))
               return;

            // Выбираем исход под тем же lock, что и запрос отключения.
            if (abortedRead && DisconnectReason is not null)
            {
               status = NetworkSessionStatus.Disconnected;
               reason = DisconnectReason;
               kind = DisconnectKind.SessionClosed;
            }

            bool alreadyTerminated = Status is NetworkSessionStatus.Disconnected or NetworkSessionStatus.Faulted;
            notify = !alreadyTerminated;
            if (!alreadyTerminated)
            {
               Status = status;
               DisconnectKind = kind;
               LastError = status == NetworkSessionStatus.Faulted ? reason : null;
            }

            onResetLocked?.Invoke();
            cleanupExtra = detachExtraLocked?.Invoke();

            client = Client;
            Client = null;
            Stream = null;
            cts = SessionCts;
            SessionCts = null;
            receiveLoop = ReceiveLoop;
         }

         try { cts?.Cancel(); } catch (ObjectDisposedException) { }
         try { cleanupExtra?.Invoke(); } catch { }
         try { client?.Dispose(); } catch { }

         if (!_inReceiveLoop.Value && receiveLoop is not null)
         {
            try { await receiveLoop.ConfigureAwait(false); } catch { }
         }

         if (notify)
         {
            onDisconnected(reason);
            onStateChanged();
         }
      }
   }
}
