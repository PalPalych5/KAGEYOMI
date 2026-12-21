using Avalonia;
using Kageyomi.Core;
using Kageyomi.Rendering.Models;

namespace Kageyomi.Rendering.Animation;

internal readonly record struct AttackTrailPoint(
    string ActionId, int MoveFrame, int Facing, Point Tip, bool AtWindup);

// Один мазок хранит начало замаха, последний конец движения и первую
// контактную точку как опору для плавного изгиба. Не набор отпечатков.
internal readonly record struct AttackTrailStroke(
    Point Tail, Point Tip, int Age = 0, int Facing = 1, Point? Contact = null);

internal readonly record struct AttackTrailState(AttackTrailPoint? Tracking, AttackTrailStroke? Stroke)
{
    public bool HasStroke => Stroke.HasValue;
}

internal static class AttackTrailAnimation
{
    internal const int LifetimeFrames = 9;
    private const double MinTravel = .075;
    private const double MaxTravel = 2.5;

    public static AttackTrailState Advance(FighterSnapshot source, in RenderFighter fighter,
        RenderFighter? previous)
    {
        var before = previous?.AttackTrail ?? default;
        var stroke = Age(before.Stroke);
        var tracking = Track(source, in fighter);
        if (tracking is not { } current)
            return new(tracking, stroke);

        // Новое действие/смена ориентации начинает чистую траекторию.
        // Hitstop с неизменным MoveFrame не добавляет точки.
        if (before.Tracking is not { } last || last.ActionId != current.ActionId ||
            last.Facing != current.Facing || last.MoveFrame > current.MoveFrame)
            return new(tracking, null);
        if ((long)last.MoveFrame + 1 != current.MoveFrame)
            return new(tracking, stroke);

        if (stroke is not { } existing)
        {
            // Начинаем только фактическим переходом из замаха в удар.
            // Поздний follow-through не создаёт ещё один мазок.
            if (last.AtWindup && InTravelRange(last.Tip, current.Tip))
                stroke = new AttackTrailStroke(last.Tip, current.Tip, Facing: current.Facing);
            return new(tracking, stroke);
        }

        // Продлеваем именно этот мазок. Мелкое движение кулака в конце
        // апперкота не должно порождать отдельную горизонтальную вспышку.
        if (InTravelRange(existing.Tip, current.Tip) &&
            InTravelRange(existing.Tail, current.Tip))
        {
            Point contact = existing.Contact ?? existing.Tip;
            double dx = contact.X - existing.Tail.X, dy = contact.Y - existing.Tail.Y;
            double length = Math.Sqrt(dx * dx + dy * dy);
            double forward = ((current.Tip.X - existing.Tip.X) * dx +
                (current.Tip.Y - existing.Tip.Y) * dy) / length;
            // Поздний возврат не загибает кисть обратно на собственный след.
            if (forward >= -.025)
                stroke = existing with { Tip = current.Tip, Contact = contact, Age = 0 };
        }
        return new(tracking, stroke);
    }

    private static bool InTravelRange(Point from, Point to)
    {
        double dx = to.X - from.X, dy = to.Y - from.Y;
        double squared = dx * dx + dy * dy;
        return squared >= MinTravel * MinTravel && squared <= MaxTravel * MaxTravel;
    }

    private static AttackTrailStroke? Age(AttackTrailStroke? stroke) =>
        stroke is { } s && s.Age + 1 < LifetimeFrames ? s with { Age = s.Age + 1 } : null;

    private static AttackTrailPoint? Track(FighterSnapshot source, in RenderFighter fighter)
    {
        if (fighter.Pose != FighterPoseKind.Attack || fighter.ResolvedPose is not { } pose ||
            FighterAnimationClock.GetTime(source) is not { } time ||
            time.CompletedFrames < time.Definition.StartupFrames ||
            time.CompletedFrames > time.Definition.StartupFrames + time.Definition.ActiveFrames)
            return null;

        // Отслеживаем последнюю точку замаха и выполненную активную фазу.
        // Возвращение конечности, захват и запуск отдельного снаряда не
        // должны выглядеть как ещё одна ударная вспышка.
        Point? local = time.Definition.Id switch
        {
            "quick_strike" => pose.FrontHand,
            "heavy_strike" or "uppercut" => pose.RearHand,
            "sweep" or "air_strike" => pose.FrontFoot,
            _ => null
        };
        if (local is not { } tip) return null;
        Point world = new(fighter.X + fighter.Facing * tip.X, fighter.Y + tip.Y);
        return new(time.Definition.Id, time.CompletedFrames, fighter.Facing, world,
            time.CompletedFrames == time.Definition.StartupFrames);
    }
}
