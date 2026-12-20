using Avalonia;
using Xunit;
using Kageyomi.Core;
using Kageyomi.Rendering.Animation;
using Kageyomi.Rendering.Models;
using Kageyomi.Rendering.Renderers;

namespace Kageyomi.App.Tests;

public sealed class AttackAnimationTests
{
    private static readonly DefaultActionCatalog Catalog = new();
    private static readonly SkeletonPose Idle = FighterPoses.Get(FighterPoseKind.Idle);

    private static FighterSnapshot Source(ActionDefinition action, int completed,
        FacingDirection facing = FacingDirection.Right)
    {
        bool airborne = action.Id == "air_strike";
        MovePhase phase = completed < action.StartupFrames ? MovePhase.Startup :
            completed < action.StartupFrames + action.ActiveFrames ? MovePhase.Active :
            completed < action.TotalFrames ? MovePhase.Recovery : MovePhase.None;
        return new FighterSnapshot
        {
            Id = PlayerId.Player1, Facing = facing, Grounded = !airborne,
            CurrentActionId = action.Id, MoveFrame = completed, MovePhase = phase,
            StateFrame = completed,
            AnimationState = phase switch
            {
                MovePhase.Startup => FighterAnimationState.AttackStartup,
                MovePhase.Recovery => FighterAnimationState.AttackRecovery,
                _ => FighterAnimationState.AttackActive
            },
            Position = new IntVector2(1234, airborne ? 1500 : 0),
            Velocity = new IntVector2(airborne ? 120 : 0, airborne ? -80 : 0),
            FrameDisplacement = new IntVector2(airborne ? 120 : 0, airborne ? -80 : 0)
        };
    }

    private static RenderFighter Resolve(FighterSnapshot source, int frame = 48) =>
        FighterAnimationResolver.Resolve(source, null, frame);

    private static SkeletonPose Pose(RenderFighter render) => FighterAnimationResolver.ResolvePose(in render);

    private static SkeletonPose Contact(string id)
    {
        var action = Catalog.GetById(id)!;
        return Pose(Resolve(Source(action, action.StartupFrames + 1)));
    }

    [Theory]
    [InlineData("quick_strike")]
    [InlineData("heavy_strike")]
    [InlineData("sweep")]
    [InlineData("uppercut")]
    [InlineData("air_strike")]
    [InlineData("grab")]
    [InlineData("energy_wave")]
    public void EveryAttackFrameUsesClipAndPreservesRootAndBoneLengths(string id)
    {
        var action = Catalog.GetById(id)!;
        for (int i = 0; i <= action.TotalFrames; i++)
        {
            var right = Source(action, i);
            var left = right with { Facing = FacingDirection.Left,
                FrameDisplacement = new IntVector2(-right.FrameDisplacement.X, right.FrameDisplacement.Y),
                Velocity = new IntVector2(-right.Velocity.X, right.Velocity.Y) };
            var a = Resolve(right, 48 + i);
            var b = Resolve(left, 48 + i);
            Assert.Equal(FighterPoseKind.Attack, a.Pose);
            Assert.Equal(FighterPoseKind.Attack, b.Pose);
            Assert.NotNull(a.ResolvedPose);
            Assert.Null(a.StepPose);
            Assert.Null(a.MovementContext);
            Assert.Equal(right.Position.X / 1000.0, a.X, 8);
            Assert.Equal(right.Position.Y / 1000.0, a.Y, 8);
            Assert.Equal(1, a.Facing);
            Assert.Equal(-1, b.Facing);
            var pose = Pose(a);
            Assert.Equal(pose, Pose(b));
            Assert.Equal(0, Math.Min(pose.FrontFoot.Y, pose.RearFoot.Y), 8);
            AssertLengths(pose);
            Assert.Equal(a, Resolve(right, 48 + i));
            if (right.Grounded)
            {
                if (id != "sweep") AssertPoint(Idle.FrontFoot, pose.FrontFoot);
                AssertPoint(Idle.RearFoot, pose.RearFoot);
            }
        }
        // Нулевая и конечная позы совпадают с обычной стойкой/свободным полётом.
        foreach (int i in new[] { 0, action.TotalFrames })
        {
            var source = Source(action, i);
            var rest = source with { CurrentActionId = null, MoveFrame = 0,
                MovePhase = MovePhase.None, AnimationState = source.Grounded
                    ? FighterAnimationState.Idle : FighterAnimationState.Jump };
            Assert.Equal(Pose(Resolve(rest)), Pose(Resolve(source)));
        }
    }

