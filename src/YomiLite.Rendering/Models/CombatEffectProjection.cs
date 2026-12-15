using YomiLite.Core;

namespace YomiLite.Rendering.Models;

/// <summary>
/// Покадровая проекция событий. Не создаёт боевых событий и не меняет снимки Core.
/// Предыдущие эффекты передаются только для соседнего кадра той же арены.
/// </summary>
internal static class CombatEffectProjection
{
    internal static RenderCombatEffects? Project(FrameSnapshot snapshot, RenderCombatEffects? previous)
    {
        List<RenderCombatEffect>? active = null;
        if (previous is not null)
        {
            foreach (var effect in previous)
            {
                if (!effect.IsVisible) continue;
                var next = effect with { Age = effect.Age + 1 };
                if (next.IsVisible) (active ??= new()).Add(next);
            }
        }

        foreach (var combatEvent in snapshot.Events)
        {
            // Снимок может содержать не только события текущего кадра.
            // Старые события не запускаются повторно, будущие не показываются раньше времени.
            if (combatEvent.FrameIndex != snapshot.FrameIndex) continue;
            if (combatEvent.Type is not (CombatEventType.Hit or CombatEventType.Block or
                CombatEventType.Parry or CombatEventType.Clash or CombatEventType.Trade or CombatEventType.Burst))
                continue;

            double x, y;
            if (combatEvent.Position is { } position)
            {
                x = World(position.X);
                y = World(position.Y);
            }
            else if (combatEvent.Type == CombatEventType.Burst)
            {
                // Для Burst контракт не гарантирует Position. Используем центр корпуса
                // активировавшего бойца как визуальный якорь, не вычисляя попадания.
                var actor = combatEvent.ActorId switch
                {
                    PlayerId.Player1 => snapshot.Player1,
                    PlayerId.Player2 => snapshot.Player2,
                    _ => null
                };
                if (actor is null) continue;
                x = World(actor.Position.X);
                y = World(actor.Position.Y) + 1.0;
            }
            else
            {
                // Для Hit/Block/Parry/Clash/Trade точка должна приходить из Core.
                // Не подменяем неизвестное место столкновения догадкой.
                continue;
            }

            (active ??= new()).Add(new RenderCombatEffect(combatEvent.Type, combatEvent.ActorId,
                combatEvent.TargetId, x, y, Age: 0));
        }

        return active is null ? null : new RenderCombatEffects(active);
    }

    private static double World(int value) => value / (double)SimulationConstants.UnitsPerWorldUnit;
}
