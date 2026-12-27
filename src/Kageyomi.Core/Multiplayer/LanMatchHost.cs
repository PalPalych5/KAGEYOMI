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
   public class LanMatchHost : INetworkMatchSession
   {
      private readonly IGameSimulator _simulator;
      private readonly int _timeLimitFrames;
      private readonly LanSessionCore _core;
      private readonly Dictionary<PlayerId, DecisionChoice> _submittedChoices = new();

      private TcpListener? _listener;
      private bool _isAccepting;
      private bool _isResolving;
      private string _clientPlayerName = string.Empty;

      public LanMatchHost(
          string hostPlayerName,
          IGameSimulator? simulator = null,
          int timeLimitFrames = SimulationConstants.DefaultMatchTimeLimitFrames,
          IActionCatalog? catalog = null)
      {
         HostPlayerName = LanSessionCore.NormalizeName(hostPlayerName, "Игрок 1");
         _simulator = simulator ?? new SimulationEngine();
         _timeLimitFrames = timeLimitFrames;
         _core = new LanSessionCore(catalog ?? new DefaultActionCatalog());
      }

      internal TcpClient? TransportClient => _core.Client;

      public NetworkSessionRole Role => NetworkSessionRole.Host;
      public PlayerId LocalPlayerId => PlayerId.Player1;
      public string HostPlayerName { get; }
      public int BoundPort { get; private set; }

      public string ClientPlayerName { get { lock (_core.Sync) return _clientPlayerName; } }
      public NetworkSessionStatus Status { get { lock (_core.Sync) return _core.Status; } }
      public FrameSnapshot? CurrentSnapshot { get { lock (_core.Sync) return _core.CurrentSnapshot; } }
      public DecisionWindow? CurrentWindow { get { lock (_core.Sync) return _core.CurrentSnapshot?.ActiveDecisionWindow; } }
      public bool IsFinished { get { lock (_core.Sync) return _core.Status == NetworkSessionStatus.Finished; } }
      public string? LastError { get { lock (_core.Sync) return _core.LastError; } }
      public DisconnectKind DisconnectKind { get { lock (_core.Sync) return _core.DisconnectKind; } }

      public bool IsAwaitingLocalChoice
      {
         get
         {
            lock (_core.Sync)
            {
               return _core.Status == NetworkSessionStatus.InMatch &&
                      !_isResolving &&
                      _core.CurrentSnapshot?.ActiveDecisionWindow?.RequiresPlayer(LocalPlayerId) == true &&
                      !_submittedChoices.ContainsKey(LocalPlayerId);
            }
         }
      }

      public bool HasSubmittedLocalChoice { get { lock (_core.Sync) return _submittedChoices.ContainsKey(LocalPlayerId); } }
      public bool IsOpponentReady { get { lock (_core.Sync) return _submittedChoices.ContainsKey(PlayerId.Player2); } }
      public bool LocalRematchRequested { get { lock (_core.Sync) return _core.LocalRematchRequested; } }
      public bool OpponentRematchRequested { get { lock (_core.Sync) return _core.OpponentRematchRequested; } }

      public event Action? StateChanged;
      public event Action<ResolvedTurn>? TurnResolved;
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

         lock (_core.Sync)
         {
            ObjectDisposedException.ThrowIf(_core.Disposed, this);
            if (_listener is not null)
               throw new InvalidOperationException("Сервер уже запущен.");

            _listener = new TcpListener(bindAddress ?? IPAddress.Any, port);
            _listener.Start(backlog: 1);
            BoundPort = ((IPEndPoint)_listener.LocalEndpoint).Port;
            _core.Disconnect = null;
            _core.DisconnectReason = null;
            _core.ReceiveLoop = null;
            _core.Status = NetworkSessionStatus.Listening;
            _isAccepting = false;
            _core.LastError = null;
            _core.DisconnectKind = DisconnectKind.None;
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
         lock (_core.Sync)
         {
            ObjectDisposedException.ThrowIf(_core.Disposed, this);
            listener = _listener ?? throw new InvalidOperationException("Сначала вызовите StartListening.");
            if (_core.Status != NetworkSessionStatus.Listening || _isAccepting)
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

            lock (_core.Sync)
            {
               if (_core.Disposed || _core.Status != NetworkSessionStatus.Listening)
                  throw new OperationCanceledException("Сессия была закрыта до начала рукопожатия.");

               _core.Client = accepted;
               _core.Stream = stream;
               _core.SessionCts = sessionCts;
               _core.Status = NetworkSessionStatus.Handshaking;
            }
            StateChanged?.Invoke();

            using var handshakeCts = CancellationTokenSource.CreateLinkedTokenSource(
                cancellationToken,
                sessionCts.Token);
            handshakeCts.CancelAfter(handshakeTimeout ?? NetworkProtocolConstants.DefaultHandshakeTimeout);

            var hello = await _core.ReadAsync(stream, handshakeCts.Token).ConfigureAwait(false);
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

            string clientName = LanSessionCore.NormalizeName(hello.Hello.PlayerName, "Игрок 2");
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
                   initialSnapshot)
            };

            await _core.SendAsync(stream, acceptEnvelope, handshakeCts.Token).ConfigureAwait(false);

            lock (_core.Sync)
            {
               if (_core.Disposed || _core.Status != NetworkSessionStatus.Handshaking || !ReferenceEquals(_core.SessionCts, sessionCts))
                  throw new OperationCanceledException("Сессия была закрыта во время рукопожатия.");

               _clientPlayerName = clientName;
               _submittedChoices.Clear();
               _core.InitializeMatchStateLocked(initialState, initialSnapshot);

               var loopCts = sessionCts;
               _core.ReceiveLoop = Task.Run(() => _core.RunReceiveLoopAsync(
                   stream,
                   loopCts,
                   "Клиент отключился.",
                   "Клиент покинул матч.",
                   HandleMessageAsync,
                   () => StateChanged?.Invoke(),
                   (st, rsn, kind, src, aborted) => TerminateSessionAsync(st, rsn, kind, src, aborted)));
               receiveLoopStarted = true;
            }

            try { listener.Stop(); } catch { }
            StateChanged?.Invoke();
         }
         catch (OperationCanceledException)
         {
            bool shouldTerminate;
            lock (_core.Sync)
            {
               shouldTerminate = _core.Status is NetworkSessionStatus.Listening or NetworkSessionStatus.Handshaking &&
                                 (_core.Client is null || ReferenceEquals(_core.Client, accepted));
            }

            if (shouldTerminate)
               await TerminateSessionAsync(NetworkSessionStatus.Disconnected, "Ожидание подключения отменено.", DisconnectKind.CancelledBeforeStart).ConfigureAwait(false);

            throw;
         }
         catch (Exception ex) when (accepted is not null && Status != NetworkSessionStatus.InMatch)
         {
            bool shouldTerminate;
            lock (_core.Sync)
               shouldTerminate = ReferenceEquals(_core.Client, accepted);

            if (shouldTerminate)
               await TerminateSessionAsync(NetworkSessionStatus.Faulted, ex.Message, DisconnectKind.TransportError).ConfigureAwait(false);

            throw;
         }
         finally
         {
            lock (_core.Sync)
               _isAccepting = false;

            if (!receiveLoopStarted)
            {
               try { accepted?.Dispose(); } catch { }
               sessionCts?.Dispose();
            }
         }
      }

      public GameState? GetPublicStateCopy() => _core.GetPublicStateCopy();
      public MatchRecord? GetMatchRecordCopy() => _core.GetMatchRecordCopy();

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

         lock (_core.Sync)
         {
            if (_core.Status != NetworkSessionStatus.InMatch || _core.State is null || _core.CurrentSnapshot?.ActiveDecisionWindow is not { } window)
               return ValidationResult.Fail(UnavailableReason.NotInDecisionWindow, "Матч не активен.");

            if (_isResolving)
               return ValidationResult.Fail(UnavailableReason.NotInDecisionWindow, "Ход уже рассчитывается.");

            if (window.TurnIndex != turnIndex || window.FrameIndex != frameIndex)
               return ValidationResult.Fail(UnavailableReason.NotInDecisionWindow, "Окно решений устарело.");

            if (!window.RequiresPlayer(LocalPlayerId) || _submittedChoices.ContainsKey(LocalPlayerId))
               return ValidationResult.Fail(UnavailableReason.NotInDecisionWindow, "Выбор хоста сейчас не требуется.");

            var validation = _simulator.ValidateChoice(_core.State, LocalPlayerId, choice);
            if (!validation.IsValid)
               return validation;

            _submittedChoices[LocalPlayerId] = choice;
            stream = _core.Stream;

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
               await _core.SendAsync(stream, readyMsg, cancellationToken).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
               string error = $"Ошибка отправки готовности: {ex.Message}";
               await TerminateSessionAsync(NetworkSessionStatus.Faulted, error, DisconnectKind.TransportError).ConfigureAwait(false);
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
         bool startRematch;
         NetworkStream? stream;

         lock (_core.Sync)
         {
            if (_core.Status != NetworkSessionStatus.Finished || _core.Stream is null)
               return;

            _core.LocalRematchRequested = true;
            stream = _core.Stream;
            startRematch = _core.OpponentRematchRequested;
         }

         if (startRematch)
         {
            await StartRematchAndBroadcastAsync(stream, cancellationToken).ConfigureAwait(false);
            return;
         }

         try
         {
            await _core.SendAsync(stream, new NetworkEnvelope { Type = NetworkMessageType.RematchRequest }, cancellationToken)
                .ConfigureAwait(false);
            StateChanged?.Invoke();
         }
         catch (Exception ex)
         {
            await TerminateSessionAsync(NetworkSessionStatus.Faulted, ex.Message, DisconnectKind.TransportError).ConfigureAwait(false);
         }
      }

      public Task DeclineRematchAsync(CancellationToken cancellationToken = default) =>
          _core.DeclineRematchAsync(
              cancellationToken,
              () => StateChanged?.Invoke(),
              (st, rsn, kind) => TerminateSessionAsync(st, rsn, kind));

      public Task DisconnectAsync(string? reason = null) =>
          DisconnectAsync(reason, (stream, r) => _core.SendDisconnectAsync(stream, r, "Хост завершил сессию."));

      internal Task DisconnectAsync(string? reason, Func<NetworkStream, string?, Task> send) =>
          _core.DisconnectAsync(
              reason,
              send,
              cancelDuringHandshake: false,
              (st, rsn, kind, closing) => TerminateSessionAsync(st, rsn, kind, closing: closing));

      public ValueTask DisposeAsync()
      {
         GC.SuppressFinalize(this);
         return _core.DisposeAsync(reason => DisconnectAsync(reason));
      }

      private async Task HandleMessageAsync(NetworkStream stream, NetworkEnvelope envelope, CancellationToken token)
      {
         switch (envelope.Type)
         {
            case NetworkMessageType.SubmitChoice when envelope.SubmitChoice is not null:
               await HandleClientChoiceAsync(stream, envelope.SubmitChoice, token).ConfigureAwait(false);
               break;

            case NetworkMessageType.RematchRequest:
               await HandleClientRematchRequestAsync(stream, token).ConfigureAwait(false);
               break;
         }
      }

      private async Task HandleClientChoiceAsync(NetworkStream stream, SubmitChoicePayload payload, CancellationToken token)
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

         lock (_core.Sync)
         {
            if (_core.Status != NetworkSessionStatus.InMatch || _core.State is null || _core.CurrentSnapshot?.ActiveDecisionWindow is not { } window)
               rejection = ValidationResult.Fail(UnavailableReason.NotInDecisionWindow, "Матч не активен.");
            else if (_isResolving)
               rejection = ValidationResult.Fail(UnavailableReason.NotInDecisionWindow, "Ход уже рассчитывается.");
            else if (window.TurnIndex != payload.TurnIndex || window.FrameIndex != payload.FrameIndex)
               rejection = ValidationResult.Fail(UnavailableReason.NotInDecisionWindow, "Окно решений устарело.");
            else if (!window.RequiresPlayer(PlayerId.Player2) || _submittedChoices.ContainsKey(PlayerId.Player2))
               rejection = ValidationResult.Fail(UnavailableReason.NotInDecisionWindow, "Выбор Player2 сейчас не требуется.");
            else
            {
               var validation = _simulator.ValidateChoice(_core.State, PlayerId.Player2, choice);
               if (!validation.IsValid)
                  rejection = validation;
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

         await _core.SendAsync(
             stream,
             new NetworkEnvelope
             {
                Type = NetworkMessageType.ChoiceAccepted,
                ChoiceAccepted = new ChoiceAcceptedPayload(payload.TurnIndex, payload.FrameIndex)
             },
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

         lock (_core.Sync)
         {
            if (_core.State is null || _core.CurrentSnapshot?.ActiveDecisionWindow is not { } activeWindow)
            {
               _isResolving = false;
               return ValidationResult.Fail(UnavailableReason.NotInDecisionWindow, "Окно решений больше не активно.");
            }

            window = activeWindow;
            stateCopy = _core.State.Clone();
            choices = window.Prompts
                .Select(p => new PlayerChoice(p.PlayerId, _submittedChoices[p.PlayerId]))
                .ToArray();
            stream = _core.Stream;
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
            await TerminateSessionAsync(NetworkSessionStatus.Disconnected, error, DisconnectKind.CancelledBeforeStart).ConfigureAwait(false);
            return ValidationResult.Fail(UnavailableReason.NotInDecisionWindow, error);
         }
         catch (Exception ex)
         {
            string error = $"Ошибка симуляции на хосте: {ex.Message}";
            await TerminateSessionAsync(NetworkSessionStatus.Faulted, error).ConfigureAwait(false);
            return ValidationResult.Fail(UnavailableReason.InvalidParameters, error);
         }

         var resolved = new ResolvedTurn(
             window,
             choices,
             simResult.FrameSnapshots,
             simResult.CombatEvents,
             simResult.StopReason,
             simResult.Outcome);

         lock (_core.Sync)
         {
            if (_core.Status != NetworkSessionStatus.InMatch)
            {
               _isResolving = false;
               return ValidationResult.Fail(UnavailableReason.NotInDecisionWindow, _core.LastError ?? "Сессия завершена.");
            }

            _submittedChoices.Clear();
            _isResolving = false;
            _core.RecordResolvedTurnLocked(resolved, simResult.State);
         }

         if (stream is not null)
         {
            try
            {
               await _core.SendAsync(
                   stream,
                   new NetworkEnvelope
                   {
                      Type = NetworkMessageType.TurnResolved,
                      TurnResolved = new TurnResolvedPayload(
                          window,
                          choices.Select(NetworkMapper.ToDto).ToArray(),
                          simResult.FrameSnapshots.ToArray(),
                          simResult.CombatEvents.ToArray(),
                          NetworkMapper.ToDto(simResult.State),
                          simResult.StopReason,
                          simResult.Outcome)
                   },
                   token).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
               string error = $"Ошибка отправки хода: {ex.Message}";
               await TerminateSessionAsync(NetworkSessionStatus.Faulted, error, DisconnectKind.TransportError).ConfigureAwait(false);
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
         lock (_core.Sync)
         {
            if (_core.Status != NetworkSessionStatus.Finished)
               return;

            _core.OpponentRematchRequested = true;
            startRematch = _core.LocalRematchRequested;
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

         lock (_core.Sync)
         {
            _submittedChoices.Clear();
            _isResolving = false;
            _core.InitializeMatchStateLocked(initialState, initialSnapshot);
         }

         try
         {
            await _core.SendAsync(
                stream,
                new NetworkEnvelope
                {
                   Type = NetworkMessageType.RematchStarted,
                   RematchStarted = new RematchStartedPayload(NetworkMapper.ToDto(initialState), initialSnapshot)
                },
                token).ConfigureAwait(false);
         }
         catch (Exception ex)
         {
            await TerminateSessionAsync(NetworkSessionStatus.Faulted, ex.Message, DisconnectKind.TransportError).ConfigureAwait(false);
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
          _core.SendAsync(
              stream,
              new NetworkEnvelope
              {
                 Type = NetworkMessageType.ChoiceRejected,
                 ChoiceRejected = new ChoiceRejectedPayload(turnIndex, frameIndex, reason, message)
              },
              token);

      private Task SendRejectAndFailAsync(NetworkStream stream, string reason, CancellationToken token) =>
          _core.SendAsync(
              stream,
              new NetworkEnvelope
              {
                 Type = NetworkMessageType.HelloRejected,
                 HelloRejected = new HelloRejectedPayload(reason)
              },
              token);

      private Task TerminateSessionAsync(
          NetworkSessionStatus status,
          string reason,
          DisconnectKind kind = DisconnectKind.SessionClosed,
          NetworkStream? source = null,
          bool abortedRead = false,
          TaskCompletionSource? closing = null) =>
          _core.TerminateSessionAsync(
              status,
              reason,
              onResetLocked: () =>
              {
                 _isAccepting = false;
                 _isResolving = false;
                 _submittedChoices.Clear();
              },
              detachExtraLocked: () =>
              {
                 var listener = _listener;
                 _listener = null;
                 return listener is null ? null : listener.Stop;
              },
              msg => Disconnected?.Invoke(msg),
              () => StateChanged?.Invoke(),
              kind,
              source,
              abortedRead,
              closing);
   }
}
