using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Kageyomi.App.Localization;
using Kageyomi.Core;

namespace Kageyomi.App.Models;

/// <summary>
/// Гипотеза о действии соперника, переданная в панель прогноза внешним контроллером.
/// Панель не выводит гипотезы из скрытых решений и не проверяет их доступность.
/// </summary>
public sealed record PredictionHypothesis(
    string Name,
    string Description = "",
    DecisionChoice? DecisionChoice = null,
    string? Key = null)
{
    /// <summary>Показывать ли пояснение гипотезы в списке.</summary>
    public bool HasDescription => !string.IsNullOrWhiteSpace(Description);
}

/// <summary>Кто раньше получает следующее решение согласно PredictionResult.FrameAdvantageP1.</summary>
public enum PredictionFrameAdvantageKind
{
    Unknown,
    Equal,
    PlayerEarlier,
    OpponentEarlier
}

/// <summary>Чем заканчивается участок, охваченный прогнозом.</summary>
public enum PredictionEndpointKind
{
    Unknown,
    NextDecisionWindow,
    MatchFinished,
    NotReached
}

public enum PredictionResourceKind
{
    Health,
    Super,
    Burst,
    FreeCancel
}

/// <summary>
/// Изменение одного ресурса игрока. Delta == null означает, что в PredictionResult
/// нет данных об этом игроке; нулевое значение, наоборот, является настоящим нулём.
/// </summary>
public sealed record PredictionResourceChange(
    PlayerId PlayerId,
    PredictionResourceKind Kind,
    string Label,
    int? Delta,
    string ValueText)
{
    public bool HasData => Delta is not null;
    public bool HasChange => Delta is not null and not 0;
    public bool IsPositive => Delta > 0;
    public bool IsNegative => Delta < 0;
    public bool IsZero => Delta == 0;
}

/// <summary>Событие прогноза в готовом для показа виде: сообщение события либо подпись его типа.</summary>
public sealed record PredictionEventDisplay(
    int FrameIndex,
    CombatEventType Type,
    string TypeLabel,
    string Text)
{
    public string FrameText => string.Create(CultureInfo.InvariantCulture, $"Кадр {FrameIndex}");
}

/// <summary>
/// Неизменяемое презентационное состояние панели прогноза.
/// Строится только из готового PredictionResult, базового FrameSnapshot и переданных подписей:
/// не запускает расчёт, не меняет игровое состояние и не додумывает отсутствующие данные.
/// </summary>
public sealed class PredictionPresentation
{
    public const string DefaultPlayerName = BattleText.PlayerOne;
    public const string DefaultOpponentName = BattleText.PlayerTwo;
    public const string UnspecifiedActionName = "Не указано";
    public const string UndefinedText = "Не определено";
    public const string EqualFrameAdvantageText = "Равные возможности: следующее решение открывается одновременно";
    public const string NoEventsText = "Событий нет.";
    public const string NoResourceDataText = "Изменения ресурсов не переданы.";
    public const string TruncationWarningText =
        "Прогноз усечён: лимит кадров достигнут раньше следующего окна решений.";
    public const string EndpointNotReachedText = "Не достигнуто: прогноз усечён";
    public const string MatchFinishedText = "Матч завершён";

    private static readonly IReadOnlyList<PredictionResourceChange> EmptyChanges =
        Array.Empty<PredictionResourceChange>();
    private static readonly IReadOnlyList<PredictionEventDisplay> EmptyEvents =
        Array.Empty<PredictionEventDisplay>();

    private PredictionPresentation()
    {
    }

    /// <summary>Состояние «прогноза нет»: HasForecast == false.</summary>
    public static PredictionPresentation None { get; } = new();

    /// <summary>Есть ли рассчитанный прогноз, который можно показывать.</summary>
    public bool HasForecast { get; private init; }

    /// <summary>Игрок, с позиции которого показан прогноз.</summary>
    public PlayerId ActivePlayerId { get; private init; } = PlayerId.Player1;

