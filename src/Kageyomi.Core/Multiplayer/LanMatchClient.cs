using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Threading;
using System.Threading.Tasks;

namespace Kageyomi.Core.Multiplayer
{
   /// <summary>
   /// Клиент LAN-матча (Player2). Принимает авторитетные кадры, события и состояния от хоста,
   /// сохраняя идентичную историю MatchRecord и предоставляя копию публичного состояния для Predict.
   /// </summary>
   public class LanMatchClient : INetworkMatchSession
   {
      private readonly IGameSimulator _simulator;
      private readonly IActionCatalog _catalog;
      private readonly object _sync = new();
      private readonly SemaphoreSlim _sendLock = new(1, 1);
      private readonly List<DecisionLogEntry> _decisionLog = new();
      private readonly List<FrameSnapshot> _recordedSnapshots = new();
      private readonly List<CombatEvent> _recordedEvents = new();

      private readonly AsyncLocal<bool> _inReceiveLoop = new();
      private TcpClient? _client;
      private NetworkStream? _stream;
      private CancellationTokenSource? _sessionCts;
      private Task? _receiveLoop;
      private TaskCompletionSource? _disconnect;
      private string? _disconnectReason;

      private NetworkSessionStatus _status = NetworkSessionStatus.Idle;
      private GameState? _initialState;
      private GameState? _state;
      private FrameSnapshot? _currentSnapshot;
      private bool _hasSubmittedLocalChoice;
      private bool _isOpponentReady;
      private bool _localRematchRequested;
      private bool _opponentRematchRequested;
      private bool _disposed;
      private string _hostPlayerName = string.Empty;
      private string? _lastError;

      public LanMatchClient(
          string clientPlayerName,
          IGameSimulator? simulator = null,
          IActionCatalog? catalog = null)
      {
         ClientPlayerName = LanSessionHelpers.NormalizeName(clientPlayerName, "Игрок 2");
         _catalog = catalog ?? new DefaultActionCatalog();
         _simulator = simulator ?? new SimulationEngine(_catalog);
      }

      public NetworkSessionRole Role => NetworkSessionRole.Client;
      public PlayerId LocalPlayerId => PlayerId.Player2;
      public string ClientPlayerName { get; }

      public string HostPlayerName { get { lock (_sync) return _hostPlayerName; } }
      public NetworkSessionStatus Status { get { lock (_sync) return _status; } }
      public FrameSnapshot? CurrentSnapshot { get { lock (_sync) return _currentSnapshot; } }
      public DecisionWindow? CurrentWindow { get { lock (_sync) return _currentSnapshot?.ActiveDecisionWindow; } }
      public bool IsFinished { get { lock (_sync) return _status == NetworkSessionStatus.Finished; } }
      public string? LastError { get { lock (_sync) return _lastError; } }

      public bool IsAwaitingLocalChoice
      {
         get
         {
            lock (_sync)
            {
               return _status == NetworkSessionStatus.InMatch &&
                      _currentSnapshot?.ActiveDecisionWindow?.RequiresPlayer(LocalPlayerId) == true &&
                      !_hasSubmittedLocalChoice;
            }
         }
      }

      public bool HasSubmittedLocalChoice { get { lock (_sync) return _hasSubmittedLocalChoice; } }
      public bool IsOpponentReady { get { lock (_sync) return _isOpponentReady; } }
      public bool LocalRematchRequested { get { lock (_sync) return _localRematchRequested; } }
      public bool OpponentRematchRequested { get { lock (_sync) return _opponentRematchRequested; } }

      public event Action? StateChanged;
      public event Action<ResolvedTurn>? TurnResolved;
      public event Action<string>? ChoiceRejected;
      public event Action? MatchReset;
      public event Action<string>? Disconnected;

