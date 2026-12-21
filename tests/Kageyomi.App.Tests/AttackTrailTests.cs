using Avalonia;
using Kageyomi.Core;
using Kageyomi.Rendering.Animation;
using Kageyomi.Rendering.Geometry;
using Kageyomi.Rendering.Models;
using Kageyomi.Rendering.Renderers;
using Xunit;

namespace Kageyomi.App.Tests;

public sealed class AttackTrailTests
{
    [Theory]
    [InlineData("quick_strike")]
    [InlineData("heavy_strike")]
    [InlineData("uppercut")]
    [InlineData("sweep")]
    [InlineData("air_strike")]
    public void ActualMissProducesShortStrokeAlongBothStrikingLimbs(string id)
    {
        var engine = new SimulationEngine();
        var state = engine.CreateInitialState();
        var snapshots = new List<FrameSnapshot> { engine.CreateSnapshot(state) };

        void Play(DecisionChoice choice)
        {
            var result = engine.ApplyChoicesAndSimulate(state,
                [new(PlayerId.Player1, choice), new(PlayerId.Player2, choice)]);
            snapshots.AddRange(result.FrameSnapshots);
            state = result.State;
        }

        if (id == "air_strike")
        {
            Play(DecisionChoice.StartMove("jump", MoveDirection.Neutral, MoveIntensity.High));
            Assert.False(snapshots[^1].Player1.Grounded);
            Assert.False(snapshots[^1].Player2.Grounded);
        }
        Play(DecisionChoice.StartMove(id));

        var action = new DefaultActionCatalog().GetById(id)!;
        int contact = snapshots.FindIndex(f => f.Player1.CurrentActionId == id &&
            f.Player1.MoveFrame == action.StartupFrames + 1);
        Assert.True(contact > 0);
        int index = snapshots[contact].FrameIndex;
        int lastActive = index + action.ActiveFrames - 1;
        // Воздушный клип может завершиться приземлением раньше recovery.
        // В этом случае продолжаем настоящий матч до исчезновения следа.
        for (int turn = 0; turn < 4 &&
            snapshots[^1].FrameIndex < lastActive + AttackTrailAnimation.LifetimeFrames; turn++)
        {
            var choices = state.PendingDecisionWindow!.Prompts.Select(p => new PlayerChoice(
                p.PlayerId, p.Reasons.Contains(DecisionReason.Ready)
                    ? DecisionChoice.StartMove("wait") : DecisionChoice.Continue())).ToArray();
            var result = engine.ApplyChoicesAndSimulate(state, choices);
            snapshots.AddRange(result.FrameSnapshots);
            state = result.State;
        }

        // Реальные действия вне дальности: ни попадание, ни блок, ни clash
        // не могут быть источником следа. Проверяется именно движение.
        Assert.DoesNotContain(snapshots, f => f.Events.Any(e =>
            e.Type is CombatEventType.Hit or CombatEventType.Trade or CombatEventType.Block
                or CombatEventType.Parry or CombatEventType.Clash));

        var timeline = RenderFrameTimeline.Build(snapshots);
        var before = timeline.GetFrame(index - 1);
        var at = timeline.GetFrame(index);
        Assert.Null(before.Player1.AttackTrail.Stroke);
        Assert.Null(before.Player2.AttackTrail.Stroke);

        AssertStroke(before.Player1, at.Player1, id);
        AssertStroke(before.Player2, at.Player2, id);

        // Независимая проекция без предшествующего кадра не может провести
        // ложный мазок. Точная опора и обычное воспроизведение совпадают.
        Assert.Null(RenderFrameAdapter.FromSnapshot(snapshots[contact]).Player1.AttackTrail.Stroke);
        Assert.Equal(at, RenderFrameAdapter.FromSnapshot(snapshots[contact], before));
        Assert.Equal(RenderFrameAdapter.FromSnapshot(snapshots[contact]),
            RenderFrameAdapter.FromSnapshot(snapshots[contact], timeline.GetFrame(snapshots[0].FrameIndex)));

        // Во всех последовательных активных кадрах остаётся одна
        // траектория с началом в замахе, а не новая полоса на каждый кадр.
        var endActive = timeline.GetFrame(lastActive);
        foreach (var snapshot in snapshots.Skip(contact))
        {
            var frame = timeline.GetFrame(snapshot.FrameIndex);
            foreach (bool playerOne in new[] { true, false })
            {
                var fighter = playerOne ? frame.Player1 : frame.Player2;
                var initial = (playerOne ? at.Player1 : at.Player2).AttackTrail.Stroke!.Value;
                var final = (playerOne ? endActive.Player1 : endActive.Player2).AttackTrail.Stroke;
                if (fighter.AttackTrail.Stroke is { } stroke)
                {
                    Assert.Equal(initial.Tail, stroke.Tail);
                    if (stroke.Contact is { } guide) Assert.Equal(initial.Tip, guide);
                    if (snapshot.FrameIndex > lastActive)
                    {
                        Assert.True(stroke.Age > 0);
                        Assert.NotNull(final);
                        Assert.Equal(final!.Value with { Age = stroke.Age }, stroke);
                    }
                }
                if (snapshot.FrameIndex >= lastActive + AttackTrailAnimation.LifetimeFrames)
                    Assert.False(fighter.AttackTrail.HasStroke);
            }
        }
        Assert.True(snapshots[^1].FrameIndex >= lastActive + AttackTrailAnimation.LifetimeFrames);

        var suffix = RenderFrameTimeline.Build(snapshots.Skip(contact), before);
        foreach (var snapshot in snapshots.Skip(contact))
            Assert.Equal(timeline.GetFrame(snapshot.FrameIndex), suffix.GetFrame(snapshot.FrameIndex));
    }