    /// <summary>Соперник активного игрока.</summary>
    public PlayerId OpponentPlayerId => ActivePlayerId == PlayerId.Player1
        ? PlayerId.Player2
        : PlayerId.Player1;

    public string PlayerName { get; private init; } = DefaultPlayerName;
    public string OpponentName { get; private init; } = DefaultOpponentName;

    /// <summary>Выбранное действие игрока (подпись передал контроллер).</summary>
    public string PlayerActionName { get; private init; } = UnspecifiedActionName;
    /// <summary>Предполагаемое действие соперника (подпись передал контроллер либо её дала выбранная гипотеза).</summary>
    public string OpponentActionName { get; private init; } = UnspecifiedActionName;

    /// <summary>Число кадров в FrameSnapshots прогноза.</summary>
    public int FrameCount { get; private init; }
    /// <summary>Число кадров с правильным склонением: «6 кадров», «3 кадра», «1 кадр».</summary>
    public string FrameCountText { get; private init; } = string.Empty;

    public int StartTurnIndex { get; private init; }
    public int StartFrameIndex { get; private init; }
    /// <summary>Контекст базового снимка: «От хода 1, кадра 0».</summary>
    public string StartContextText { get; private init; } = string.Empty;

    public IReadOnlyList<PredictionResourceChange> PlayerChanges { get; private init; } = EmptyChanges;
    public IReadOnlyList<PredictionResourceChange> OpponentChanges { get; private init; } = EmptyChanges;
    /// <summary>False, если ResourceDeltas пуст: строки тогда показывают «—», а не выдуманный ноль.</summary>
    public bool HasResourceData { get; private init; }
    public string ResourceDataMissingText => NoResourceDataText;

    /// <summary>
    /// Преимущество активного игрока в кадрах (&gt;0 — раньше получает решение активный игрок,
    /// &lt;0 — соперник). Для Player1 совпадает с PredictionResult.FrameAdvantageP1,
    /// для Player2 знак инвертируется.
    /// </summary>
    public int? FrameAdvantage { get; private init; }

    /// <summary>Сырое значение PredictionResult.FrameAdvantageP1 (&gt;0 — раньше Player1, &lt;0 — раньше Player2).</summary>
    public int? FrameAdvantageP1 { get; private init; }
    /// <summary>Модуль преимущества в кадрах; null, если преимущество не определено.</summary>
    public int? FrameAdvantageFrames { get; private init; }
    public PredictionFrameAdvantageKind FrameAdvantageKind { get; private init; } = PredictionFrameAdvantageKind.Unknown;
    public string FrameAdvantageText { get; private init; } = UndefinedText;
    public bool IsFrameAdvantageKnown => FrameAdvantageKind != PredictionFrameAdvantageKind.Unknown;
    public bool IsFrameAdvantageEqual => FrameAdvantageKind == PredictionFrameAdvantageKind.Equal;
    public bool IsPlayerEarlier => FrameAdvantageKind == PredictionFrameAdvantageKind.PlayerEarlier;
    public bool IsOpponentEarlier => FrameAdvantageKind == PredictionFrameAdvantageKind.OpponentEarlier;

    // Цветовые акценты привязаны к фактическому бойцу, а не к позиции в панели.
    public bool IsPlayerOnePerspective => ActivePlayerId == PlayerId.Player1;
    public bool IsPlayerOneEarlier => FrameAdvantageP1 is > 0;
    public bool IsPlayerTwoEarlier => FrameAdvantageP1 is < 0;

    public IReadOnlyList<PredictionEventDisplay> Events { get; private init; } = EmptyEvents;
    public bool HasEvents => Events.Count > 0;
    public string EventsEmptyText => NoEventsText;

    public bool IsTruncated { get; private init; }
    /// <summary>Предупреждение об усечении или null, если прогноз не усечён.</summary>
    public string? TruncationWarning { get; private init; }