      /// <summary>
      /// Подключается к хосту по IP-адресу (или "localhost") и порту, проверяет совместимость версий.
      /// </summary>
      public async Task ConnectAsync(
          string ipAddress,
          int port,
          CancellationToken cancellationToken = default,
          TimeSpan? connectTimeout = null,
          TimeSpan? handshakeTimeout = null,
          int protocolVersionOverride = NetworkProtocolConstants.ProtocolVersion,
          string? rulesetVersionOverride = null)
      {
         if (port is < 1 or > 65535)
            throw new ArgumentOutOfRangeException(nameof(port), "Порт должен быть в диапазоне 1..65535.");

         if (!TryParseAddress(ipAddress, out var address))
            throw new ArgumentException($"Некорректный IP-адрес: '{ipAddress}'.", nameof(ipAddress));

         var client = new TcpClient { NoDelay = true };
         var sessionCts = new CancellationTokenSource();
         bool receiveLoopStarted = false;

         lock (_sync)
         {
            if (_disposed)
            {
               client.Dispose();
               sessionCts.Dispose();
               throw new ObjectDisposedException(nameof(LanMatchClient));
            }

            if (_status != NetworkSessionStatus.Idle)
            {
               client.Dispose();
               sessionCts.Dispose();
               throw new InvalidOperationException("Подключение уже выполняется или сессия уже использована.");
            }

            _status = NetworkSessionStatus.Connecting;
            _lastError = null;
            _client = client;
            _sessionCts = sessionCts;
         }
         StateChanged?.Invoke();

         try
         {
            using var connectCts = CancellationTokenSource.CreateLinkedTokenSource(
                cancellationToken,
                sessionCts.Token);
            connectCts.CancelAfter(connectTimeout ?? NetworkProtocolConstants.DefaultConnectTimeout);

            await client.ConnectAsync(address, port, connectCts.Token).ConfigureAwait(false);
            var stream = client.GetStream();

            lock (_sync)
            {
               if (_disposed || _status != NetworkSessionStatus.Connecting || !ReferenceEquals(_sessionCts, sessionCts))
                  throw new OperationCanceledException("Подключение было отменено.");

               _stream = stream;
               _status = NetworkSessionStatus.Handshaking;
            }
            StateChanged?.Invoke();

            using var hsCts = CancellationTokenSource.CreateLinkedTokenSource(
                cancellationToken,
                sessionCts.Token);
            hsCts.CancelAfter(handshakeTimeout ?? NetworkProtocolConstants.DefaultHandshakeTimeout);

            var hello = new NetworkEnvelope
            {
               Type = NetworkMessageType.Hello,
               Hello = new HelloPayload(
                   protocolVersionOverride,
                   rulesetVersionOverride ?? NetworkProtocolConstants.RulesetVersion,
                   ClientPlayerName)
            };

            await TcpMessageFramer.WriteMessageAsync(stream, hello, _sendLock, hsCts.Token).ConfigureAwait(false);

            var response = await TcpMessageFramer.ReadMessageAsync(stream, hsCts.Token).ConfigureAwait(false);
            if (response is null)
               throw new EndOfStreamException("Хост закрыл соединение во время рукопожатия.");

            if (response.Type == NetworkMessageType.HelloRejected)
               throw new InvalidOperationException(response.HelloRejected?.Reason ?? "Хост отклонил подключение.");

            if (response.Type != NetworkMessageType.HelloAccepted || response.HelloAccepted is null)
               throw new InvalidDataException("Получен неожиданный ответ на рукопожатие.");

            var accepted = response.HelloAccepted;
            if (accepted.ProtocolVersion != NetworkProtocolConstants.ProtocolVersion ||
                !string.Equals(accepted.RulesetVersion, NetworkProtocolConstants.RulesetVersion, StringComparison.Ordinal))
            {
               throw new InvalidOperationException("Несовместимая версия протокола или правил хоста.");
            }

            var initialState = NetworkMapper.ToDomain(accepted.InitialState);
            var initialSnapshot = NetworkMapper.Required(accepted.InitialSnapshot, nameof(HelloAcceptedPayload.InitialSnapshot));

            lock (_sync)
            {
               if (_disposed || _status != NetworkSessionStatus.Handshaking || !ReferenceEquals(_sessionCts, sessionCts))
                  throw new OperationCanceledException("Подключение было отменено во время рукопожатия.");

               _hostPlayerName = accepted.HostPlayerName;
               _initialState = initialState.Clone();
               _state = initialState;
               _currentSnapshot = initialSnapshot;
               _decisionLog.Clear();
               _recordedSnapshots.Clear();
               _recordedEvents.Clear();
               _hasSubmittedLocalChoice = false;
               _isOpponentReady = false;
               _localRematchRequested = false;
               _opponentRematchRequested = false;
               _status = NetworkSessionStatus.InMatch;
               _receiveLoop = Task.Run(() => ReceiveLoopAsync(stream, sessionCts));
               receiveLoopStarted = true;
            }

            StateChanged?.Invoke();
         }
         catch (OperationCanceledException)
         {
            await TerminateSessionAsync(NetworkSessionStatus.Disconnected, "Подключение отменено или истекло время ожидания.").ConfigureAwait(false);
            throw;
         }
         catch (Exception ex) when (ex is ObjectDisposedException or IOException &&
             (cancellationToken.IsCancellationRequested || sessionCts.IsCancellationRequested))
         {
            await TerminateSessionAsync(NetworkSessionStatus.Disconnected, "Подключение отменено или истекло время ожидания.").ConfigureAwait(false);
            var token = cancellationToken.IsCancellationRequested ? cancellationToken : sessionCts.Token;
            throw new OperationCanceledException("Подключение отменено или истекло время ожидания.", ex, token);
         }
         catch (Exception ex)
         {
            await TerminateSessionAsync(NetworkSessionStatus.Faulted, ex.Message).ConfigureAwait(false);
            throw;
         }
         finally
         {
            if (!receiveLoopStarted)
            {
               try { client.Dispose(); } catch { }
               sessionCts.Dispose();
            }
         }
      }