    [Fact]
    public void CatalogAttacksHaveDistinctContactPosesAndPreparation()
    {
        var actions = Catalog.GetAll().Where(a => a.Category is ActionCategory.Attack or ActionCategory.Super);
        var contacts = new HashSet<SkeletonPose>();
        foreach (var action in actions)
        {
            var windup = Pose(Resolve(Source(action, action.StartupFrames)));
            var contact = Contact(action.Id);
            Assert.NotEqual(windup, contact);
            Assert.True(contacts.Add(contact), $"Duplicate contact pose for {action.Id}");
        }
        Assert.Equal(7, contacts.Count);
        var quick = Contact("quick_strike");
        Assert.True(quick.FrontHand.X > quick.Shoulder.X + .70);
        var heavy = Contact("heavy_strike");
        Assert.True(heavy.RearHand.X > heavy.Shoulder.X + .70);
        var sweep = Contact("sweep");
        Assert.True(sweep.FrontFoot.X > sweep.Hip.X + .70);
        Assert.InRange(sweep.FrontFoot.Y, 0.05, .45);
        Assert.Equal(Idle.RearFoot.X, sweep.RearFoot.X, 8);
        var uppercut = Contact("uppercut");
        Assert.True(uppercut.RearHand.Y > uppercut.Head.Y);
        var air = Contact("air_strike");
        Assert.True(air.FrontFoot.X > air.Hip.X + .80);
        Assert.True(air.FrontFoot.Y > air.RearFoot.Y + .35);
    }

    [Fact]
    public void RealSweepKeepsGuardHandAndCounterbalanceArmSeparate()
    {
        // Оба игрока выполняют настоящую подсечку из стартовых позиций,
        // вне дальности попадания. Проверяем каждую выполненную активную
        // фазу, не подменяя события симуляции или положение суставов.
        var engine = new SimulationEngine();
        var state = engine.CreateInitialState();
        var initial = engine.CreateSnapshot(state);
        var action = Catalog.GetById("sweep")!;
        var choice = DecisionChoice.StartMove(action.Id);
        var result = engine.ApplyChoicesAndSimulate(state,
            [new(PlayerId.Player1, choice), new(PlayerId.Player2, choice)]);
        var timeline = RenderFrameTimeline.Build(result.FrameSnapshots.Prepend(initial));

        int first = action.StartupFrames + 1;
        int last = action.StartupFrames + action.ActiveFrames;
        for (int i = first; i <= last; i++)
        {
            var frame = timeline.GetFrame(i);
            foreach (var fighter in new[] { frame.Player1, frame.Player2 })
            {
                var pose = Pose(fighter);
                Assert.True(pose.FrontElbow.X > pose.Shoulder.X + .30);
                Assert.True(pose.FrontHand.X > pose.Shoulder.X + .15);
                Assert.True(pose.FrontHand.Y > pose.Shoulder.Y + .18);
                Assert.True(pose.RearElbow.X < pose.Shoulder.X - .25);
                Assert.True(pose.RearHand.X < pose.Shoulder.X - .35);
                Assert.True(pose.RearHand.Y < pose.Shoulder.Y - .30);
                Assert.True(pose.RearHand.Y > .12);
                Assert.True(pose.FrontHand.X - pose.RearHand.X > .55);
                AssertPoint(Idle.RearFoot, pose.RearFoot);
                AssertLengths(pose);
            }
        }
    }