    public PredictionEndpointKind EndpointKind { get; private init; } = PredictionEndpointKind.Unknown;
    /// <summary>Подпись строки «куда ведёт прогноз»: «Следующее окно решений» или «Завершение матча».</summary>
    public string EndpointLabel { get; private init; } = "Следующее окно решений";
    public string EndpointText { get; private init; } = UndefinedText;
    public bool IsMatchFinished => EndpointKind == PredictionEndpointKind.MatchFinished;
    public bool IsEndpointKnown =>
        EndpointKind is PredictionEndpointKind.NextDecisionWindow or PredictionEndpointKind.MatchFinished;

    /// <summary>
    /// Строит состояние панели из уже готового прогноза. Отсутствующие подписи заменяются
    /// нейтральными значениями по умолчанию, отсутствующие данные не восполняются.
    /// </summary>
    /// <param name="result">Готовый результат расчёта; панель его не пересчитывает.</param>
    /// <param name="baseSnapshot">Снимок, от которого рассчитан прогноз (даёт ход и кадр старта).</param>
    /// <param name="activePlayerId">Игрок, с позиции которого отображается прогноз.</param>
    /// <param name="playerActionName">Подпись выбранного действия активного игрока.</param>
    /// <param name="opponentActionName">Подпись предполагаемого действия соперника.</param>
    /// <param name="playerName">Имя активного игрока; по умолчанию «Игрок 1» или «Игрок 2» по идентификатору.</param>
    /// <param name="opponentName">Имя соперника; по умолчанию имя второго участника относительно активного игрока.</param>
    public static PredictionPresentation Create(
        PredictionResult result,
        FrameSnapshot baseSnapshot,
        PlayerId activePlayerId,
        string? playerActionName = null,
        string? opponentActionName = null,
        string? playerName = null,
        string? opponentName = null)
    {
        ArgumentNullException.ThrowIfNull(result);
        ArgumentNullException.ThrowIfNull(baseSnapshot);
        ValidatePlayerId(activePlayerId, nameof(activePlayerId));

        PlayerId opponentPlayerId = activePlayerId == PlayerId.Player1
            ? PlayerId.Player2
            : PlayerId.Player1;

        var resolvedPlayerName = NormalizeName(playerName, DefaultNameFor(activePlayerId));
        var resolvedOpponentName = NormalizeName(opponentName, DefaultNameFor(opponentPlayerId));

        var playerChanges = BuildResourceChanges(result.ResourceDeltas, activePlayerId);
        var opponentChanges = BuildResourceChanges(result.ResourceDeltas, opponentPlayerId);
        var events = BuildEvents(result.CombatEvents);
        var frameCount = result.FrameSnapshots.Count;
        int? frameAdvantage = ToActivePlayerPerspective(result.FrameAdvantageP1, activePlayerId);
        var advantage = DescribeFrameAdvantage(frameAdvantage, resolvedOpponentName);
        var endpoint = DescribeEndpoint(result, activePlayerId, resolvedPlayerName, resolvedOpponentName);

        return new PredictionPresentation
        {
            HasForecast = true,
            ActivePlayerId = activePlayerId,
            PlayerName = resolvedPlayerName,
            OpponentName = resolvedOpponentName,
            PlayerActionName = NormalizeAction(playerActionName),
            OpponentActionName = NormalizeAction(opponentActionName),
            FrameCount = frameCount,
            FrameCountText = FormatFrames(frameCount),
            StartTurnIndex = baseSnapshot.TurnIndex,
            StartFrameIndex = baseSnapshot.FrameIndex,
            StartContextText = string.Create(
                CultureInfo.InvariantCulture,
                $"От хода {baseSnapshot.TurnIndex}, кадра {baseSnapshot.FrameIndex}"),
            PlayerChanges = playerChanges,
            OpponentChanges = opponentChanges,
            HasResourceData = result.ResourceDeltas.Count > 0,
            FrameAdvantage = frameAdvantage,
            FrameAdvantageP1 = result.FrameAdvantageP1,
            FrameAdvantageFrames = advantage.Frames,
            FrameAdvantageKind = advantage.Kind,
            FrameAdvantageText = advantage.Text,
            Events = events,
            IsTruncated = result.Truncated,
            TruncationWarning = result.Truncated ? TruncationWarningText : null,
            EndpointKind = endpoint.Kind,
            EndpointLabel = endpoint.Label,
            EndpointText = endpoint.Text
        };
    }

