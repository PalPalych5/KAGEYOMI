using System;
using System.Collections.Generic;
using System.Globalization;
using Kageyomi.App.Localization;
using Kageyomi.Core;

namespace Kageyomi.App.Models;

/// <summary>Итог матча для одного из участников.</summary>
public enum MatchResultOutcome
{
    PlayerOneWin,
    PlayerTwoWin,
    Draw
}

/// <summary>Причина, по которой матч был завершён.</summary>
public enum MatchResultReason
{
    Knockout,
    Timeout,
    Draw,
    DoubleKnockout
}

/// <summary>Строка статистики матча для экрана результатов.</summary>
public sealed record ResultStat(string Label, string Value)
{
    /// <summary>Подпись прописными для типографической строки показателя: «ХОДОВ», «КАДРОВ», «ДЛИТЕЛЬНОСТЬ».</summary>
    public string Caption => Label.ToUpperInvariant();

    /// <summary>Подпись и значение одной строкой, например «Ходов: 12».</summary>
    public string Text => $"{Label}: {Value}";
}

/// <summary>
/// Чистый итог матча, вычисленный из финального <see cref="FrameSnapshot"/>.
/// Модель не обращается к UI и симуляции и не добавляет показателей, которых нет в снимке:
/// доступны только исход, причина, финальное здоровье, вычисленный по нему урон,
/// номер хода, число кадров и длительность в секундах.
/// </summary>
public sealed record MatchResultSummary
{
    public const string LocalMatchEyebrow = "Локальный матч";
    public const string LanMatchEyebrow = "Сетевой матч";
    public const string TrainingEyebrow = "Тренировка";
    public const string VictoryTitle = "Победа";
    public const string DrawTitle = "Ничья";
    public const string DrawOutcomeLine = "Силы равны";
    public const string KnockoutReasonText = "Нокаут";
    public const string TimeoutReasonText = "Время вышло";
    public const string DrawReasonText = "Ничья по времени";
    public const string DoubleKnockoutReasonText = "Двойной нокаут";
    public const string TurnsCaption = "Ходов";
    public const string FramesCaption = "Кадров";
    public const string DurationCaption = "Длительность";

    /// <summary>Кто победил: игрок 1, игрок 2 или ничья.</summary>
    public MatchResultOutcome Outcome { get; init; }

    /// <summary>Причина завершения: нокаут, победа по времени, ничья по времени или двойной нокаут.</summary>
    public MatchResultReason Reason { get; init; }

    /// <summary>Матч был запущен в сетевом режиме (LAN).</summary>
    public bool IsNetworked { get; init; }

    /// <summary>Матч был запущен в режиме свободной тренировки.</summary>
    public bool IsTraining { get; init; }

    /// <summary>Надпись-контекст над исходом: «Локальный матч» или «Тренировка».</summary>
    public string Eyebrow { get; init; } = LocalMatchEyebrow;

    /// <summary>Крупный заголовок исхода: «Победа» или «Ничья».</summary>
    public string OutcomeTitle { get; init; } = VictoryTitle;

    /// <summary>Пояснение под заголовком: «Победитель — имя» или «Силы равны».</summary>
    public string OutcomeLine { get; init; } = string.Empty;

    /// <summary>
    /// Строка непосредственно под заголовком исхода: имя победителя без служебной метки.
    /// При ничьей пуста — заголовка «Ничья» и причины завершения достаточно; полное имя
    /// победителя сохраняется в модели без обрезки.
    /// </summary>
    public string OutcomeHeadline => Outcome switch
    {
        MatchResultOutcome.PlayerOneWin => PlayerOneName,
        MatchResultOutcome.PlayerTwoWin => PlayerTwoName,
        _ => string.Empty
    };

    /// <summary>Причина завершения матча текстом: «Нокаут», «Время вышло», «Ничья по времени» или «Двойной нокаут».</summary>
    public string ReasonText { get; init; } = string.Empty;

    public string PlayerOneName { get; init; } = BattleText.PlayerOne;

    public string PlayerTwoName { get; init; } = BattleText.PlayerTwo;

    /// <summary>Финальное здоровье первого бойца (как в снимке).</summary>
    public int PlayerOneHealth { get; init; }

    /// <summary>Финальное здоровье второго бойца (как в снимке).</summary>
    public int PlayerTwoHealth { get; init; }

    public int PlayerOneMaxHealth { get; init; }

    public int PlayerTwoMaxHealth { get; init; }

    /// <summary>Число сыгранных кадров (значение <see cref="FrameSnapshot.FrameIndex"/>).</summary>
    public int Frames { get; init; }

