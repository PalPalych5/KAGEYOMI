using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Threading;
using System.Threading.Tasks;

namespace Kageyomi.Core.Multiplayer
{
   /// <summary>
   /// Авторитетный хост LAN-матча (управляет Player1 и рассчитывает симуляцию через IGameSimulator).
   /// Подтверждённый выбор хоста никогда не отправляется клиенту до разрешения окна.
   /// </summary>
   public sealed class LanMatchHost : INetworkMatchSession
   {
      private readonly IGameSimulator _simulator;
      private readonly int _timeLimitFrames;
      private readonly object _sync = new();
      private readonly SemaphoreSlim _sendLock = new(1, 1);
      private readonly Dictionary<PlayerId, DecisionChoice> _submittedChoices = new();
      private readonly List<DecisionLogEntry> _decisionLog = new();
      private readonly List<FrameSnapshot> _recordedSnapshots = new();
      private readonly List<CombatEvent> _recordedEvents = new();

      private readonly AsyncLocal<bool> _inReceiveLoop = new();
      private TcpListener? _listener;
      private TcpClient? _client;
      private NetworkStream? _stream;
      private CancellationTokenSource? _sessionCts;
      private Task? _receiveLoop;
      private TaskCompletionSource? _disconnect;
      private string? _disconnectReason;

      private NetworkSessionStatus _status = NetworkSessionStatus.Idle;
      private bool _isAccepting;
      private GameState? _initialState;
      private GameState? _state;
      private FrameSnapshot? _currentSnapshot;
      private bool _isResolving;
      private bool _localRematchRequested;
      private bool _opponentRematchRequested;
      private bool _disposed;
      private string _clientPlayerName = string.Empty;
      private string? _lastError;

      public LanMatchHost(
          string hostPlayerName,
          IGameSimulator? simulator = null,
          int timeLimitFrames = SimulationConstants.DefaultMatchTimeLimitFrames)
      {
         HostPlayerName = NormalizeName(hostPlayerName, "Игрок 1");
         _simulator = simulator ?? new SimulationEngine();
         _timeLimitFrames = timeLimitFrames;
      }

      public NetworkSessionRole Role => NetworkSessionRole.Host;
      public PlayerId LocalPlayerId => PlayerId.Player1;
      public string HostPlayerName { get; }
      public int BoundPort { get; private set; }

