using System;
using System.Collections.Generic;
using Kageyomi.Core;

namespace Kageyomi.App.Audio;

/// <summary>
/// Преобразует неизменяемые боевые события Core в семантические звуковые сигналы.
/// Не изменяет события и не зависит от UI/рендера; используется и в обычном бое,
/// и при воспроизведении сохранённой истории матча.
/// </summary>
internal static class CombatAudioMapper
{
    private static readonly HashSet<string> HeavyActions =
    [
        with(StringComparer.Ordinal),
        "heavy_strike",
        "sweep",
        "uppercut",
        "grab",
        "energy_wave"
    ];

    public static IReadOnlyList<AudioCombatCue> Map(IReadOnlyList<CombatEvent> events)
    {
        ArgumentNullException.ThrowIfNull(events);
        if (events.Count == 0)
            return [];

        var cues = new List<AudioCombatCue>(events.Count);
        foreach (var combatEvent in events)
        {
            if (combatEvent is null)
                continue;
            MapEvent(events, combatEvent, cues);
        }
        return cues;
    }

    private static void MapEvent(
        IReadOnlyList<CombatEvent> frameEvents,
        CombatEvent combatEvent,
        List<AudioCombatCue> cues)
    {
        switch (combatEvent.Type)
        {
            case CombatEventType.Hit:
                if (IsBurstFollowUpHit(combatEvent))
                    return;
                cues.Add(IsHeavy(combatEvent) ? AudioCombatCue.HitHeavy : AudioCombatCue.HitLight);
                break;
            case CombatEventType.Trade:
                cues.Add(IsHeavy(combatEvent) ? AudioCombatCue.HitHeavy : AudioCombatCue.HitLight);
                break;
            case CombatEventType.Block:
                cues.Add(AudioCombatCue.Block);
                break;
            case CombatEventType.Parry:
                cues.Add(AudioCombatCue.Parry);
                break;
            case CombatEventType.Clash:
                cues.Add(AudioCombatCue.Clash);
                break;
            case CombatEventType.Burst:
                cues.Add(AudioCombatCue.Burst);
                break;
            case CombatEventType.Knockdown:
                if (!HasMatchingHitInFrame(frameEvents, combatEvent))
                    cues.Add(AudioCombatCue.Knockdown);
                break;
            case CombatEventType.FreeCancel:
            case CombatEventType.HitCancel:
                cues.Add(AudioCombatCue.Cancel);
                break;
            case CombatEventType.ProjectileSpawned:
                cues.Add(AudioCombatCue.AttackSuper);
                break;
            case CombatEventType.ProjectileExpired:
            case CombatEventType.Knockout:
            case CombatEventType.Timeout:
            case CombatEventType.Draw:
                // Завершение матча озвучивается стингером исхода; исчезновение снаряда не озвучивается.
                break;
        }
    }

    internal static bool IsHeavy(CombatEvent combatEvent) =>
        combatEvent.DamageDealt >= 10 ||
        (!string.IsNullOrWhiteSpace(combatEvent.ActionId) && HeavyActions.Contains(combatEvent.ActionId));

    private static bool IsBurstFollowUpHit(CombatEvent combatEvent) =>
        string.Equals(combatEvent.ActionId, "burst", StringComparison.Ordinal) &&
        combatEvent.DamageDealt == 0;

    private static bool HasMatchingHitInFrame(
        IReadOnlyList<CombatEvent> frameEvents,
        CombatEvent knockdown)
    {
        foreach (var candidate in frameEvents)
        {
            if (candidate.Type is not (CombatEventType.Hit or CombatEventType.Trade))
                continue;
            if (candidate.FrameIndex == knockdown.FrameIndex &&
                candidate.ActorId == knockdown.ActorId &&
                candidate.TargetId == knockdown.TargetId &&
                string.Equals(candidate.ActionId, knockdown.ActionId, StringComparison.Ordinal))
            {
                return true;
            }
        }
        return false;
    }
}
