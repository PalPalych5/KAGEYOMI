using Avalonia;
using Xunit;
using YomiLite.Core;
using YomiLite.Rendering.Animation;
using YomiLite.Rendering.Models;

namespace YomiLite.App.Tests;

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
            Assert.Equal(RenderFrameAdapter.FromSnapshot(snapshots[i]), timeline.GetFrame(i));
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