      public GameState? GetPublicStateCopy()
      {
         lock (_sync)
            return _state?.Clone();
      }

      public MatchRecord? GetMatchRecordCopy()
      {
         lock (_sync)
         {
            if (_initialState is null || _state is null)
               return null;

            return new MatchRecord
            {
               RulesetVersion = NetworkProtocolConstants.RulesetVersion,
               InitialState = _initialState.Clone(),
               DecisionLog = _decisionLog.ToArray(),
               FrameSnapshots = _recordedSnapshots.ToArray(),
               CombatEvents = _recordedEvents.ToArray(),
               Outcome = _state.Outcome
            };
         }
      }

      public async Task<ValidationResult> SubmitLocalChoiceAsync(
          int turnIndex,
          int frameIndex,
          DecisionChoice choice,
          CancellationToken cancellationToken = default)
      {
         ArgumentNullException.ThrowIfNull(choice);

         NetworkStream? stream;
         lock (_sync)
         {
            if (_status != NetworkSessionStatus.InMatch || _state is null || _currentSnapshot?.ActiveDecisionWindow is not { } window)
               return ValidationResult.Fail(UnavailableReason.NotInDecisionWindow, "Матч не активен.");

            if (window.TurnIndex != turnIndex || window.FrameIndex != frameIndex)
               return ValidationResult.Fail(UnavailableReason.NotInDecisionWindow, "Окно решений устарело.");

            if (!window.RequiresPlayer(LocalPlayerId) || _hasSubmittedLocalChoice)
               return ValidationResult.Fail(UnavailableReason.NotInDecisionWindow, "Выбор клиента сейчас не требуется.");

            var validation = _simulator.ValidateChoice(_state, LocalPlayerId, choice);
            if (!validation.IsValid)
               return validation;

            _hasSubmittedLocalChoice = true;
            stream = _stream;
         }

         if (stream is null)
            return ValidationResult.Fail(UnavailableReason.NotInDecisionWindow, "Соединение отсутствует.");

         var msg = new NetworkEnvelope
         {
            Type = NetworkMessageType.SubmitChoice,
            SubmitChoice = new SubmitChoicePayload(turnIndex, frameIndex, LocalPlayerId, NetworkMapper.ToDto(choice))
         };

         try
         {
            await TcpMessageFramer.WriteMessageAsync(stream, msg, _sendLock, cancellationToken).ConfigureAwait(false);
            StateChanged?.Invoke();
            return ValidationResult.Ok();
         }
         catch (Exception ex)
         {
            await TerminateSessionAsync(NetworkSessionStatus.Faulted, $"Ошибка отправки команды: {ex.Message}").ConfigureAwait(false);
            return ValidationResult.Fail(UnavailableReason.InvalidParameters, ex.Message);
         }
      }

      public async Task RequestRematchAsync(CancellationToken cancellationToken = default)
      {
         NetworkStream? stream;
         lock (_sync)
         {
            if (_status != NetworkSessionStatus.Finished || _stream is null)
               return;

            _localRematchRequested = true;
            stream = _stream;
         }

         try
         {
            await TcpMessageFramer.WriteMessageAsync(
                stream,
                new NetworkEnvelope { Type = NetworkMessageType.RematchRequest },
                _sendLock,
                cancellationToken).ConfigureAwait(false);
            StateChanged?.Invoke();
         }
         catch (Exception ex)
         {
            await TerminateSessionAsync(NetworkSessionStatus.Faulted, ex.Message).ConfigureAwait(false);
         }
      }