    private static int? ToActivePlayerPerspective(int? frameAdvantageP1, PlayerId activePlayerId)
    {
        if (frameAdvantageP1 is not { } value)
            return null;

        return activePlayerId == PlayerId.Player1 ? value : -value;
    }

    private static (
        PredictionFrameAdvantageKind Kind,
        int? Frames,
        string Text) DescribeFrameAdvantage(int? frameAdvantage, string opponentName)
    {
        if (frameAdvantage is not { } value)
            return (PredictionFrameAdvantageKind.Unknown, null, UndefinedText);

        if (value == 0)
            return (PredictionFrameAdvantageKind.Equal, 0, EqualFrameAdvantageText);

        if (value > 0)
        {
            return (PredictionFrameAdvantageKind.PlayerEarlier, value,
                $"Вы получаете решение раньше на {FormatFrames(value)}");
        }

        return (PredictionFrameAdvantageKind.OpponentEarlier, -value,
            $"{opponentName} получает решение раньше на {FormatFrames(-value)}");
    }

    private static (PredictionEndpointKind Kind, string Label, string Text) DescribeEndpoint(
        PredictionResult result,
        PlayerId activePlayerId,
        string playerName,
        string opponentName)
    {
        if (result.EndpointDecisionWindow is { } window)
        {
            return (PredictionEndpointKind.NextDecisionWindow,
                "Следующее окно решений",
                string.Create(CultureInfo.InvariantCulture, $"Ход {window.TurnIndex} · кадр {window.FrameIndex}"));
        }

        FrameSnapshot? lastSnapshot = result.FrameSnapshots.Count > 0 ? result.FrameSnapshots[^1] : null;
        MatchOutcome? outcome = result.FinalState?.Outcome;
        if (outcome is null || outcome.Type == MatchOutcomeType.None)
            outcome = lastSnapshot?.Outcome;

        bool isFinished = result.FinalState?.MatchStatus == MatchStatus.Finished
            || lastSnapshot?.MatchStatus == MatchStatus.Finished
            || outcome is not null && outcome.Type != MatchOutcomeType.None;

        if (isFinished)
        {
            return (PredictionEndpointKind.MatchFinished, "Завершение матча",
                DescribeOutcome(outcome, activePlayerId, playerName, opponentName));
        }

        if (result.Truncated)
            return (PredictionEndpointKind.NotReached, "Следующее окно решений", EndpointNotReachedText);

        return (PredictionEndpointKind.Unknown, "Следующее окно решений", UndefinedText);
    }

    private static string DescribeOutcome(
        MatchOutcome? outcome,
        PlayerId activePlayerId,
        string playerName,
        string opponentName)
    {
        if (outcome is null || outcome.Type == MatchOutcomeType.None)
            return MatchFinishedText;

        if (outcome.Type == MatchOutcomeType.Draw)
            return "Ничья";

        PlayerId opponentPlayerId = activePlayerId == PlayerId.Player1
            ? PlayerId.Player2
            : PlayerId.Player1;
        string? winner = outcome.Winner == activePlayerId
            ? playerName
            : outcome.Winner == opponentPlayerId
                ? opponentName
                : null;

        if (winner is null)
            return MatchFinishedText;

        return outcome.Type switch
        {
            MatchOutcomeType.Knockout => $"Победа {winner} нокаутом",
            MatchOutcomeType.TimeoutWin => $"Победа {winner} по очкам здоровья",
            _ => $"Победа {winner}"
        };
    }

