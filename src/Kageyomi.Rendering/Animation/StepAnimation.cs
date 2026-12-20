using Avalonia;
using Kageyomi.Core;
using Kageyomi.Rendering.Models;

namespace Kageyomi.Rendering.Animation;

/// <summary>
/// Покадровая анимация короткого Step. Чистое преобразование текущего
/// снимка и предыдущей визуальной позы, без таймеров и изменения Core.
/// Для непрерывного движения в первом полупериоде переносится отстающая
/// стопа, во втором — оставшаяся. Опорная стопа сохраняет мировую позицию.
/// </summary>
internal static class StepAnimation
{
    private static readonly ActionDefinition Definition =
        new DefaultActionCatalog().GetById("step")!;

    private static readonly SkeletonPose Idle = FighterPoses.Get(FighterPoseKind.Idle);
    private const double Epsilon = 1e-8;
    private const double MaxReach = FighterSkeleton.ThighLength + FighterSkeleton.ShinLength;
    private const double MaxFootOffset = 0.78;
    private const double FootLift = 0.18;
    private const double Degrees = 180.0 / Math.PI;

    public static bool IsStep(FighterSnapshot fighter) =>
        fighter.Grounded && fighter.CurrentActionId == "step" &&
        fighter.AnimationState is FighterAnimationState.WalkForward or FighterAnimationState.WalkBackward;

    public static StepPose? Sample(FighterSnapshot fighter, RenderFighter? previous)
    {
        if (!IsStep(fighter)) return null;

        int facing = fighter.Facing == FacingDirection.Left ? -1 : 1;
        int direction = fighter.AnimationState == FighterAnimationState.WalkBackward ? -1 : 1;
        double x = World(fighter.Position.X);
        double dx = World(fighter.FrameDisplacement.X);
        double localDx = dx * facing;

        // При разрыве последовательности начинаем с нейтральной стойки.
        // В обычном бою previous — строго предшествующий кадр, включая границы ходов.
        bool contiguous = previous is { } p && p.Facing == facing &&
            Math.Abs(p.X + dx - x) < Epsilon;
        StepPose? old = contiguous ? previous!.Value.StepPose : null;

        // Не изображаем ходьбу на месте, если стенка полностью заблокировала Step.
        if (old is null && Math.Abs(dx) < Epsilon) return null;

        double previousX = contiguous ? previous!.Value.X : x - dx;
        double shift = (previousX - x) * facing;
        Point front = Translate(old?.FrontFoot ?? Idle.FrontFoot, shift);
        Point rear = Translate(old?.RearFoot ?? Idle.RearFoot, shift);

        int activeFrames = Definition.ActiveFrames;
        int firstHalf = Math.Max(1, activeFrames / 2);
        int secondHalf = Math.Max(1, activeFrames - firstHalf);
        int completed = fighter.MoveFrame - Definition.StartupFrames;
        bool trailingIsRear = direction > 0;

        if (completed <= 0) return null;

        if (completed <= activeFrames)
        {
            // MoveFrame уже учитывает текущий выполненный кадр, даже если MovePhase
            // стал Recovery на последнем кадре перемещения.
            bool first = completed <= firstHalf;
            bool swingRear = first ? trailingIsRear : !trailingIsRear;
            int duration = first ? firstHalf : secondHalf;
            int index = first ? completed : completed - firstHalf;

            // Оцениваем оставшееся смещение только для цели переносимой стопы.
            // Положение корпуса всегда равно фактическому Position из Core.
            // На каждом кадре цель уточняется после ограничений и столкновений.
            double remaining = localDx * (activeFrames - completed);
            double target = remaining + (swingRear ? Idle.RearFoot.X : Idle.FrontFoot.X);
            if (swingRear)
                rear = Swing(rear, target, index, duration);
            else
                front = Swing(front, target, index, duration);

            double progress = (double)completed / activeFrames;
            double lean = direction * 11.0 * Math.Sin(Math.PI * progress);
            double arms = direction * 14.0 * Math.Sin(2 * Math.PI * progress);
            return MakePose(front, rear, lean, arms);
        }

        // При равномерном свободном Step обе стопы уже стоят в Idle к концу
        // активной фазы. При ограничении стены/столкновении возвращаем стопы
        // в исходную стойку в оставшиеся кадры восстановления.
        int recovery = completed - activeFrames;
        int recoveryFrames = Math.Max(1, Definition.RecoveryFrames);
        double blend = 1.0 / Math.Max(1, recoveryFrames - recovery + 1);
        front = Settle(front, Idle.FrontFoot.X, blend);
        rear = Settle(rear, Idle.RearFoot.X, blend);

        // При обычном движении никакой дополнительной анимации восстановления не нужно.
        if (Math.Abs(front.X - Idle.FrontFoot.X) < Epsilon &&
            Math.Abs(rear.X - Idle.RearFoot.X) < Epsilon &&
            front.Y < Epsilon && rear.Y < Epsilon)
            return null;

        return MakePose(front, rear, 0, 0);
    }