      public string ClientPlayerName { get { lock (_sync) return _clientPlayerName; } }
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
                      !_isResolving &&
                      _currentSnapshot?.ActiveDecisionWindow?.RequiresPlayer(LocalPlayerId) == true &&
                      !_submittedChoices.ContainsKey(LocalPlayerId);
            }
         }
      }

      public bool HasSubmittedLocalChoice { get { lock (_sync) return _submittedChoices.ContainsKey(LocalPlayerId); } }
      public bool IsOpponentReady { get { lock (_sync) return _submittedChoices.ContainsKey(PlayerId.Player2); } }
      public bool LocalRematchRequested { get { lock (_sync) return _localRematchRequested; } }
      public bool OpponentRematchRequested { get { lock (_sync) return _opponentRematchRequested; } }

      public event Action? StateChanged;
      public event Action<NetworkResolvedTurn>? TurnResolved;
      public event Action<string>? ChoiceRejected { add { } remove { } }
      public event Action? MatchReset;
      public event Action<string>? Disconnected;

      /// <summary>
      /// Открывает TCP-порт для ожидания подключения клиента (port = 0 выбирает свободный порт ОС).
      /// </summary>
      public void StartListening(IPAddress? bindAddress = null, int port = NetworkProtocolConstants.DefaultPort)
      {
         if (port is < 0 or > 65535)
            throw new ArgumentOutOfRangeException(nameof(port), "Порт должен быть в диапазоне 0..65535.");

         lock (_sync)
         {
            ObjectDisposedException.ThrowIf(_disposed, this);
            if (_listener is not null)
               throw new InvalidOperationException("Сервер уже запущен.");

            _listener = new TcpListener(bindAddress ?? IPAddress.Any, port);
            _listener.Start(backlog: 1);
            BoundPort = ((IPEndPoint)_listener.LocalEndpoint).Port;
            _disconnect = null;
            _disconnectReason = null;
            _receiveLoop = null;
            _status = NetworkSessionStatus.Listening;
            _isAccepting = false;
            _lastError = null;
         }

         StateChanged?.Invoke();
      }

      /// <summary>
      /// Ожидает одного клиента, проверяет совместимость протокола и начинает матч.
      /// </summary>
      public async Task AcceptClientAsync(
          CancellationToken cancellationToken = default,
          TimeSpan? handshakeTimeout = null)
      {
         TcpListener listener;
         lock (_sync)
         {
            ObjectDisposedException.ThrowIf(_disposed, this);
            listener = _listener ?? throw new InvalidOperationException("Сначала вызовите StartListening.");
            if (_status != NetworkSessionStatus.Listening || _isAccepting)
               throw new InvalidOperationException("Хост уже ожидает подключение или сессия не в состоянии Listening.");

            _isAccepting = true;
         }

         TcpClient? accepted = null;
         CancellationTokenSource? sessionCts = null;
         bool receiveLoopStarted = false;

         try
         {
            accepted = await listener.AcceptTcpClientAsync(cancellationToken).ConfigureAwait(false);
            accepted.NoDelay = true;
            var stream = accepted.GetStream();
            sessionCts = new CancellationTokenSource();

            lock (_sync)
            {
               if (_disposed || _status != NetworkSessionStatus.Listening)
                  throw new OperationCanceledException("Сессия была закрыта до начала рукопожатия.");

               _client = accepted;
               _stream = stream;
               _sessionCts = sessionCts;
               _status = NetworkSessionStatus.Handshaking;
            }
            StateChanged?.Invoke();

            using var handshakeCts = CancellationTokenSource.CreateLinkedTokenSource(
                cancellationToken,
                sessionCts.Token);
            handshakeCts.CancelAfter(handshakeTimeout ?? NetworkProtocolConstants.DefaultHandshakeTimeout);

            var hello = await TcpMessageFramer.ReadMessageAsync(stream, handshakeCts.Token).ConfigureAwait(false);
            if (hello is null || hello.Type != NetworkMessageType.Hello || hello.Hello is null)
            {
               await SendRejectAndFailAsync(stream, "Ожидалось корректное сообщение рукопожатия Hello.", handshakeCts.Token)
                   .ConfigureAwait(false);
               throw new InvalidDataException("Некорректное рукопожатие клиента.");
            }

            if (hello.Hello.ProtocolVersion != NetworkProtocolConstants.ProtocolVersion)
            {
               string reason = $"Несовместимая версия протокола: клиент={hello.Hello.ProtocolVersion}, хост={NetworkProtocolConstants.ProtocolVersion}.";
               await SendRejectAndFailAsync(stream, reason, handshakeCts.Token).ConfigureAwait(false);
               throw new InvalidOperationException(reason);
            }

            if (!string.Equals(hello.Hello.RulesetVersion, NetworkProtocolConstants.RulesetVersion, StringComparison.Ordinal))
            {
               string reason = $"Несовместимая версия правил: клиент={hello.Hello.RulesetVersion}, хост={NetworkProtocolConstants.RulesetVersion}.";
               await SendRejectAndFailAsync(stream, reason, handshakeCts.Token).ConfigureAwait(false);
               throw new InvalidOperationException(reason);
            }

            string clientName = NormalizeName(hello.Hello.PlayerName, "Игрок 2");
            var initialState = _simulator.CreateInitialState(_timeLimitFrames);
            var initialSnapshot = _simulator.CreateSnapshot(initialState);

            var acceptEnvelope = new NetworkEnvelope
            {
               Type = NetworkMessageType.HelloAccepted,
               HelloAccepted = new HelloAcceptedPayload(
                   NetworkProtocolConstants.ProtocolVersion,
                   NetworkProtocolConstants.RulesetVersion,
                   PlayerId.Player2,
                   HostPlayerName,
                   clientName,
                   NetworkMapper.ToDto(initialState),
                   NetworkMapper.ToDto(initialSnapshot))
            };

            await TcpMessageFramer.WriteMessageAsync(stream, acceptEnvelope, _sendLock, handshakeCts.Token)
                .ConfigureAwait(false);

            lock (_sync)
            {
               if (_disposed || _status != NetworkSessionStatus.Handshaking || !ReferenceEquals(_sessionCts, sessionCts))
                  throw new OperationCanceledException("Сессия была закрыта во время рукопожатия.");

               _clientPlayerName = clientName;
               _initialState = initialState.Clone();
               _state = initialState;
               _currentSnapshot = initialSnapshot;
               _submittedChoices.Clear();
               _decisionLog.Clear();
               _recordedSnapshots.Clear();
               _recordedEvents.Clear();
               _localRematchRequested = false;
               _opponentRematchRequested = false;
               _status = NetworkSessionStatus.InMatch;

               var loopCts = sessionCts;
               _receiveLoop = Task.Run(() => ReceiveLoopAsync(stream, loopCts));
               receiveLoopStarted = true;
            }

            try { listener.Stop(); } catch { }

            StateChanged?.Invoke();
         }
         catch (OperationCanceledException)
         {
            bool shouldTerminate;
            lock (_sync)
            {
               shouldTerminate = _status is NetworkSessionStatus.Listening or NetworkSessionStatus.Handshaking &&
                                 (_client is null || ReferenceEquals(_client, accepted));
            }

            if (shouldTerminate)
               await TerminateSessionAsync(NetworkSessionStatus.Disconnected, "Ожидание подключения отменено.").ConfigureAwait(false);

            throw;
         }
         catch (Exception ex) when (accepted is not null && Status != NetworkSessionStatus.InMatch)
         {
            bool shouldTerminate;
            lock (_sync)
            {
               shouldTerminate = ReferenceEquals(_client, accepted);
            }

            if (shouldTerminate)
               await TerminateSessionAsync(NetworkSessionStatus.Faulted, ex.Message).ConfigureAwait(false);

            throw;
         }
         finally
         {
            lock (_sync)
            {
               _isAccepting = false;
            }

            if (!receiveLoopStarted)
            {
               try { accepted?.Dispose(); } catch { }
               sessionCts?.Dispose();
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

         bool shouldResolve = false;
         bool sendOpponentReady = false;
         NetworkStream? stream = null;

         lock (_sync)
         {
            if (_status != NetworkSessionStatus.InMatch || _state is null || _currentSnapshot?.ActiveDecisionWindow is not { } window)
               return ValidationResult.Fail(UnavailableReason.NotInDecisionWindow, "Матч не активен.");

            if (_isResolving)
               return ValidationResult.Fail(UnavailableReason.NotInDecisionWindow, "Ход уже рассчитывается.");

            if (window.TurnIndex != turnIndex || window.FrameIndex != frameIndex)
               return ValidationResult.Fail(UnavailableReason.NotInDecisionWindow, "Окно решений устарело.");

            if (!window.RequiresPlayer(LocalPlayerId) || _submittedChoices.ContainsKey(LocalPlayerId))
               return ValidationResult.Fail(UnavailableReason.NotInDecisionWindow, "Выбор хоста сейчас не требуется.");

            var validation = _simulator.ValidateChoice(_state, LocalPlayerId, choice);
            if (!validation.IsValid)
               return validation;

            _submittedChoices[LocalPlayerId] = choice;
            stream = _stream;

            if (window.Prompts.All(p => _submittedChoices.ContainsKey(p.PlayerId)))
            {
               _isResolving = true;
               shouldResolve = true;
            }
            else
            {
               sendOpponentReady = true;
            }
         }

         if (sendOpponentReady && stream is not null)
         {
            var readyMsg = new NetworkEnvelope
            {
               Type = NetworkMessageType.OpponentReady,
               OpponentReady = new OpponentReadyPayload(turnIndex, frameIndex, LocalPlayerId)
            };

            try
            {
               await TcpMessageFramer.WriteMessageAsync(stream, readyMsg, _sendLock, cancellationToken)
                   .ConfigureAwait(false);
            }
            catch (Exception ex)
            {
               string error = $"Ошибка отправки готовности: {ex.Message}";
               await TerminateSessionAsync(NetworkSessionStatus.Faulted, error).ConfigureAwait(false);
               return ValidationResult.Fail(UnavailableReason.InvalidParameters, error);
            }

            StateChanged?.Invoke();
            return ValidationResult.Ok();
         }

         if (shouldResolve)
            return await ResolveCurrentWindowAsync(cancellationToken).ConfigureAwait(false);

         return ValidationResult.Ok();
      }

      public async Task RequestRematchAsync(CancellationToken cancellationToken = default)
      {
         bool startRematch = false;
         NetworkStream? stream;

         lock (_sync)
         {
            if (_status != NetworkSessionStatus.Finished || _stream is null)
               return;

            _localRematchRequested = true;
            stream = _stream;
            startRematch = _opponentRematchRequested;
         }

         if (startRematch)
         {
            await StartRematchAndBroadcastAsync(stream, cancellationToken).ConfigureAwait(false);
            return;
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
         TaskCompletionSource completion;
         lock (_sync)
         {
            // Не ждём собственное завершение из обработчика события или цикла чтения.
            if (_status is NetworkSessionStatus.Disconnected or NetworkSessionStatus.Faulted)
               return Task.CompletedTask;
            if (_disconnect is not null)
               return _inReceiveLoop.Value ? Task.CompletedTask : _disconnect.Task;

            stream = _stream;
            _disconnectReason = reason ?? "Сессия завершена.";
            completion = _disconnect = new(TaskCreationOptions.RunContinuationsAsynchronously);
         }

         return DisconnectCoreAsync(stream, reason, completion, send);
      }

      private async Task SendDisconnectAsync(NetworkStream stream, string? reason)
      {
         using var sendCts = new CancellationTokenSource(TimeSpan.FromSeconds(1));
         await TcpMessageFramer.WriteMessageAsync(
             stream,
             new NetworkEnvelope
             {
                Type = NetworkMessageType.Disconnect,
                Disconnect = new DisconnectPayload(reason ?? "Хост завершил сессию.")
             },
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
             IsTransportAbort(ex))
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

      private static bool IsTransportAbort(Exception error) =>
          error is IOException { InnerException: SocketException
              { SocketErrorCode: SocketError.ConnectionAborted or SocketError.ConnectionReset } };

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
               catch (IOException ex) when (IsTransportAbort(ex))
               {
                  await TerminateSessionAsync(NetworkSessionStatus.Faulted, $"Сетевая ошибка: {ex.Message}",
                      source: stream, abortedRead: true).ConfigureAwait(false);
                  return;
               }
               if (envelope is null)
               {
                  await TerminateSessionAsync(NetworkSessionStatus.Disconnected, "Клиент отключился.", source: stream).ConfigureAwait(false);
                  return;
               }

               switch (envelope.Type)
               {
                  case NetworkMessageType.SubmitChoice when envelope.SubmitChoice is not null:
                     await HandleClientChoiceAsync(stream, envelope.SubmitChoice, token).ConfigureAwait(false);
                     break;

                  case NetworkMessageType.RematchRequest:
                     await HandleClientRematchRequestAsync(stream, token).ConfigureAwait(false);
                     break;

                  case NetworkMessageType.RematchDeclined:
                     lock (_sync)
                     {
                        _localRematchRequested = false;
                        _opponentRematchRequested = false;
                     }
                     StateChanged?.Invoke();
                     break;

                  case NetworkMessageType.Disconnect:
                     await TerminateSessionAsync(
                         NetworkSessionStatus.Disconnected,
                         envelope.Disconnect?.Reason ?? "Клиент покинул матч.", source: stream).ConfigureAwait(false);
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


      private async Task HandleClientChoiceAsync(
          NetworkStream stream,
          SubmitChoicePayload payload,
          CancellationToken token)
      {
         if (payload.PlayerId != PlayerId.Player2)
         {
            await SendChoiceRejectedAsync(stream, payload.TurnIndex, payload.FrameIndex, UnavailableReason.NotInDecisionWindow, "Клиент может отправлять команды только за Player2.", token).ConfigureAwait(false);
            return;
         }

         if (!NetworkMapper.TryToDomain(payload.Choice, out var choice, out var parseError) || choice is null)
         {
            await SendChoiceRejectedAsync(stream, payload.TurnIndex, payload.FrameIndex, UnavailableReason.InvalidParameters, parseError ?? "Некорректная команда.", token).ConfigureAwait(false);
            return;
         }

         bool shouldResolve = false;
         ValidationResult? rejection = null;

         lock (_sync)
         {
            if (_status != NetworkSessionStatus.InMatch || _state is null || _currentSnapshot?.ActiveDecisionWindow is not { } window)
            {
               rejection = ValidationResult.Fail(UnavailableReason.NotInDecisionWindow, "Матч не активен.");
            }
            else if (_isResolving)
            {
               rejection = ValidationResult.Fail(UnavailableReason.NotInDecisionWindow, "Ход уже рассчитывается.");
            }
            else if (window.TurnIndex != payload.TurnIndex || window.FrameIndex != payload.FrameIndex)
            {
               rejection = ValidationResult.Fail(UnavailableReason.NotInDecisionWindow, "Окно решений устарело.");
            }
            else if (!window.RequiresPlayer(PlayerId.Player2) || _submittedChoices.ContainsKey(PlayerId.Player2))
            {
               rejection = ValidationResult.Fail(UnavailableReason.NotInDecisionWindow, "Выбор Player2 сейчас не требуется.");
            }
            else
            {
               var validation = _simulator.ValidateChoice(_state, PlayerId.Player2, choice);
               if (!validation.IsValid)
               {
                  rejection = validation;
               }
               else
               {
                  _submittedChoices[PlayerId.Player2] = choice;
                  if (window.Prompts.All(p => _submittedChoices.ContainsKey(p.PlayerId)))
                  {
                     _isResolving = true;
                     shouldResolve = true;
                  }
               }
            }
         }

         if (rejection is not null)
         {
            await SendChoiceRejectedAsync(stream, payload.TurnIndex, payload.FrameIndex, rejection.Reason, rejection.ErrorMessage ?? "Команда отклонена.", token).ConfigureAwait(false);
            return;
         }

         await TcpMessageFramer.WriteMessageAsync(
             stream,
             new NetworkEnvelope
             {
                Type = NetworkMessageType.ChoiceAccepted,
                ChoiceAccepted = new ChoiceAcceptedPayload(payload.TurnIndex, payload.FrameIndex)
             },
             _sendLock,
             token).ConfigureAwait(false);

         if (shouldResolve)
            await ResolveCurrentWindowAsync(token).ConfigureAwait(false);
         else
            StateChanged?.Invoke();
      }

      private async Task<ValidationResult> ResolveCurrentWindowAsync(CancellationToken token)
      {
         GameState stateCopy;
         DecisionWindow window;
         IReadOnlyList<PlayerChoice> choices;
         NetworkStream? stream;

         lock (_sync)
         {
            if (_state is null || _currentSnapshot?.ActiveDecisionWindow is not { } activeWindow)
            {
               _isResolving = false;
               return ValidationResult.Fail(UnavailableReason.NotInDecisionWindow, "Окно решений больше не активно.");
            }

            window = activeWindow;
            stateCopy = _state.Clone();
            choices = window.Prompts
                .Select(p => new PlayerChoice(p.PlayerId, _submittedChoices[p.PlayerId]))
                .ToArray();
            stream = _stream;
         }

         SimulationResult simResult;
         try
         {
            simResult = await Task.Run(() => _simulator.ApplyChoicesAndSimulate(stateCopy, choices), token)
                .ConfigureAwait(false);
         }
         catch (OperationCanceledException)
         {
            const string error = "Расчёт хода отменён.";
            await TerminateSessionAsync(NetworkSessionStatus.Disconnected, error).ConfigureAwait(false);
            return ValidationResult.Fail(UnavailableReason.NotInDecisionWindow, error);
         }
         catch (Exception ex)
         {
            string error = $"Ошибка симуляции на хосте: {ex.Message}";
            await TerminateSessionAsync(NetworkSessionStatus.Faulted, error).ConfigureAwait(false);
            return ValidationResult.Fail(UnavailableReason.InvalidParameters, error);
         }

         var resolved = new NetworkResolvedTurn(
             window,
             choices,
             simResult.FrameSnapshots,
             simResult.CombatEvents,
             simResult.StopReason,
             simResult.Outcome);

         lock (_sync)
         {
            if (_status != NetworkSessionStatus.InMatch)
            {
               _isResolving = false;
               return ValidationResult.Fail(UnavailableReason.NotInDecisionWindow, _lastError ?? "Сессия завершена.");
            }

            _state = simResult.State;
            _currentSnapshot = resolved.FinalSnapshot;
            _submittedChoices.Clear();
            _isResolving = false;

            foreach (var c in choices)
               _decisionLog.Add(new DecisionLogEntry(window.TurnIndex, window.FrameIndex, c.PlayerId, c.Choice));
            _recordedSnapshots.AddRange(simResult.FrameSnapshots);
            _recordedEvents.AddRange(simResult.CombatEvents);

            if (simResult.State.MatchStatus == MatchStatus.Finished)
               _status = NetworkSessionStatus.Finished;
         }

         if (stream is not null)
         {
            try
            {
               await TcpMessageFramer.WriteMessageAsync(
                   stream,
                   new NetworkEnvelope
                   {
                      Type = NetworkMessageType.TurnResolved,
                      TurnResolved = new TurnResolvedPayload(
                          NetworkMapper.ToDto(window),
                          choices.Select(NetworkMapper.ToDto).ToArray(),
                          simResult.FrameSnapshots.Select(NetworkMapper.ToDto).ToArray(),
                          simResult.CombatEvents.Select(NetworkMapper.ToDto).ToArray(),
                          NetworkMapper.ToDto(simResult.State),
                          simResult.StopReason,
                          NetworkMapper.ToDto(simResult.Outcome))
                   },
                   _sendLock,
                   token).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
               string error = $"Ошибка отправки хода: {ex.Message}";
               await TerminateSessionAsync(NetworkSessionStatus.Faulted, error).ConfigureAwait(false);
               return ValidationResult.Fail(UnavailableReason.InvalidParameters, error);
            }
         }

         TurnResolved?.Invoke(resolved);
         StateChanged?.Invoke();
         return ValidationResult.Ok();
      }

      private async Task HandleClientRematchRequestAsync(NetworkStream stream, CancellationToken token)
      {
         bool startRematch;
         lock (_sync)
         {
            if (_status != NetworkSessionStatus.Finished)
               return;

            _opponentRematchRequested = true;
            startRematch = _localRematchRequested;
         }

         if (startRematch)
            await StartRematchAndBroadcastAsync(stream, token).ConfigureAwait(false);
         else
            StateChanged?.Invoke();
      }

      private async Task StartRematchAndBroadcastAsync(NetworkStream stream, CancellationToken token)
      {
         var initialState = _simulator.CreateInitialState(_timeLimitFrames);
         var initialSnapshot = _simulator.CreateSnapshot(initialState);

         lock (_sync)
         {
            _initialState = initialState.Clone();
            _state = initialState;
            _currentSnapshot = initialSnapshot;
            _submittedChoices.Clear();
            _decisionLog.Clear();
            _recordedSnapshots.Clear();
            _recordedEvents.Clear();
            _isResolving = false;
            _localRematchRequested = false;
            _opponentRematchRequested = false;
            _status = NetworkSessionStatus.InMatch;
         }

         try
         {
            await TcpMessageFramer.WriteMessageAsync(
                stream,
                new NetworkEnvelope
                {
                   Type = NetworkMessageType.RematchStarted,
                   RematchStarted = new RematchStartedPayload(
                       NetworkMapper.ToDto(initialState),
                       NetworkMapper.ToDto(initialSnapshot))
                },
                _sendLock,
                token).ConfigureAwait(false);
         }
         catch (Exception ex)
         {
            await TerminateSessionAsync(NetworkSessionStatus.Faulted, ex.Message).ConfigureAwait(false);
            return;
         }

         MatchReset?.Invoke();
         StateChanged?.Invoke();
      }

      private Task SendChoiceRejectedAsync(
          NetworkStream stream,
          int turnIndex,
          int frameIndex,
          UnavailableReason reason,
          string message,
          CancellationToken token) =>
          TcpMessageFramer.WriteMessageAsync(
              stream,
              new NetworkEnvelope
              {
                 Type = NetworkMessageType.ChoiceRejected,
                 ChoiceRejected = new ChoiceRejectedPayload(turnIndex, frameIndex, reason, message)
              },
              _sendLock,
              token);

      private Task SendRejectAndFailAsync(NetworkStream stream, string reason, CancellationToken token) =>
          TcpMessageFramer.WriteMessageAsync(
              stream,
              new NetworkEnvelope
              {
                 Type = NetworkMessageType.HelloRejected,
                 HelloRejected = new HelloRejectedPayload(reason)
              },
              _sendLock,
              token);

      private async Task TerminateSessionAsync(NetworkSessionStatus status, string reason,
          NetworkStream? source = null, bool abortedRead = false, TaskCompletionSource? closing = null)
      {
         TcpListener? listener;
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
            _isAccepting = false;
            _isResolving = false;
            _submittedChoices.Clear();

            listener = _listener;
            _listener = null;
            client = _client;
            _client = null;
            _stream = null;
            cts = _sessionCts;
            _sessionCts = null;
            receiveLoop = _receiveLoop;
         }

         try { cts?.Cancel(); } catch (ObjectDisposedException) { }
         try { listener?.Stop(); } catch { }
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

      private static string NormalizeName(string? name, string fallback)
      {
         string trimmed = (name ?? string.Empty).Trim();
         return string.IsNullOrEmpty(trimmed) ? fallback : trimmed;
      }
   }
}