    [Theory]
    [InlineData("grab")]
    [InlineData("wait")]
    public void ActualNonStrikingActionsDoNotGenerateTrails(string id)
    {
        var engine = new SimulationEngine();
        var state = engine.CreateInitialState();
        var initial = engine.CreateSnapshot(state);
        var choice = DecisionChoice.StartMove(id);
        var result = engine.ApplyChoicesAndSimulate(state,
            [new(PlayerId.Player1, choice), new(PlayerId.Player2, choice)]);
        var frames = result.FrameSnapshots.Prepend(initial);
        var timeline = RenderFrameTimeline.Build(frames);
        foreach (var snapshot in frames)
        {
            var frame = timeline.GetFrame(snapshot.FrameIndex);
            Assert.Equal(default(AttackTrailState), frame.Player1.AttackTrail);
            Assert.Equal(default(AttackTrailState), frame.Player2.AttackTrail);
        }
    }

    private static Point StrikingTip(RenderFighter fighter, string id)
    {
        var pose = FighterAnimationResolver.ResolvePose(in fighter);
        var local = id switch
        {
            "quick_strike" => pose.FrontHand,
            "sweep" or "air_strike" => pose.FrontFoot,
            _ => pose.RearHand
        };
        return new Point(fighter.X + local.X * fighter.Facing, fighter.Y + local.Y);
    }

    private static void AssertStroke(RenderFighter before, RenderFighter at, string id)
    {
        Assert.NotNull(at.AttackTrail.Stroke);
        var stroke = at.AttackTrail.Stroke!.Value;
        Assert.Equal(0, stroke.Age);
        Assert.Null(stroke.Contact);
        Assert.True(at.AttackTrail.HasStroke);
        Assert.Equal(StrikingTip(before, id), stroke.Tail);
        Assert.Equal(StrikingTip(at, id), stroke.Tip);
        Assert.NotEqual(stroke.Tail, stroke.Tip);
        var camera = CoordinateTransform.ForViewport(new Size(900, 400), -18, 18, 0, 6);
        Assert.NotNull(AttackTrailRenderer.Sample(in camera, stroke));
        var visual = AttackTrailRenderer.Sample(in camera, stroke)!.Value;
        Assert.Equal(camera.ToScreen(stroke.Tip.X, stroke.Tip.Y), visual.Tip);
        Assert.True(visual.HalfWidth > 0);
        Assert.InRange(visual.HalfWidth, 0, .125 * camera.Scale);
        Assert.InRange(visual.Reach, 0, .22 * camera.Scale);
        Assert.InRange(visual.Opacity, 0, .68);
        Assert.InRange(Math.Sqrt(Math.Pow(visual.Tip.X - visual.Tail.X, 2) +
            Math.Pow(visual.Tip.Y - visual.Tail.Y, 2)), 0, .95 * camera.Scale + 1e-8);
        var zoomed = CoordinateTransform.ForViewport(new Size(900, 400), -18, 18, 0, 6,
            horizontalPan: at.X, zoom: 2.4);
        var enlarged = AttackTrailRenderer.Sample(in zoomed, stroke)!.Value;
        Assert.Equal(zoomed.ToScreen(stroke.Tip.X, stroke.Tip.Y), enlarged.Tip);
        Assert.Equal(visual.HalfWidth / camera.Scale, enlarged.HalfWidth / zoomed.Scale, 8);
        Assert.Equal(visual.Opacity, enlarged.Opacity);
        Assert.Equal(visual.Reach / camera.Scale, enlarged.Reach / zoomed.Scale, 8);

        // Мазок заметно выступает за конечность и содержит сухие
        // волокна по краям, а не один треугольник между суставами.
        var shape = AttackTrailRenderer.CreateBrush(visual);
        double dx = visual.Tip.X - visual.Tail.X, dy = visual.Tip.Y - visual.Tail.Y;
        double length = Math.Sqrt(dx * dx + dy * dy);
        Assert.Contains(shape.Wash, p =>
            (p.X - visual.Tip.X) * dx / length + (p.Y - visual.Tip.Y) * dy / length
            > .90 * visual.Reach);
        Assert.True(shape.Body.Length > 40);
        Assert.Equal(8, shape.Fibers.Length);
        Assert.Equal(4, shape.Flecks.Length);
        Assert.Equal(4, shape.DryGaps.Length);
        var repeat = AttackTrailRenderer.CreateBrush(visual);
        Assert.Equal(shape.Body, repeat.Body);
        Assert.All(shape.Fibers.Concat(shape.Flecks).Concat(shape.DryGaps).Append(shape.Wash).Append(shape.Body),
            contour => Assert.All(contour, p => Assert.True(double.IsFinite(p.X) && double.IsFinite(p.Y))));
        Assert.Equal(at.Facing, stroke.Facing);
        double previousOpacity = visual.Opacity;
        for (int age = 1; age < AttackTrailAnimation.LifetimeFrames; age++)
        {
            var faded = AttackTrailRenderer.Sample(in camera, stroke with { Age = age })!.Value;
            Assert.Equal(visual.Tip, faded.Tip);
            Assert.True(faded.Opacity < previousOpacity);
            previousOpacity = faded.Opacity;
        }
        Assert.Null(AttackTrailRenderer.Sample(in camera,
            stroke with { Age = AttackTrailAnimation.LifetimeFrames }));
    }
}