    /// <summary>Номер последнего хода (значение <see cref="FrameSnapshot.TurnIndex"/>).</summary>
    public int Turns { get; init; }

    public bool PlayerOneWon => Outcome == MatchResultOutcome.PlayerOneWin;

    public bool PlayerTwoWon => Outcome == MatchResultOutcome.PlayerTwoWin;

    public bool IsDraw => Outcome == MatchResultOutcome.Draw;

    /// <summary>Победитель в терминах Core либо <c>null</c> при ничьей.</summary>
    public PlayerId? Winner => PlayerOneWon
        ? PlayerId.Player1
        : PlayerTwoWon
            ? PlayerId.Player2
            : null;

    /// <summary>Имя победителя либо <c>null</c> при ничьей.</summary>
    public string? WinnerName => PlayerOneWon
        ? PlayerOneName
        : PlayerTwoWon
            ? PlayerTwoName
            : null;

    /// <summary>Урон первого бойца: maxHealth − health, но не меньше нуля.</summary>
    public int PlayerOneDamage => Math.Max(0, PlayerOneMaxHealth - PlayerOneHealth);

    /// <summary>Урон второго бойца: maxHealth − health, но не меньше нуля.</summary>
    public int PlayerTwoDamage => Math.Max(0, PlayerTwoMaxHealth - PlayerTwoHealth);

    /// <summary>Длительность матча в секундах: число кадров / 60.</summary>
    public double DurationSeconds => Frames / (double)SimulationConstants.FramesPerSecond;

    /// <summary>Доля оставшегося здоровья первого бойца от 0 до 1 (для шкалы).</summary>
    public double PlayerOneHealthFraction => ComputeHealthFraction(PlayerOneHealth, PlayerOneMaxHealth);

    /// <summary>Доля оставшегося здоровья второго бойца от 0 до 1 (для шкалы).</summary>
    public double PlayerTwoHealthFraction => ComputeHealthFraction(PlayerTwoHealth, PlayerTwoMaxHealth);

    /// <summary>Здоровье первого бойца для показа: например «72 / 100».</summary>
    public string PlayerOneHealthText => $"{PlayerOneHealth} / {PlayerOneMaxHealth}";

    /// <summary>Здоровье второго бойца для показа: например «72 / 100».</summary>
    public string PlayerTwoHealthText => $"{PlayerTwoHealth} / {PlayerTwoMaxHealth}";

    public string PlayerOneDamageText => PlayerOneDamage.ToString(CultureInfo.InvariantCulture);

    public string PlayerTwoDamageText => PlayerTwoDamage.ToString(CultureInfo.InvariantCulture);

    public string TurnsValue => Turns.ToString(CultureInfo.InvariantCulture);

    public string FramesValue => Frames.ToString(CultureInfo.InvariantCulture);

    /// <summary>Длительность в секундах с русским десятичным разделителем: «20,6 с», «6 с».</summary>
    public string TimeValue => FormatDuration(Frames);

    /// <summary>Готовая строка статистики: «Ходов: 12».</summary>
    public string TurnsLabel => $"{TurnsCaption}: {TurnsValue}";

    /// <summary>Готовая строка статистики: «Кадров: 720».</summary>
    public string FramesLabel => $"{FramesCaption}: {FramesValue}";

    /// <summary>Готовая строка статистики: «Длительность: 12 с» или «Длительность: 12,5 с».</summary>
    public string TimeLabel => $"{DurationCaption}: {TimeValue}";

    /// <summary>
    /// Три достоверных показателя из снимка: ходы, кадры и длительность.
    /// Список создаётся по запросу, чтобы запись оставалась неизменяемой.
    /// </summary>
    public IReadOnlyList<ResultStat> ResultStats => new ResultStat[]
    {
        new(TurnsCaption, TurnsValue),
        new(FramesCaption, FramesValue),
        new(DurationCaption, TimeValue)
    };

