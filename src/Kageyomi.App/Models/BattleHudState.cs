using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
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

    private static FighterHudDisplay MapFighter(FighterSnapshot fighter, string name)
    {
        var (Text, Tooltip) = BuildStatus(fighter);
        return new(
            name,
            fighter.Health,
            fighter.MaxHealth,
            ToPercent(fighter.BurstMeter, SimulationConstants.MaxBurstMeter),
            ToPercent(fighter.SuperMeter, SimulationConstants.MaxSuperMeter),
            fighter.AirOptionsRemaining,
            fighter.FreeCancelCharges,
            Text,
            Tooltip,
            fighter.ComboHitCount,
            fighter.DISelection);
    }

    private static (string Text, string Tooltip) BuildStatus(FighterSnapshot f)
    {
        string text = f.AnimationState switch
        {
            FighterAnimationState.Victory => "Победа",
            FighterAnimationState.Defeat => "Поражение",
            FighterAnimationState.Idle => f.CurrentActionId == "wait" ? "Ожидание" : "Готов",
            FighterAnimationState.WalkForward => "Шаг вперёд",
            FighterAnimationState.WalkBackward => "Шаг назад",
            FighterAnimationState.Dash => "Рывок",
            FighterAnimationState.Jump => f.CurrentActionId == "jump" ? "Прыжок" : "В воздухе",
            FighterAnimationState.AirDash => "Воздушный рывок",
            FighterAnimationState.AttackStartup or FighterAnimationState.AttackActive
                or FighterAnimationState.AttackRecovery =>
                $"{ActionName(f)} · {PhaseText(f.MovePhase)}",
            FighterAnimationState.HighBlock => "Верхний блок",
            FighterAnimationState.LowBlock => "Нижний блок",
            FighterAnimationState.AirBlock => "Воздушный блок",
            FighterAnimationState.Dodge => "Уклонение",
            FighterAnimationState.Hitstun => "Оглушение",
            FighterAnimationState.Blockstun => "Блокстан",
            FighterAnimationState.Knockdown => f.IsKnockedDown && f.KnockdownFrames <= 0 &&
                f.CurrentActionId is null && f.HitstunFrames <= 0 && f.BlockstunFrames <= 0
                    ? "Можно подняться"
                    : "Сбит с ног",
            FighterAnimationState.Getup => "Подъём",
            FighterAnimationState.TechRoll => "Перекат",
            FighterAnimationState.Burst => "Всплеск",
            _ => "Готов"
        };

        var details = new List<string>();
        if (f.HitstunFrames > 0)
            details.Add($"Оглушение, осталось кадров: {f.HitstunFrames}");
        if (f.BlockstunFrames > 0)
            details.Add($"Блокстан, осталось кадров: {f.BlockstunFrames}");
        if (f.IsKnockedDown)
            details.Add(f.KnockdownFrames > 0
                ? $"Восстановление после падения, осталось кадров: {f.KnockdownFrames}"
                : "Можно подняться");
        if (f.InvulnerabilityFrames > 0)
            details.Add($"Неуязвимость, осталось кадров: {f.InvulnerabilityFrames}");
        if (f.ComboHitCount > 1)
            details.Add($"Комбо: {f.ComboHitCount}");
        if (f.HitstunFrames > 0 || f.IsKnockedDown ||
            f.AnimationState is FighterAnimationState.Hitstun or FighterAnimationState.Knockdown)
        {
            details.Add($"Влияние на отбрасывание: {BattleParameters.GetDiDirectionName(f.DISelection)}");
        }
        if (f.CurrentActionId is { } actionId)
        {
            details.Add($"Действие: {BattleActionCatalog.GetActionDisplayName(actionId)}");
            if (f.MovePhase != MovePhase.None &&
                f.AnimationState is FighterAnimationState.AttackStartup
                    or FighterAnimationState.AttackActive
                    or FighterAnimationState.AttackRecovery)
            {
                details.Add($"{PhaseText(f.MovePhase)}, кадр {f.MoveFrame}");
            }
        }

        string tooltip = details.Count == 0
            ? text
            : $"{text} · {string.Join(" · ", details)}";
        return (text, tooltip);
    }

    private static string ActionName(FighterSnapshot fighter) =>
        fighter.CurrentActionId is { } actionId
            ? BattleActionCatalog.GetActionDisplayName(actionId)
            : "Атака";

    private static string PhaseText(MovePhase phase) => phase switch
    {
        MovePhase.Startup => "Подготовка",
        MovePhase.Active => "Активная фаза",
        MovePhase.Recovery => "Восстановление",
        _ => "—"
    };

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

public sealed record FighterHudDisplay(
    string Name, int Health, int MaxHealth, int BurstPercent, int SuperPercent, int AirOptions, int FreeCancels,
    string StatusText = "", string StatusTooltip = "", int ComboHitCount = 0, DIDirection DiSelection = DIDirection.Neutral)
{
    /// <summary>
    /// Длинное имя в HUD получает чуть меньший кегль и всё ещё обрезается
    /// многоточием только на самом тесном размере; полное имя остаётся в ToolTip
    /// и AutomationProperties.Name.
    /// </summary>
    private static readonly CompositeFormat HealthFormat = CompositeFormat.Parse(BattleText.Health);

    public bool HasLongName => Name.Length > 12;
    public string HealthText => string.Format(CultureInfo.CurrentCulture, HealthFormat, Health, MaxHealth);
    public string DiDirectionName => BattleParameters.GetDiDirectionName(DiSelection);
}
