using Kageyomi.App.Localization;

namespace Kageyomi.App.Models;

public enum MatchMode
{
    Local,
    Training
}

/// <summary>
/// Параметры запуска локального матча или свободной тренировки.
/// Не содержит игровых правил: только то, что пользователь выбрал на экране подготовки.
/// </summary>
public sealed record MatchConfiguration(
    MatchMode Mode,
    string PlayerOneName,
    string PlayerTwoName)
{
    public bool IsTraining => Mode == MatchMode.Training;

    public static MatchConfiguration LocalDefault { get; } =
        new(MatchMode.Local, BattleText.PlayerOne, BattleText.PlayerTwo);

    public static MatchConfiguration TrainingDefault { get; } =
        new(MatchMode.Training, BattleText.PlayerOne, BattleText.PlayerTwo);

    public static MatchConfiguration Create(
        MatchMode mode,
        string? playerOneName,
        string? playerTwoName) =>
        new(mode,
            NormalizeName(playerOneName, BattleText.PlayerOne),
            NormalizeName(playerTwoName, BattleText.PlayerTwo));

    public static string NormalizeName(string? value, string fallback) =>
        string.IsNullOrWhiteSpace(value) ? fallback : value.Trim();
}
