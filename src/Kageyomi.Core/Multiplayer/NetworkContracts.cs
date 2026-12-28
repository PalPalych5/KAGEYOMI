using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;

namespace Kageyomi.Core.Multiplayer
{
   public static class NetworkProtocolConstants
   {
      public const int ProtocolVersion = 1;
      public const string RulesetVersion = "0.1.0";
      public const int DefaultPort = 7777;
      public const int MaxFrameSizeBytes = 8 * 1024 * 1024;
      public static readonly TimeSpan DefaultHandshakeTimeout = TimeSpan.FromSeconds(10);
      public static readonly TimeSpan DefaultConnectTimeout = TimeSpan.FromSeconds(10);
   }

   public enum NetworkSessionRole
   {
      Host,
      Client
   }

   public enum NetworkSessionStatus
   {
      Idle,
      Listening,
      Connecting,
      Handshaking,
      InMatch,
      Finished,
      Disconnected,
      Faulted
   }

   /// <summary>Типизированная причина завершения сетевой сессии (без изменения формата ProtocolVersion = 1).</summary>
   public enum DisconnectKind
   {
      None,
      PeerLeft,
      CancelledBeforeStart,
      TransportError,
      ProtocolError,
      SessionClosed
   }

   /// <summary>
   /// Авторитетный результат разрешения одного хода матча (локального или сетевого).
   /// Не содержит скрытых данных до завершения окна.
   /// </summary>
   public sealed record ResolvedTurn(
       DecisionWindow ResolvedWindow,
       IReadOnlyList<PlayerChoice> AppliedChoices,
       IReadOnlyList<FrameSnapshot> FrameSnapshots,
       IReadOnlyList<CombatEvent> CombatEvents,
       SimulationStopReason StopReason,
       MatchOutcome Outcome)
   {
      public FrameSnapshot FinalSnapshot =>
          FrameSnapshots.Count > 0
              ? FrameSnapshots[^1]
              : throw new InvalidDataException("ResolvedTurn contains no FrameSnapshots.");
      public DecisionWindow? NextDecisionWindow => FinalSnapshot.ActiveDecisionWindow;
   }

   /// <summary>
   /// Программный контракт сетевой игровой сессии для подключения UI.
   /// Все операции потокобезопасны; события могут приходить с фонового потока чтения.
   /// </summary>
   public interface INetworkMatchSession : IAsyncDisposable
   {
      NetworkSessionRole Role { get; }
      PlayerId LocalPlayerId { get; }
      string HostPlayerName { get; }
      string ClientPlayerName { get; }
      NetworkSessionStatus Status { get; }

      FrameSnapshot? CurrentSnapshot { get; }
      DecisionWindow? CurrentWindow { get; }

      bool IsFinished { get; }
      bool IsAwaitingLocalChoice { get; }
      bool HasSubmittedLocalChoice { get; }
      bool IsOpponentReady { get; }
      bool LocalRematchRequested { get; }
      bool OpponentRematchRequested { get; }
      string? LastError { get; }
      DisconnectKind DisconnectKind { get; }

      /// <summary>
      /// Возвращает изолированную копию публичного GameState (без скрытых команд соперника)
      /// для локального прогнозирования через IGameSimulator.Predict.
      /// </summary>
      GameState? GetPublicStateCopy();

      /// <summary>
      /// Возвращает копию истории матча для повтора и проверки синхронизации.
      /// </summary>
      MatchRecord? GetMatchRecordCopy();

      Task<ValidationResult> SubmitLocalChoiceAsync(
          int turnIndex,
          int frameIndex,
          DecisionChoice choice,
          CancellationToken cancellationToken = default);

      Task RequestRematchAsync(CancellationToken cancellationToken = default);
      Task DeclineRematchAsync(CancellationToken cancellationToken = default);
      Task DisconnectAsync(string? reason = null);

      event Action? StateChanged;
      event Action<ResolvedTurn>? TurnResolved;
      event Action<string>? ChoiceRejected;
      event Action? MatchReset;
      event Action<string>? Disconnected;
   }
}