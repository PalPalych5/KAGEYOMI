using System;
using System.Collections.Generic;
using System.Globalization;
using Kageyomi.App.Localization;
using Kageyomi.Core;

namespace Kageyomi.App.Models;

public enum MatchResultOutcome
{
    PlayerOneWin,
    PlayerTwoWin,
    Draw
}

public enum MatchResultReason
{
    Knockout,
    Timeout,
    Draw,
    DoubleKnockout
}

public sealed record ResultStat(string Label, string Value)
{
    /// <summary>Подпись прописными («ХОДОВ», «КАДРОВ», «ДЛИТЕЛЬНОСТЬ»).</summary>
    public string Caption => Label.ToUpperInvariant();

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

    public MatchResultOutcome Outcome { get; init; }

    public MatchResultReason Reason { get; init; }

    public bool IsNetworked { get; init; }

    public bool IsTraining { get; init; }

    /// <summary>Подпись режима: «Локальный матч», «Сетевой матч» или «Тренировка».</summary>
    public string Eyebrow { get; init; } = LocalMatchEyebrow;

    public string OutcomeTitle { get; init; } = VictoryTitle;

    public string OutcomeLine { get; init; } = string.Empty;

    /// <summary>Имя победителя без служебной метки; пусто при ничьей.</summary>
    public string OutcomeHeadline => Outcome switch
    {
        MatchResultOutcome.PlayerOneWin => PlayerOneName,
        MatchResultOutcome.PlayerTwoWin => PlayerTwoName,
        _ => string.Empty
    };

    public string ReasonText { get; init; } = string.Empty;

    public string PlayerOneName { get; init; } = BattleText.PlayerOne;

    public string PlayerTwoName { get; init; } = BattleText.PlayerTwo;

    public int PlayerOneHealth { get; init; }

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

    public PlayerId? Winner => PlayerOneWon
        ? PlayerId.Player1
        : PlayerTwoWon
            ? PlayerId.Player2
            : null;

    public string? WinnerName => PlayerOneWon
        ? PlayerOneName
        : PlayerTwoWon
            ? PlayerTwoName
            : null;

    /// <summary>Потерянное здоровье первого бойца (maxHealth − health, не меньше нуля).</summary>
    public int PlayerOneDamage => Math.Max(0, PlayerOneMaxHealth - PlayerOneHealth);

    /// <summary>Потерянное здоровье второго бойца (maxHealth − health, не меньше нуля).</summary>
    public int PlayerTwoDamage => Math.Max(0, PlayerTwoMaxHealth - PlayerTwoHealth);

    public double DurationSeconds => Frames / (double)SimulationConstants.FramesPerSecond;

    public double PlayerOneHealthFraction => ComputeHealthFraction(PlayerOneHealth, PlayerOneMaxHealth);

    public double PlayerTwoHealthFraction => ComputeHealthFraction(PlayerTwoHealth, PlayerTwoMaxHealth);

    public string PlayerOneHealthText => $"{PlayerOneHealth} / {PlayerOneMaxHealth}";

    public string PlayerTwoHealthText => $"{PlayerTwoHealth} / {PlayerTwoMaxHealth}";

    public string PlayerOneDamageText => PlayerOneDamage.ToString(CultureInfo.InvariantCulture);

    public string PlayerTwoDamageText => PlayerTwoDamage.ToString(CultureInfo.InvariantCulture);

    public string TurnsValue => Turns.ToString(CultureInfo.InvariantCulture);

    public string FramesValue => Frames.ToString(CultureInfo.InvariantCulture);

    /// <summary>Длительность в секундах с русским десятичным разделителем: «20,6 с», «6 с».</summary>
    public string TimeValue => FormatDuration(Frames);

    public string TurnsLabel => $"{TurnsCaption}: {TurnsValue}";

    public string FramesLabel => $"{FramesCaption}: {FramesValue}";

    public string TimeLabel => $"{DurationCaption}: {TimeValue}";

    /// <summary>Показатели из снимка: ходы, кадры и длительность.</summary>
    public IReadOnlyList<ResultStat> ResultStats =>
    [
        new(TurnsCaption, TurnsValue),
        new(FramesCaption, FramesValue),
        new(DurationCaption, TimeValue)
    ];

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