    /// <summary>
    /// Строит итог по финальному снимку матча. Исход и причина берутся из
    /// <see cref="FrameSnapshot.Outcome"/> и <see cref="MatchOutcome.Reason"/>: при
    /// <see cref="MatchOutcomeType.None"/>, отсутствии причины, несогласованном сочетании
    /// исхода и <see cref="MatchEndReason"/> или победе без указания победителя выбрасывается
    /// <see cref="ArgumentException"/>, чтобы экран не показывал недостоверный результат.
    /// Пустые имена заменяются на «Игрок 1» / «Игрок 2», ведущие и хвостовые пробелы обрезаются.
    /// </summary>
    public static MatchResultSummary FromSnapshot(
        FrameSnapshot finalSnapshot,
        string? playerOneName,
        string? playerTwoName,
        bool isTraining = false,
        bool isNetworked = false)
    {
        ArgumentNullException.ThrowIfNull(finalSnapshot);

        var outcome = finalSnapshot.Outcome ?? MatchOutcome.None;
        if (outcome.Type == MatchOutcomeType.None)
            throw new ArgumentException("Финальный снимок не содержит исхода матча.", nameof(finalSnapshot));

        bool isWin = outcome.Type is MatchOutcomeType.Knockout or MatchOutcomeType.TimeoutWin;
        if (isWin && outcome.Winner is not (PlayerId.Player1 or PlayerId.Player2))
            throw new ArgumentException("Исход матча не содержит победителя.", nameof(finalSnapshot));

        string playerOne = NormalizeName(playerOneName, BattleText.PlayerOne);
        string playerTwo = NormalizeName(playerTwoName, BattleText.PlayerTwo);

        MatchResultOutcome resultOutcome;
        MatchResultReason reason;
        string outcomeTitle;
        string outcomeLine;
        string reasonText;

        switch (outcome.Type, outcome.Reason)
        {
            case (MatchOutcomeType.Knockout, MatchEndReason.Knockout):
            case (MatchOutcomeType.TimeoutWin, MatchEndReason.TimeExpired):
                bool knockout = outcome.Reason == MatchEndReason.Knockout;
                bool playerOneWins = outcome.Winner == PlayerId.Player1;
                resultOutcome = playerOneWins ? MatchResultOutcome.PlayerOneWin : MatchResultOutcome.PlayerTwoWin;
                reason = knockout ? MatchResultReason.Knockout : MatchResultReason.Timeout;
                outcomeTitle = VictoryTitle;
                outcomeLine = $"Победитель — {(playerOneWins ? playerOne : playerTwo)}";
                reasonText = knockout ? KnockoutReasonText : TimeoutReasonText;
                break;

            case (MatchOutcomeType.Draw, MatchEndReason.TimeExpired):
                resultOutcome = MatchResultOutcome.Draw;
                reason = MatchResultReason.Draw;
                outcomeTitle = DrawTitle;
                outcomeLine = DrawOutcomeLine;
                reasonText = DrawReasonText;
                break;

            case (MatchOutcomeType.Draw, MatchEndReason.DoubleKnockout):
                resultOutcome = MatchResultOutcome.Draw;
                reason = MatchResultReason.DoubleKnockout;
                outcomeTitle = DrawTitle;
                outcomeLine = DrawOutcomeLine;
                reasonText = DoubleKnockoutReasonText;
                break;

            default:
                throw new ArgumentException(
                    "Финальный снимок не содержит согласованной причины исхода матча.",
                    nameof(finalSnapshot));
        }

        return new MatchResultSummary
        {
            Outcome = resultOutcome,
            Reason = reason,
            IsNetworked = isNetworked,
            IsTraining = isTraining,
            Eyebrow = isNetworked ? LanMatchEyebrow : isTraining ? TrainingEyebrow : LocalMatchEyebrow,
            OutcomeTitle = outcomeTitle,
            OutcomeLine = outcomeLine,
            ReasonText = reasonText,
            PlayerOneName = playerOne,
            PlayerTwoName = playerTwo,
            PlayerOneHealth = finalSnapshot.Player1.Health,
            PlayerTwoHealth = finalSnapshot.Player2.Health,
            PlayerOneMaxHealth = finalSnapshot.Player1.MaxHealth,
            PlayerTwoMaxHealth = finalSnapshot.Player2.MaxHealth,
            Frames = finalSnapshot.FrameIndex,
            Turns = finalSnapshot.TurnIndex
        };
    }

    /// <summary>
    /// Форматирует длительность из кадров: до одного знака после запятой, «с».
    /// Незначащий дробный ноль отбрасывается: «6 с», «30,5 с».
    /// </summary>
    public static string FormatDuration(int frames)
    {
        double seconds = Math.Max(0, frames) / (double)SimulationConstants.FramesPerSecond;
        double rounded = Math.Round(seconds, 1, MidpointRounding.AwayFromZero);
        return rounded.ToString("0.#", CultureInfo.InvariantCulture).Replace('.', ',') + " с";
    }

    private static string NormalizeName(string? name, string fallback) =>
        string.IsNullOrWhiteSpace(name) ? fallback : name.Trim();

    private static double ComputeHealthFraction(int health, int maxHealth) =>
        maxHealth <= 0 ? 0.0 : Math.Clamp(health / (double)maxHealth, 0.0, 1.0);
}