      public async Task DeclineRematchAsync(CancellationToken cancellationToken = default)
      {
         NetworkStream? stream;
         lock (_sync)
         {
            if (_status != NetworkSessionStatus.Finished || _stream is null)
               return;

            _localRematchRequested = false;
            _opponentRematchRequested = false;
            stream = _stream;
         }

         try
         {
            await TcpMessageFramer.WriteMessageAsync(
                stream,
                new NetworkEnvelope { Type = NetworkMessageType.RematchDeclined },
                _sendLock,
                cancellationToken).ConfigureAwait(false);
            StateChanged?.Invoke();
         }
         catch (Exception ex)
         {
            await TerminateSessionAsync(NetworkSessionStatus.Faulted, ex.Message).ConfigureAwait(false);
         }
      }

      public Task DisconnectAsync(string? reason = null) =>
          DisconnectAsync(reason, SendDisconnectAsync);

      internal Task DisconnectAsync(string? reason, Func<NetworkStream, string?, Task> send)
      {
         NetworkStream? stream;
         CancellationTokenSource? sessionCts;
         TaskCompletionSource completion;
         lock (_sync)
         {
            // Не ждём собственное завершение из обработчика события или цикла чтения.
            if (_status is NetworkSessionStatus.Disconnected or NetworkSessionStatus.Faulted)
               return Task.CompletedTask;
            if (_disconnect is not null)
               return _inReceiveLoop.Value ? Task.CompletedTask : _disconnect.Task;

            // Во время рукопожатия не отправляем Disconnect по сети и сразу отменяем ожидание,
            // чтобы ConnectAsync завершился OperationCanceledException, а не ObjectDisposedException.
            // В InMatch/Finished не отменяем sessionCts досрочно, чтобы не потерять первый исход чтения.
            bool inHandshake = _status is NetworkSessionStatus.Connecting or NetworkSessionStatus.Handshaking;
            stream = inHandshake ? null : _stream;
            sessionCts = inHandshake ? _sessionCts : null;
            _disconnectReason = reason ?? "Сессия завершена.";
            completion = _disconnect = new(TaskCreationOptions.RunContinuationsAsynchronously);
         }

         try { sessionCts?.Cancel(); } catch (ObjectDisposedException) { }
         return DisconnectCoreAsync(stream, reason, completion, send);
      }

      private async Task SendDisconnectAsync(NetworkStream stream, string? reason)
      {
         using var sendCts = new CancellationTokenSource(TimeSpan.FromSeconds(1));
         await TcpMessageFramer.WriteMessageAsync(
             stream,
             LanSessionHelpers.CreateDisconnectEnvelope(reason ?? "Клиент завершил сессию."),
             _sendLock,
             sendCts.Token).ConfigureAwait(false);
      }

      private async Task DisconnectCoreAsync(NetworkStream? stream, string? reason, TaskCompletionSource completion,
          Func<NetworkStream, string?, Task> send)
      {
         var outcome = NetworkSessionStatus.Disconnected;
         try
         {
            if (stream is not null)
               await send(stream, reason).ConfigureAwait(false);
         }
         catch (Exception ex) when (ex is OperationCanceledException or ObjectDisposedException ||
             LanSessionHelpers.IsTransportAbort(ex))
         {
            // Уведомить уже отключившегося участника невозможно.
         }
         catch (Exception ex)
         {
            outcome = NetworkSessionStatus.Faulted;
            reason = ex.Message;
         }

         try
         {
            await TerminateSessionAsync(outcome, reason ?? "Сессия завершена.", closing: completion).ConfigureAwait(false);
         }
         finally
         {
            completion.TrySetResult();
         }
      }

      public async ValueTask DisposeAsync()
      {
         lock (_sync)
         {
            if (_disposed) return;
            _disposed = true;
         }

         await DisconnectAsync("Сессия закрыта.").ConfigureAwait(false);

         Task? receiveLoop;
         lock (_sync)
            receiveLoop = _receiveLoop;

         if (!_inReceiveLoop.Value && receiveLoop is not null)
         {
            try { await receiveLoop.ConfigureAwait(false); } catch { }
         }

         _sendLock.Dispose();
      }

