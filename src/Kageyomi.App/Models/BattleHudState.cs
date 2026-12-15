using System;
using System.Globalization;
using Kageyomi.App.Localization;
using Kageyomi.Core;

namespace Kageyomi.App.Models;

/// <summary>Неизменяемое представление HUD для конкретного показанного кадра.</summary>
internal sealed record BattleHudState(
    FighterHudDisplay BlueFighter,
    FighterHudDisplay RedFighter,
    string Timer,
    int Turn,
    int Frame)
{
    public static BattleHudState FromSnapshot(
        FrameSnapshot snapshot,
        string? playerOneName = null,
        string? playerTwoName = null) => new(
        MapFighter(snapshot.Player1, string.IsNullOrWhiteSpace(playerOneName) ? BattleText.PlayerOne : playerOneName),
        MapFighter(snapshot.Player2, string.IsNullOrWhiteSpace(playerTwoName) ? BattleText.PlayerTwo : playerTwoName),
        FormatTimer(snapshot.RemainingMatchFrames),
        snapshot.TurnIndex,
        snapshot.FrameIndex);

    private static FighterHudDisplay MapFighter(FighterSnapshot fighter, string name) => new(
        name,
        fighter.Health,
        fighter.MaxHealth,
        ToPercent(fighter.BurstMeter, SimulationConstants.MaxBurstMeter),
        ToPercent(fighter.SuperMeter, SimulationConstants.MaxSuperMeter),
        fighter.AirOptionsRemaining,
        fighter.FreeCancelCharges);

    private static int ToPercent(int value, int maximum) => maximum > 0
        ? (int)Math.Round(100.0 * Math.Clamp(value, 0, maximum) / maximum,
            MidpointRounding.AwayFromZero)
        : 0;

    internal static string FormatTimer(int remainingFrames)
    {
        // Положительный остаток меньше секунды отображается как 00:01.
        // Используем только игровое время, а не системные часы.
        long frames = Math.Max(0, remainingFrames);
        long seconds = (frames + SimulationConstants.FramesPerSecond - 1) /
            SimulationConstants.FramesPerSecond;
        return string.Create(CultureInfo.InvariantCulture, $"{seconds / 60:00}:{seconds % 60:00}");
    }
}