    [Fact]
    public void RealUppercutRetracesContactAndWindupDuringRecovery()
    {
        // Из обычных стартовых точек оба апперкота проходят мимо цели.
        // Это позволяет проверить полный клип, не вмешиваясь в Core.
        var engine = new SimulationEngine();
        var state = engine.CreateInitialState();
        var initial = engine.CreateSnapshot(state);
        var action = Catalog.GetById("uppercut")!;
        var choice = DecisionChoice.StartMove(action.Id);
        var result = engine.ApplyChoicesAndSimulate(state,
            [new(PlayerId.Player1, choice), new(PlayerId.Player2, choice)]);
        var frames = result.FrameSnapshots.Prepend(initial);
        var timeline = RenderFrameTimeline.Build(frames);
        Assert.Equal(action.TotalFrames + 1, timeline.Count);

        int windup = action.StartupFrames;
        int contact = windup + 1;
        int endActive = windup + action.ActiveFrames;
        int quarter = action.RecoveryFrames / 4;
        foreach (bool playerOne in new[] { true, false })
        {
            SkeletonPose At(int frame)
            {
                var render = timeline.GetFrame(frame);
                return Pose(playerOne ? render.Player1 : render.Player2);
            }

            // Проверяем силуэт не только по суставам: в активной фазе и при
            // опускании кулак и рукав не должны закрывать голову и повязку.
            // Реальный матч содержит оба направления, а геометрия локальна.
            for (int i = contact; i <= endActive + 3 * quarter; i++)
            {
                var pose = At(i);
                var frame = timeline.GetFrame(i);
                var motion = playerOne ? frame.Player1.Headband : frame.Player2.Headband;
                AssertUppercutClearsHead(in pose, motion, i, playerOne);
                if (i <= endActive)
                {
                    Assert.True(pose.RearHand.Y > pose.Head.Y,
                        $"Uppercut fist is not above head at frame {i}");
                    // Рука поднимается вверх, а не вытягивается горизонтально.
                    // Предплечье почти вертикально; локоть остаётся впереди.
                    Assert.InRange(pose.RearElbow.Y - pose.Shoulder.Y, .28, .34);
                    Assert.InRange(pose.RearElbow.X - pose.Shoulder.X, .27, .32);
                    Assert.InRange(pose.RearHand.X - pose.RearElbow.X, -.065, .015);
                }
            }

            // От крайней позы возвращаемся к моменту контакта, затем опускаем руку впереди тела.
            Assert.True(At(endActive).RearElbow.X > At(endActive).Shoulder.X);
            Assert.True(At(endActive).RearHand.X > At(endActive).Shoulder.X);
            var forward = At(contact + 1);
            var reverse = At(endActive + quarter / 2);
            AssertPoint(forward.Shoulder, reverse.Shoulder);
            AssertPoint(forward.FrontElbow, reverse.FrontElbow);
            AssertPoint(forward.FrontHand, reverse.FrontHand);
            AssertPoint(forward.RearElbow, reverse.RearElbow);
            AssertPoint(forward.RearHand, reverse.RearHand);

            Assert.Equal(At(contact), At(endActive + quarter));
            // Проверяем всю дугу плеча. Одних совпадающих ключевых поз
            // недостаточно: между ними сустав может уйти за спину.
            static double ArmAngle(SkeletonPose pose) =>
                Math.Atan2(pose.RearElbow.Y - pose.Shoulder.Y,
                    pose.RearElbow.X - pose.Shoulder.X) * 180 / Math.PI;

            int lowerStart = endActive + quarter;
            int lowerEnd = endActive + 3 * quarter;
            var middle = At(endActive + 2 * quarter);
            Assert.True(middle.RearElbow.X > middle.Shoulder.X + .2);
            Assert.True(middle.RearElbow.Y < middle.Shoulder.Y - .2);
            Assert.True(middle.RearHand.X > middle.Shoulder.X + .4);
            for (int i = lowerStart + 1; i <= lowerEnd; i++)
            {
                var delta = Math.IEEERemainder(ArmAngle(At(i)) - ArmAngle(At(i - 1)), 360);
                Assert.InRange(delta, -40, 0);
            }
            Assert.Equal(At(windup), At(lowerEnd));
            Assert.NotEqual(At(windup), At(action.TotalFrames - 1));
            AssertPoint(Idle.FrontFoot, At(action.TotalFrames).FrontFoot);
            AssertPoint(Idle.RearFoot, At(action.TotalFrames).RearFoot);
        }
    }