    private static IReadOnlyList<PredictionResourceChange> BuildResourceChanges(
        IReadOnlyList<ResourceDelta> resourceDeltas,
        PlayerId playerId)
    {
        var delta = resourceDeltas.FirstOrDefault(entry => entry is not null && entry.PlayerId == playerId);

        return
        [
            CreateChange(playerId, PredictionResourceKind.Health, "Здоровье", delta?.HealthDelta),
            CreateChange(playerId, PredictionResourceKind.Super, "Супер", delta?.SuperDelta),
            CreateChange(playerId, PredictionResourceKind.Burst, "Всплеск", delta?.BurstDelta),
            CreateChange(playerId, PredictionResourceKind.FreeCancel, "Отмена", delta?.FreeCancelChargesDelta)
        ];
    }

    private static PredictionResourceChange CreateChange(
        PlayerId playerId,
        PredictionResourceKind kind,
        string label,
        int? delta)
    {
        return new PredictionResourceChange(
            playerId,
            kind,
            label,
            delta,
            delta is { } value ? FormatSigned(value) : "—");
    }

    private static IReadOnlyList<PredictionEventDisplay> BuildEvents(IReadOnlyList<CombatEvent> combatEvents)
    {
        if (combatEvents.Count == 0)
            return EmptyEvents;

        var events = new List<PredictionEventDisplay>(combatEvents.Count);
        foreach (var combatEvent in combatEvents)
        {
            if (combatEvent is null)
                continue;

            string typeLabel = DescribeEventType(combatEvent.Type);
            string? message = string.IsNullOrWhiteSpace(combatEvent.Message) ? null : combatEvent.Message.Trim();
            events.Add(new PredictionEventDisplay(
                combatEvent.FrameIndex,
                combatEvent.Type,
                typeLabel,
                message ?? typeLabel));
        }

        return events.Count == 0 ? EmptyEvents : events;
    }

    private static string DescribeEventType(CombatEventType type) => type switch
    {
        CombatEventType.Hit => "Попадание",
        CombatEventType.Block => "Блок",
        CombatEventType.Parry => "Парирование",
        CombatEventType.Clash => "Столкновение атак",
        CombatEventType.Trade => "Размен",
        CombatEventType.Burst => "Всплеск",
        CombatEventType.FreeCancel => "Отмена приёма",
        CombatEventType.HitCancel => "Продолжение серии",
        CombatEventType.Knockdown => "Сбивание с ног",
        CombatEventType.Knockout => "Нокаут",
        CombatEventType.Timeout => "Время матча истекло",
        CombatEventType.Draw => "Ничья",
        CombatEventType.ProjectileSpawned => "Появление снаряда",
        CombatEventType.ProjectileExpired => "Исчезновение снаряда",
        _ => type.ToString()
    };

    private static string FormatSigned(int value)
    {
        if (value > 0)
            return "+" + value.ToString(CultureInfo.InvariantCulture);

        if (value < 0)
            return "−" + (-(long)value).ToString(CultureInfo.InvariantCulture);

        return "0";
    }

    private static string FormatFrames(long count)
    {
        string word = (count % 100) switch
        {
            >= 11 and <= 14 => "кадров",
            _ => (count % 10) switch
            {
                1 => "кадр",
                2 or 3 or 4 => "кадра",
                _ => "кадров"
            }
        };

        return string.Create(CultureInfo.InvariantCulture, $"{count} {word}");
    }

    private static string DefaultNameFor(PlayerId playerId) => playerId switch
    {
        PlayerId.Player1 => DefaultPlayerName,
        PlayerId.Player2 => DefaultOpponentName,
        _ => throw new ArgumentOutOfRangeException(nameof(playerId), playerId, "Неизвестный идентификатор игрока.")
    };

    private static void ValidatePlayerId(PlayerId playerId, string parameterName)
    {
        if (playerId is not (PlayerId.Player1 or PlayerId.Player2))
            throw new ArgumentOutOfRangeException(parameterName, playerId, "Неизвестный идентификатор игрока.");
    }

    private static string NormalizeName(string? value, string fallback) =>
        string.IsNullOrWhiteSpace(value) ? fallback : value.Trim();

    private static string NormalizeAction(string? value) =>
        string.IsNullOrWhiteSpace(value) ? UnspecifiedActionName : value.Trim();
}