    private static Point Translate(Point point, double dx) => new(point.X + dx, point.Y);
    private static double World(int value) => value / (double)SimulationConstants.UnitsPerWorldUnit;
    private static double Smooth(double t) => t * t * (3 - 2 * t);

    private static Point Swing(Point current, double target, int index, int duration)
    {
        double t = Math.Clamp(index / (double)duration, 0, 1);
        double before = Math.Clamp((index - 1) / (double)duration, 0, 1);
        double previousEase = Smooth(before);
        double blend = (Smooth(t) - previousEase) / Math.Max(Epsilon, 1 - previousEase);
        double x = current.X + (target - current.X) * blend;
        double sin = Math.Sin(Math.PI * t);
        double height = t >= 1 ? 0 : FootLift * sin * sin;
        return new Point(x, height);
    }

    private static Point Settle(Point point, double target, double blend)
    {
        if (Math.Abs(point.X - target) < Epsilon && point.Y < Epsilon)
            return new Point(target, 0);
        return new Point(point.X + (target - point.X) * blend, blend >= 1 ? 0 : 0.06);
    }

    private static StepPose MakePose(Point front, Point rear, double lean, double arms)
    {
        // Сильное внешнее смещение может сделать прежнюю опору недостижимой.
        // В таком случае ограничиваем вынос ноги и опускаем таз, не двигая корень.
        front = new Point(Math.Clamp(front.X, -MaxFootOffset, MaxFootOffset), front.Y);
        rear = new Point(Math.Clamp(rear.X, -MaxFootOffset, MaxFootOffset), rear.Y);
        double height = Math.Min(Idle.Hip.Y, Math.Min(ReachableHip(front), ReachableHip(rear)));
        return new StepPose(front, rear, height, lean, arms);
    }

    private static double ReachableHip(Point foot) =>
        foot.Y + Math.Sqrt(Math.Max(0, MaxReach * MaxReach - foot.X * foot.X));

    /// <summary>Восстанавливает углы ног обратной кинематикой, затем строит весь скелет.</summary>
    public static SkeletonPose ToSkeleton(in StepPose step)
    {
        double spine = JointAngles.Idle.Spine - step.Lean;
        var front = SolveLeg(step.FrontFoot, step.HipHeight, spine);
        var rear = SolveLeg(step.RearFoot, step.HipHeight, spine);
        var angles = JointAngles.Idle with
        {
            Spine = spine,
            Neck = step.Lean * 0.7,
            FrontUpperArm = JointAngles.Idle.FrontUpperArm - step.ArmSwing,
            RearUpperArm = JointAngles.Idle.RearUpperArm + step.ArmSwing,
            FrontThigh = front.Thigh,
            FrontShin = front.Shin,
            RearThigh = rear.Thigh,
            RearShin = rear.Shin
        };
        return FighterSkeleton.Calculate(in angles, new Point(0, step.HipHeight));
    }

    private static (double Thigh, double Shin) SolveLeg(Point foot, double hip, double spine)
    {
        double x = foot.X;
        double y = foot.Y - hip;
        double length = FighterSkeleton.ThighLength;
        double distance = Math.Sqrt(x * x + y * y);
        double beta = Math.Acos(Math.Clamp(distance / (2 * length), 0, 1));
        return ((Math.Atan2(y, x) + beta) * Degrees - spine, -2 * beta * Degrees);
    }
}