    private static void AssertUppercutClearsHead(in SkeletonPose pose, HeadbandMotion motion,
        int frame, bool playerOne)
    {
        var head = FighterSilhouette.CreateContours(in pose, motion)[^1];
        var headParts = FighterSilhouette.CreateHeadbandContours(in pose, motion).Append(head);
        var arm = FighterSilhouette.CreateArmContours(in pose, rear: true);
        foreach (var part in headParts)
            foreach (var sleeve in arm)
                Assert.False(PolygonsOverlap(part, sleeve),
                    $"Uppercut arm overlaps head or headband at frame {frame}, playerOne={playerOne}");
    }

    private static bool PolygonsOverlap(Point[] a, Point[] b)
    {
        static double Cross(Point p, Point q, Point r) =>
            (q.X - p.X) * (r.Y - p.Y) - (q.Y - p.Y) * (r.X - p.X);

        static bool Contains(Point p, Point[] polygon)
        {
            bool inside = false;
            for (int i = 0, j = polygon.Length - 1; i < polygon.Length; j = i++)
            {
                var x = polygon[i];
                var y = polygon[j];
                if ((x.Y > p.Y) != (y.Y > p.Y) &&
                    p.X < (y.X - x.X) * (p.Y - x.Y) / (y.Y - x.Y) + x.X)
                    inside = !inside;
            }
            return inside;
        }

        if (Contains(a[0], b) || Contains(b[0], a)) return true;
        for (int i = 0; i < a.Length; i++)
        {
            var p = a[i];
            var q = a[(i + 1) % a.Length];
            for (int j = 0; j < b.Length; j++)
            {
                var r = b[j];
                var s = b[(j + 1) % b.Length];
                if (Cross(p, q, r) * Cross(p, q, s) < 0 &&
                    Cross(r, s, p) * Cross(r, s, q) < 0)
                    return true;
            }
        }
        return false;
    }

    [Theory]
    [InlineData("grab")]
    [InlineData("energy_wave")]
    public void OneFrameAttackShowsContactBeforeRecovery(string id)
    {
        var action = Catalog.GetById(id)!;
        // Текущий каталог содержит только один активный кадр этих атак.
        Assert.Equal(1, action.ActiveFrames);
        var source = Source(action, action.StartupFrames + 1);
        Assert.Equal(MovePhase.Recovery, source.MovePhase);
        var contact = Pose(Resolve(source));
        Assert.True(contact.FrontHand.X > contact.Shoulder.X + .60);
        Assert.True(contact.RearHand.X > contact.Shoulder.X + .60);
        Assert.NotEqual(contact, Pose(Resolve(Source(action, action.StartupFrames))));
        Assert.NotEqual(contact, Pose(Resolve(Source(action, action.StartupFrames + 2))));
        // MovePhase обозначает следующий шаг; он не изменяет визуальный отсчёт.
        Assert.Equal(contact, Pose(Resolve(source with { MovePhase = MovePhase.Active,
            AnimationState = FighterAnimationState.AttackActive })));
    }

    [Theory]
    [InlineData(FighterAnimationState.Hitstun)]
    [InlineData(FighterAnimationState.Blockstun)]
    [InlineData(FighterAnimationState.Knockdown)]
    [InlineData(FighterAnimationState.Defeat)]
    public void ReactionStateDoesNotContinueOldAttack(FighterAnimationState state)
    {
        var action = Catalog.GetById("heavy_strike")!;
        var source = Source(action, action.StartupFrames + 1) with { AnimationState = state };
        Assert.False(AttackAnimation.TrySample(source, FighterAnimationClock.GetTime(source), 48, out _));
        Assert.NotEqual(FighterPoseKind.Attack, Resolve(source).Pose);
    }