      private async Task ReceiveLoopAsync(NetworkStream stream, CancellationTokenSource sessionCts)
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
                  envelope = await TcpMessageFramer.ReadMessageAsync(stream, token).ConfigureAwait(false);
               }
               catch (IOException ex) when (LanSessionHelpers.IsTransportAbort(ex))
               {
                  await TerminateSessionAsync(NetworkSessionStatus.Faulted, $"Сетевая ошибка: {ex.Message}",
                      source: stream, abortedRead: true).ConfigureAwait(false);
                  return;
               }
               if (envelope is null)
               {
                  await TerminateSessionAsync(NetworkSessionStatus.Disconnected, "Хост отключился.", source: stream).ConfigureAwait(false);
                  return;
               }

               switch (envelope.Type)
               {
                  case NetworkMessageType.OpponentReady when envelope.OpponentReady is not null:
                     HandleOpponentReady(envelope.OpponentReady);
                     break;

                  case NetworkMessageType.ChoiceAccepted:
                     StateChanged?.Invoke();
                     break;

                  case NetworkMessageType.ChoiceRejected when envelope.ChoiceRejected is not null:
                     HandleChoiceRejected(envelope.ChoiceRejected);
                     break;

                  case NetworkMessageType.TurnResolved when envelope.TurnResolved is not null:
                     HandleTurnResolved(envelope.TurnResolved);
                     break;

                  case NetworkMessageType.RematchRequest:
                     lock (_sync)
                        _opponentRematchRequested = true;
                     StateChanged?.Invoke();
                     break;

                  case NetworkMessageType.RematchDeclined:
                     lock (_sync)
                     {
                        _localRematchRequested = false;
                        _opponentRematchRequested = false;
                     }
                     StateChanged?.Invoke();
                     break;

                  case NetworkMessageType.RematchStarted when envelope.RematchStarted is not null:
                     HandleRematchStarted(envelope.RematchStarted);
                     break;

                  case NetworkMessageType.Disconnect:
                     await TerminateSessionAsync(
                         NetworkSessionStatus.Disconnected,
                         envelope.Disconnect?.Reason ?? "Хост закрыл матч.", source: stream).ConfigureAwait(false);
                     return;
               }
            }
         }
         catch (OperationCanceledException) when (token.IsCancellationRequested)
         {
         }
         catch (Exception ex)
         {
            await TerminateSessionAsync(NetworkSessionStatus.Faulted, $"Сетевая ошибка: {ex.Message}", source: stream).ConfigureAwait(false);
         }
         finally
         {
            sessionCts.Dispose();
         }
      }

      private void HandleOpponentReady(OpponentReadyPayload payload)
      {
         lock (_sync)
         {
            if (_currentSnapshot?.ActiveDecisionWindow is { } window &&
                window.TurnIndex == payload.TurnIndex &&
                window.FrameIndex == payload.FrameIndex)
            {
               _isOpponentReady = true;
            }
         }

         StateChanged?.Invoke();
      }

      private void HandleChoiceRejected(ChoiceRejectedPayload payload)
      {
         lock (_sync)
         {
            if (_currentSnapshot?.ActiveDecisionWindow is { } window &&
                window.TurnIndex == payload.TurnIndex &&
                window.FrameIndex == payload.FrameIndex)
            {
               _hasSubmittedLocalChoice = false;
            }
         }

         ChoiceRejected?.Invoke(payload.ErrorMessage);
         StateChanged?.Invoke();
      }

      internal void HandleTurnResolved(TurnResolvedPayload payload)
      {
         NetworkMapper.Required(payload, nameof(TurnResolvedPayload));
         if (payload.FrameSnapshots is null || payload.FrameSnapshots.Count == 0)
            throw new InvalidDataException("Получен пустой TurnResolved без кадров.");
         NetworkMapper.Required(payload.AppliedChoices, nameof(TurnResolvedPayload.AppliedChoices));
         NetworkMapper.Required(payload.CombatEvents, nameof(TurnResolvedPayload.CombatEvents));
         NetworkMapper.Defined(payload.StopReason, nameof(TurnResolvedPayload.StopReason));

         var resolvedWindow = NetworkMapper.Required(payload.ResolvedWindow, nameof(TurnResolvedPayload.ResolvedWindow));
         var appliedChoices = payload.AppliedChoices.Select(NetworkMapper.ToDomain).ToArray();
         var snapshots = payload.FrameSnapshots.ToArray();
         var events = payload.CombatEvents.ToArray();
         var resultState = NetworkMapper.ToDomain(payload.ResultState);
         var outcome = NetworkMapper.Required(payload.Outcome, nameof(TurnResolvedPayload.Outcome));

         var resolved = new ResolvedTurn(
             resolvedWindow,
             appliedChoices,
             snapshots,
             events,
             payload.StopReason,
             outcome);

         bool shouldNotify = false;
         lock (_sync)
         {
            if (_disposed || _status is NetworkSessionStatus.Disconnected or NetworkSessionStatus.Faulted)
               return;

            _state = resultState;
            _currentSnapshot = resolved.FinalSnapshot;
            _hasSubmittedLocalChoice = false;
            _isOpponentReady = false;

            foreach (var c in appliedChoices)
               _decisionLog.Add(new DecisionLogEntry(resolvedWindow.TurnIndex, resolvedWindow.FrameIndex, c.PlayerId, c.Choice));
            _recordedSnapshots.AddRange(snapshots);
            _recordedEvents.AddRange(events);

            if (resultState.MatchStatus == MatchStatus.Finished)
               _status = NetworkSessionStatus.Finished;

            shouldNotify = true;
         }

         if (shouldNotify)
         {
            TurnResolved?.Invoke(resolved);
            StateChanged?.Invoke();
         }
      }

      internal void HandleRematchStarted(RematchStartedPayload payload)
      {
         NetworkMapper.Required(payload, nameof(RematchStartedPayload));
         var initialState = NetworkMapper.ToDomain(payload.InitialState);
         var initialSnapshot = NetworkMapper.Required(payload.InitialSnapshot, nameof(RematchStartedPayload.InitialSnapshot));

         bool shouldNotify = false;
         lock (_sync)
         {
            if (_disposed || _status is NetworkSessionStatus.Disconnected or NetworkSessionStatus.Faulted)
               return;

            _initialState = initialState.Clone();
            _state = initialState;
            _currentSnapshot = initialSnapshot;
            _decisionLog.Clear();
            _recordedSnapshots.Clear();
            _recordedEvents.Clear();
            _hasSubmittedLocalChoice = false;
            _isOpponentReady = false;
            _localRematchRequested = false;
            _opponentRematchRequested = false;
            _status = NetworkSessionStatus.InMatch;

            shouldNotify = true;
         }

         if (shouldNotify)
         {
            MatchReset?.Invoke();
            StateChanged?.Invoke();
         }
      }

      private async Task TerminateSessionAsync(NetworkSessionStatus status, string reason,
          NetworkStream? source = null, bool abortedRead = false, TaskCompletionSource? closing = null)
      {
         TcpClient? client;
         CancellationTokenSource? cts;
         Task? receiveLoop;
         bool notify;

         lock (_sync)
         {
            if ((closing is not null && closing != _disconnect) ||
                (source is not null && source != _stream))
               return;

            // Выбираем исход под тем же lock, что и запрос отключения.
            if (abortedRead && _disconnectReason is not null)
            {
               status = NetworkSessionStatus.Disconnected;
               reason = _disconnectReason;
            }

            bool alreadyTerminated = _status is NetworkSessionStatus.Disconnected or NetworkSessionStatus.Faulted;
            notify = !alreadyTerminated;
            if (!alreadyTerminated)
            {
               _status = status;
               _lastError = status == NetworkSessionStatus.Faulted ? reason : null;
            }
            _hasSubmittedLocalChoice = false;
            _isOpponentReady = false;

            client = _client;
            _client = null;
            _stream = null;
            cts = _sessionCts;
            _sessionCts = null;
            receiveLoop = _receiveLoop;
         }

         try { cts?.Cancel(); } catch (ObjectDisposedException) { }
         try { client?.Dispose(); } catch { }

         if (!_inReceiveLoop.Value && receiveLoop is not null)
         {
            try { await receiveLoop.ConfigureAwait(false); } catch { }
         }

         if (notify)
         {
            Disconnected?.Invoke(reason);
            StateChanged?.Invoke();
         }
      }

      private static bool TryParseAddress(string input, out IPAddress address)
      {
         address = IPAddress.Loopback;
         if (string.IsNullOrWhiteSpace(input))
            return false;

         string trimmed = input.Trim();
         if (string.Equals(trimmed, "localhost", StringComparison.OrdinalIgnoreCase))
         {
            address = IPAddress.Loopback;
            return true;
         }

         return IPAddress.TryParse(trimmed, out address!);
      }
   }
}