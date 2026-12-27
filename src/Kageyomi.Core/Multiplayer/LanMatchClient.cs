using System;
using System.IO;
using System.Linq;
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
      private readonly LanSessionCore _core;

      private bool _hasSubmittedLocalChoice;
      private bool _isOpponentReady;
      private string _hostPlayerName = string.Empty;

      public LanMatchClient(
          string clientPlayerName,
          IGameSimulator? simulator = null,
          IActionCatalog? catalog = null)
      {
         ClientPlayerName = LanSessionCore.NormalizeName(clientPlayerName, "Игрок 2");
         var resolvedCatalog = catalog ?? new DefaultActionCatalog();
         _simulator = simulator ?? new SimulationEngine(resolvedCatalog);
         _core = new LanSessionCore(resolvedCatalog);
      }

      internal TcpClient? TransportClient => _core.Client;

      public NetworkSessionRole Role => NetworkSessionRole.Client;
      public PlayerId LocalPlayerId => PlayerId.Player2;
      public string ClientPlayerName { get; }

      public string HostPlayerName { get { lock (_core.Sync) return _hostPlayerName; } }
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
                      _core.CurrentSnapshot?.ActiveDecisionWindow?.RequiresPlayer(LocalPlayerId) == true &&
                      !_hasSubmittedLocalChoice;
            }
         }
      }

      public bool HasSubmittedLocalChoice { get { lock (_core.Sync) return _hasSubmittedLocalChoice; } }
      public bool IsOpponentReady { get { lock (_core.Sync) return _isOpponentReady; } }
      public bool LocalRematchRequested { get { lock (_core.Sync) return _core.LocalRematchRequested; } }
      public bool OpponentRematchRequested { get { lock (_core.Sync) return _core.OpponentRematchRequested; } }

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

         lock (_core.Sync)
         {
            if (_core.Disposed)
            {
               client.Dispose();
               sessionCts.Dispose();
               throw new ObjectDisposedException(nameof(LanMatchClient));
            }

            if (_core.Status != NetworkSessionStatus.Idle)
            {
               client.Dispose();
               sessionCts.Dispose();
               throw new InvalidOperationException("Подключение уже выполняется или сессия уже использована.");
            }

            _core.Status = NetworkSessionStatus.Connecting;
            _core.LastError = null;
            _core.DisconnectKind = DisconnectKind.None;
            _core.Client = client;
            _core.SessionCts = sessionCts;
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

            lock (_core.Sync)
            {
               if (_core.Disposed || _core.Status != NetworkSessionStatus.Connecting || !ReferenceEquals(_core.SessionCts, sessionCts))
                  throw new OperationCanceledException("Подключение было отменено.");

               _core.Stream = stream;
               _core.Status = NetworkSessionStatus.Handshaking;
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

            await _core.SendAsync(stream, hello, hsCts.Token).ConfigureAwait(false);

            var response = await _core.ReadAsync(stream, hsCts.Token).ConfigureAwait(false);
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

            lock (_core.Sync)
            {
               if (_core.Disposed || _core.Status != NetworkSessionStatus.Handshaking || !ReferenceEquals(_core.SessionCts, sessionCts))
                  throw new OperationCanceledException("Подключение было отменено во время рукопожатия.");

               _hostPlayerName = accepted.HostPlayerName;
               _hasSubmittedLocalChoice = false;
               _isOpponentReady = false;
               _core.InitializeMatchStateLocked(initialState, initialSnapshot);

               _core.ReceiveLoop = Task.Run(() => _core.RunReceiveLoopAsync(
                   stream,
                   sessionCts,
                   "Хост отключился.",
                   "Хост закрыл матч.",
                   HandleMessageAsync,
                   () => StateChanged?.Invoke(),
                   (st, rsn, kind, src, aborted) => TerminateSessionAsync(st, rsn, kind, src, aborted)));
               receiveLoopStarted = true;
            }

            StateChanged?.Invoke();
         }
         catch (OperationCanceledException)
         {
            await TerminateSessionAsync(NetworkSessionStatus.Disconnected, "Подключение отменено или истекло время ожидания.", DisconnectKind.CancelledBeforeStart).ConfigureAwait(false);
            throw;
         }
         catch (Exception ex) when (ex is ObjectDisposedException or IOException &&
             (cancellationToken.IsCancellationRequested || sessionCts.IsCancellationRequested))
         {
            await TerminateSessionAsync(NetworkSessionStatus.Disconnected, "Подключение отменено или истекло время ожидания.", DisconnectKind.CancelledBeforeStart).ConfigureAwait(false);
            var token = cancellationToken.IsCancellationRequested ? cancellationToken : sessionCts.Token;
            throw new OperationCanceledException("Подключение отменено или истекло время ожидания.", ex, token);
         }
         catch (Exception ex)
         {
            await TerminateSessionAsync(NetworkSessionStatus.Faulted, ex.Message, DisconnectKind.TransportError).ConfigureAwait(false);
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

      public GameState? GetPublicStateCopy() => _core.GetPublicStateCopy();
      public MatchRecord? GetMatchRecordCopy() => _core.GetMatchRecordCopy();

      public async Task<ValidationResult> SubmitLocalChoiceAsync(
          int turnIndex,
          int frameIndex,
          DecisionChoice choice,
          CancellationToken cancellationToken = default)
      {
         ArgumentNullException.ThrowIfNull(choice);

         NetworkStream? stream;
         lock (_core.Sync)
         {
            if (_core.Status != NetworkSessionStatus.InMatch || _core.State is null || _core.CurrentSnapshot?.ActiveDecisionWindow is not { } window)
               return ValidationResult.Fail(UnavailableReason.NotInDecisionWindow, "Матч не активен.");

            if (window.TurnIndex != turnIndex || window.FrameIndex != frameIndex)
               return ValidationResult.Fail(UnavailableReason.NotInDecisionWindow, "Окно решений устарело.");

            if (!window.RequiresPlayer(LocalPlayerId) || _hasSubmittedLocalChoice)
               return ValidationResult.Fail(UnavailableReason.NotInDecisionWindow, "Выбор клиента сейчас не требуется.");

            var validation = _simulator.ValidateChoice(_core.State, LocalPlayerId, choice);
            if (!validation.IsValid)
               return validation;

            _hasSubmittedLocalChoice = true;
            stream = _core.Stream;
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
            await _core.SendAsync(stream, msg, cancellationToken).ConfigureAwait(false);
            StateChanged?.Invoke();
            return ValidationResult.Ok();
         }
         catch (Exception ex)
         {
            await TerminateSessionAsync(NetworkSessionStatus.Faulted, $"Ошибка отправки команды: {ex.Message}", DisconnectKind.TransportError).ConfigureAwait(false);
            return ValidationResult.Fail(UnavailableReason.InvalidParameters, ex.Message);
         }
      }

      public async Task RequestRematchAsync(CancellationToken cancellationToken = default)
      {
         NetworkStream? stream;
         lock (_core.Sync)
         {
            if (_core.Status != NetworkSessionStatus.Finished || _core.Stream is null)
               return;

            _core.LocalRematchRequested = true;
            stream = _core.Stream;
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
          DisconnectAsync(reason, (stream, r) => _core.SendDisconnectAsync(stream, r, "Клиент завершил сессию."));

      internal Task DisconnectAsync(string? reason, Func<NetworkStream, string?, Task> send) =>
          _core.DisconnectAsync(
              reason,
              send,
              cancelDuringHandshake: true,
              (st, rsn, kind, closing) => TerminateSessionAsync(st, rsn, kind, closing: closing));

      public ValueTask DisposeAsync()
      {
         GC.SuppressFinalize(this);
         return _core.DisposeAsync(reason => DisconnectAsync(reason));
      }

      private Task HandleMessageAsync(NetworkStream stream, NetworkEnvelope envelope, CancellationToken token)
      {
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
               lock (_core.Sync)
                  _core.OpponentRematchRequested = true;
               StateChanged?.Invoke();
               break;

            case NetworkMessageType.RematchStarted when envelope.RematchStarted is not null:
               HandleRematchStarted(envelope.RematchStarted);
               break;
         }

         return Task.CompletedTask;
      }

      private void HandleOpponentReady(OpponentReadyPayload payload)
      {
         lock (_core.Sync)
         {
            if (_core.CurrentSnapshot?.ActiveDecisionWindow is not { } window ||
                window.TurnIndex != payload.TurnIndex ||
                window.FrameIndex != payload.FrameIndex)
               return;

            _isOpponentReady = true;
         }

         StateChanged?.Invoke();
      }

      private void HandleChoiceRejected(ChoiceRejectedPayload payload)
      {
         lock (_core.Sync)
         {
            if (_core.CurrentSnapshot?.ActiveDecisionWindow is { } window &&
                window.TurnIndex == payload.TurnIndex &&
                window.FrameIndex == payload.FrameIndex)
               _hasSubmittedLocalChoice = false;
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
         lock (_core.Sync)
         {
            if (_core.Disposed || _core.Status is NetworkSessionStatus.Disconnected or NetworkSessionStatus.Faulted)
               return;

            _hasSubmittedLocalChoice = false;
            _isOpponentReady = false;
            _core.RecordResolvedTurnLocked(resolved, resultState);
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
         lock (_core.Sync)
         {
            if (_core.Disposed || _core.Status is NetworkSessionStatus.Disconnected or NetworkSessionStatus.Faulted)
               return;

            _hasSubmittedLocalChoice = false;
            _isOpponentReady = false;
            _core.InitializeMatchStateLocked(initialState, initialSnapshot);
            shouldNotify = true;
         }

         if (shouldNotify)
         {
            MatchReset?.Invoke();
            StateChanged?.Invoke();
         }
      }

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
                 _hasSubmittedLocalChoice = false;
                 _isOpponentReady = false;
              },
              detachExtraLocked: null,
              msg => Disconnected?.Invoke(msg),
              () => StateChanged?.Invoke(),
              kind,
              source,
              abortedRead,
              closing);

      private static bool TryParseAddress(string input, out IPAddress address)
      {
         var trimmed = (input ?? string.Empty).Trim();
         if (string.Equals(trimmed, "localhost", StringComparison.OrdinalIgnoreCase))
         {
            address = IPAddress.Loopback;
            return true;
         }

         return IPAddress.TryParse(trimmed, out address!);
      }
   }
}