    [Fact]
    public void UnknownOrNonAttackIdDoesNotUseAnAttackClip()
    {
        var source = Source(Catalog.GetById("quick_strike")!, 5);
        foreach (string? id in new string?[] { null, "unknown_attack", "dash", "high_block" })
        {
            var other = source with { CurrentActionId = id };
            Assert.False(AttackAnimation.TrySample(other, FighterAnimationClock.GetTime(other), 48, out _));
            Assert.NotEqual(FighterPoseKind.Attack, Resolve(other).Pose);
        }
    }

    [Fact]
    public void TimelineAndLiveProjectionAgreeAcrossAttackPhaseAndDecisionBoundaries()
    {
        var engine = new SimulationEngine();
        var initial = engine.CreateSnapshot(engine.CreateInitialState());
        var action = Catalog.GetById("heavy_strike")!;
        var snapshots = new List<FrameSnapshot> { initial };
        for (int i = 1; i <= action.TotalFrames; i++)
        {
            var fighter = i < action.TotalFrames ? Source(action, i) : Source(action, i) with
            {
                CurrentActionId = null, MoveFrame = 0, MovePhase = MovePhase.None,
                AnimationState = FighterAnimationState.Idle
            };
            snapshots.Add(initial with { FrameIndex = i, TurnIndex = 1 + i / 6, Player1 = fighter });
        }
        var timeline = RenderFrameTimeline.Build(snapshots);
        RenderFrame? previous = null;
        foreach (var snapshot in snapshots)
        {
            var live = RenderFrameAdapter.FromSnapshot(snapshot, previous);
            Assert.Equal(live, timeline.GetFrame(snapshot.FrameIndex));
            previous = live;
        }
        foreach (int i in new[] { action.TotalFrames, action.StartupFrames + 1, 0, 6, 1 })
        {
            // Ткань хранит инерцию (как Step и боевые эффекты — предыдущий кадр).
            // Проверяем точную проекцию от опорного кадра и независимость скелета.
            RenderFrame? anchor = i == 0 ? null : timeline.GetFrame(i - 1);
            var actual = timeline.GetFrame(i);
            Assert.Equal(RenderFrameAdapter.FromSnapshot(snapshots[i], anchor), actual);
            var isolated = RenderFrameAdapter.FromSnapshot(snapshots[i]);
            Assert.Equal(Pose(isolated.Player1), Pose(actual.Player1));
            Assert.Equal(Pose(isolated.Player2), Pose(actual.Player2));
        }
    }

    private static void AssertPoint(Point expected, Point actual)
    {
        Assert.Equal(expected.X, actual.X, 8);
        Assert.Equal(expected.Y, actual.Y, 8);
    }

    private static void AssertLengths(SkeletonPose pose)
    {
        static void Length(Point a, Point b, double expected) =>
            Assert.Equal(expected, Math.Sqrt(Math.Pow(a.X - b.X, 2) + Math.Pow(a.Y - b.Y, 2)), 8);
        Length(pose.Hip, pose.Shoulder, FighterSkeleton.SpineLength);
        Length(pose.Shoulder, pose.Neck, FighterSkeleton.NeckLength);
        Length(pose.Neck, pose.Head, FighterSkeleton.HeadOffset);
        Length(pose.Shoulder, pose.FrontElbow, FighterSkeleton.UpperArmLength);
        Length(pose.FrontElbow, pose.FrontHand, FighterSkeleton.ForearmLength);
        Length(pose.Shoulder, pose.RearElbow, FighterSkeleton.UpperArmLength);
        Length(pose.RearElbow, pose.RearHand, FighterSkeleton.ForearmLength);
        Length(pose.Hip, pose.FrontKnee, FighterSkeleton.ThighLength);
        Length(pose.FrontKnee, pose.FrontFoot, FighterSkeleton.ShinLength);
        Length(pose.Hip, pose.RearKnee, FighterSkeleton.ThighLength);
        Length(pose.RearKnee, pose.RearFoot, FighterSkeleton.ShinLength);
    }
}
