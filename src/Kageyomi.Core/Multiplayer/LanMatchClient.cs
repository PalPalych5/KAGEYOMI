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
   public sealed class LanMatchClient : INetworkMatchSession
   {
      private readonly IGameSimulator _simulator;
      private readonly IActionCatalog _catalog;
      private readonly object _sync = new();
      private readonly SemaphoreSlim _sendLock = new(1, 1);
      private readonly List<DecisionLogEntry> _decisionLog = new();
      private readonly List<FrameSnapshot> _recordedSnapshots = new();
      private readonly List<CombatEvent> _recordedEvents = new();

      private TcpClient? _client;
      private NetworkStream? _stream;
      private CancellationTokenSource? _sessionCts;
      private Task? _receiveLoop;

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
         ClientPlayerName = NormalizeName(clientPlayerName, "Игрок 2");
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
      public event Action<NetworkResolvedTurn>? TurnResolved;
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

         lock (_sync)
         {
            ObjectDisposedException.ThrowIf(_disposed, this);
            if (_client is not null)
               throw new InvalidOperationException("Клиент уже подключён.");
            _status = NetworkSessionStatus.Connecting;
            _lastError = null;
         }
         StateChanged?.Invoke();

         var client = new TcpClient { NoDelay = true };
         try
         {
            using var connectCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            connectCts.CancelAfter(connectTimeout ?? NetworkProtocolConstants.DefaultConnectTimeout);

            await client.ConnectAsync(address, port, connectCts.Token).ConfigureAwait(false);
            var stream = client.GetStream();

            lock (_sync)
            {
               _client = client;
               _stream = stream;
               _status = NetworkSessionStatus.Handshaking;
            }
            StateChanged?.Invoke();

            using var hsCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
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

            var initialState = NetworkMapper.ToDomain(accepted.InitialState, _catalog);
            var initialSnapshot = NetworkMapper.ToDomain(accepted.InitialSnapshot, _catalog);

            lock (_sync)
            {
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
               _sessionCts = new CancellationTokenSource();
               _receiveLoop = Task.Run(() => ReceiveLoopAsync(stream, _sessionCts.Token));
            }

            StateChanged?.Invoke();
         }
         catch (OperationCanceledException)
         {
            client.Dispose();
            await TerminateSessionAsync(NetworkSessionStatus.Disconnected, "Подключение отменено или истекло время ожидания.").ConfigureAwait(false);
            throw;
         }
         catch (Exception ex)
         {
            client.Dispose();
            await TerminateSessionAsync(NetworkSessionStatus.Faulted, ex.Message).ConfigureAwait(false);
            throw;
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

      public async Task DisconnectAsync(string? reason = null)
      {
         NetworkStream? stream;
         lock (_sync)
            stream = _stream;

         if (stream is not null)
         {
            try
            {
               using var sendCts = new CancellationTokenSource(TimeSpan.FromSeconds(1));
               await TcpMessageFramer.WriteMessageAsync(
                   stream,
                   new NetworkEnvelope
                   {
                      Type = NetworkMessageType.Disconnect,
                      Disconnect = new DisconnectPayload(reason ?? "Клиент завершил сессию.")
                   },
                   _sendLock,
                   sendCts.Token).ConfigureAwait(false);
            }
            catch
            {
            }
         }

         await TerminateSessionAsync(NetworkSessionStatus.Disconnected, reason ?? "Сессия завершена.").ConfigureAwait(false);
      }

      public async ValueTask DisposeAsync()
      {
         lock (_sync)
         {
            if (_disposed) return;
            _disposed = true;
         }

         await DisconnectAsync("Сессия закрыта.").ConfigureAwait(false);
         _sendLock.Dispose();
      }

      private async Task ReceiveLoopAsync(NetworkStream stream, CancellationToken token)
      {
         try
         {
            while (!token.IsCancellationRequested)
            {
               var envelope = await TcpMessageFramer.ReadMessageAsync(stream, token).ConfigureAwait(false);
               if (envelope is null)
               {
                  await TerminateSessionAsync(NetworkSessionStatus.Disconnected, "Хост отключился.").ConfigureAwait(false);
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
                         envelope.Disconnect?.Reason ?? "Хост закрыл матч.").ConfigureAwait(false);
                     return;
               }
            }
         }
         catch (OperationCanceledException) when (token.IsCancellationRequested)
         {
         }
         catch (Exception ex)
         {
            await TerminateSessionAsync(NetworkSessionStatus.Faulted, $"Сетевая ошибка: {ex.Message}").ConfigureAwait(false);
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

      private void HandleTurnResolved(TurnResolvedPayload payload)
      {
         var resolvedWindow = NetworkMapper.ToDomain(payload.ResolvedWindow, _catalog);
         var appliedChoices = payload.AppliedChoices.Select(NetworkMapper.ToDomain).ToArray();
         var snapshots = payload.FrameSnapshots.Select(s => NetworkMapper.ToDomain(s, _catalog)).ToArray();
         var events = payload.CombatEvents.Select(NetworkMapper.ToDomain).ToArray();
         var resultState = NetworkMapper.ToDomain(payload.ResultState, _catalog);
         var outcome = NetworkMapper.ToDomain(payload.Outcome);

         var resolved = new NetworkResolvedTurn(
             resolvedWindow,
             appliedChoices,
             snapshots,
             events,
             payload.StopReason,
             outcome);

         lock (_sync)
         {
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
         }

         TurnResolved?.Invoke(resolved);
         StateChanged?.Invoke();
      }

      private void HandleRematchStarted(RematchStartedPayload payload)
      {
         var initialState = NetworkMapper.ToDomain(payload.InitialState, _catalog);
         var initialSnapshot = NetworkMapper.ToDomain(payload.InitialSnapshot, _catalog);

         lock (_sync)
         {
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
         }

         MatchReset?.Invoke();
         StateChanged?.Invoke();
      }

      private async Task TerminateSessionAsync(NetworkSessionStatus status, string reason)
      {
         TcpClient? client;
         CancellationTokenSource? cts;
         bool notify;

         lock (_sync)
         {
            notify = _status is not (NetworkSessionStatus.Disconnected or NetworkSessionStatus.Faulted);
            _status = status;
            _lastError = status == NetworkSessionStatus.Faulted ? reason : null;
            _hasSubmittedLocalChoice = false;
            _isOpponentReady = false;

            client = _client;
            _client = null;
            _stream = null;
            cts = _sessionCts;
            _sessionCts = null;
         }

         try { cts?.Cancel(); } catch { }
         try { client?.Dispose(); } catch { }
         cts?.Dispose();

         if (notify)
         {
            Disconnected?.Invoke(reason);
            StateChanged?.Invoke();
         }

         await Task.CompletedTask;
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

      private static string NormalizeName(string? name, string fallback)
      {
         string trimmed = (name ?? string.Empty).Trim();
         return string.IsNullOrEmpty(trimmed) ? fallback : trimmed;
      }
   }
}