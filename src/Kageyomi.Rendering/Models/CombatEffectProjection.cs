using Kageyomi.Core;

namespace Kageyomi.Rendering.Models;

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
                // Burst.Position в Core — нижняя точка привязки бойца.
                // Волна расходится от корпуса, а не от стоп.
                y = World(position.Y) + (combatEvent.Type == CombatEventType.Burst ? 1.0 : 0);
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
                combatEvent.TargetId, x, y, Age: 0)
            {
                DirectionX = ResolveContactDirection(snapshot, combatEvent)
            });
        }

        return active is null ? null : new RenderCombatEffects(active);
    }

    private static int ResolveContactDirection(FrameSnapshot snapshot, CombatEvent combatEvent)
    {
        if (combatEvent.Type is not (CombatEventType.Hit or CombatEventType.Trade or CombatEventType.Block))
            return 0;

        // В Block ActorId — защитник, а TargetId — атакующий.
        PlayerId? attackerId = combatEvent.Type == CombatEventType.Block
            ? combatEvent.TargetId : combatEvent.ActorId;
        PlayerId? defenderId = combatEvent.Type == CombatEventType.Block
            ? combatEvent.ActorId : combatEvent.TargetId;
        FighterSnapshot? Fighter(PlayerId? id) => id switch
        {
            PlayerId.Player1 => snapshot.Player1,
            PlayerId.Player2 => snapshot.Player2,
            _ => null
        };

        var attacker = Fighter(attackerId);
        var defender = Fighter(defenderId);
        if (attacker is not null && defender is not null)
        {
            int side = defender.Position.X.CompareTo(attacker.Position.X);
            if (side != 0) return side;
        }
        return attacker?.Facing == FacingDirection.Left ? -1 : 1;
    }

    private static double World(int value) => value / (double)SimulationConstants.UnitsPerWorldUnit;
}
