using Avalonia;
using Kageyomi.Core;
using Kageyomi.Rendering.Animation;
using Kageyomi.Rendering.Controls;
using Kageyomi.Rendering.Geometry;
using Kageyomi.Rendering.Models;
using Kageyomi.Rendering.Renderers;
using Xunit;

namespace Kageyomi.App.Tests;

[Collection(AvaloniaUiTestCollection.Name)]
public sealed class CoreEffectsIntegrationTests
{
    private static readonly DecisionChoice Wait = DecisionChoice.StartMove("wait");
    private static readonly DecisionChoice Hold = DecisionChoice.Continue();
    private const double Unit = SimulationConstants.UnitsPerWorldUnit;

    private sealed class Match
    {
        private readonly SimulationEngine _engine = new();
        private GameState _state;
        public List<FrameSnapshot> Frames { get; } = new();
        public FrameSnapshot Last => Frames[^1];

        public Match(bool approach = true)
        {
            _state = _engine.CreateInitialState();
            Frames.Add(_engine.CreateSnapshot(_state));
            if (approach)
            {
                var step = DecisionChoice.StartMove("step", MoveDirection.Forward, MoveIntensity.High);
                Play(step, step);
            }
        }

        public bool Ready(PlayerId id) =>
            Last.ActiveDecisionWindow?.GetPrompt(id)?.Reasons.Contains(DecisionReason.Ready) == true;

        private PlayerChoice[] Choices(DecisionChoice first, DecisionChoice second) =>
            _state.PendingDecisionWindow!.Prompts.Select(p => new PlayerChoice(
                p.PlayerId, p.PlayerId == PlayerId.Player1 ? first : second)).ToArray();

        public void Play(DecisionChoice first, DecisionChoice second)
        {
            var result = _engine.ApplyChoicesAndSimulate(_state, Choices(first, second));
            Frames.AddRange(result.FrameSnapshots);
            _state = result.State;
        }

        // Прогноз строится от реального накопленного визуального кадра, а не
        // от искусственных снимков: иначе теряется история мазков и эффектов.
        public RenderFrame[] PlayAndCheckForecast(DecisionChoice first, DecisionChoice second)
        {
            var baseFrame = RenderFrameTimeline.Build(Frames).GetFrame(Last.FrameIndex);
            var prediction = _engine.Predict(new PredictionRequest
            {
                BaseState = _state,
                HypotheticalChoices = Choices(first, second)
            });
            Assert.NotEmpty(prediction.FrameSnapshots);
            Assert.False(prediction.Truncated);
            var forecast = RenderFrameTimeline.Build(prediction.FrameSnapshots, baseFrame);
            var predictedFrames = prediction.FrameSnapshots
                .Select(s => forecast.GetFrame(s.FrameIndex)).ToArray();

            Play(first, second);
            var actual = RenderFrameTimeline.Build(Frames);
            Assert.Equal(Last.FrameIndex, forecast.LastFrameIndex);
            Assert.All(predictedFrames, frame => Assert.Equal(actual.GetFrame(frame.FrameIndex), frame));
            return predictedFrames;
        }

        public void IdleTurn() => Play(Ready(PlayerId.Player1) ? Wait : Hold,
            Ready(PlayerId.Player2) ? Wait : Hold);

        public RenderFrameTimeline Project()
        {
            var timeline = RenderFrameTimeline.Build(Frames);
            var scene = new BattleSceneControl();
            foreach (var snapshot in Frames)
            {
                scene.Snapshot = snapshot;
                Assert.Equal(timeline.GetFrame(snapshot.FrameIndex), scene.Frame);
            }
            return timeline;
        }
    }

    [Theory]
    [InlineData("wait", CombatEventType.Hit, false)]
    [InlineData("wait", CombatEventType.Hit, true)]
    [InlineData("high_block", CombatEventType.Block, false)]
    [InlineData("high_block", CombatEventType.Block, true)]
    [InlineData("quick_strike", CombatEventType.Clash, false)]
    public void RealMeleeEventProducesAnEffectAtContact(string defenderAction, CombatEventType expected, bool mirrored)
    {
        var match = new Match();
        var attack = DecisionChoice.StartMove("quick_strike");
        var defense = DecisionChoice.StartMove(defenderAction);
        int baseIndex = match.Last.FrameIndex;
        var forecast = match.PlayAndCheckForecast(mirrored ? defense : attack, mirrored ? attack : defense);
        AssertForecastEffect(forecast, expected, baseIndex);
        var effect = AssertEffectAndLifetime(match, expected);
        int direction = expected == CombatEventType.Clash ? 0 : mirrored ? -1 : 1;
        Assert.Equal(direction, effect.DirectionX);
        var camera = CoordinateTransform.ForViewport(new Size(1280, 620), -18, 18, 0, 6);
        var visual = ContactEffectRenderer.Sample(camera, effect)!.Value;
        var flash = ContactEffectRenderer.CreateFlash(visual);
        Assert.NotNull(flash);
        Assert.NotEmpty(flash.Paper);
        Assert.Equal(camera.ToScreen(effect.X, effect.Y), visual.Center);
        Assert.NotNull(ContactEffectRenderer.CreateDrop(visual, 0));
        var spark = ContactEffectRenderer.SampleSpark(visual, 0)!.Value;
        int expectedSparkDirection = expected == CombatEventType.Block ? -direction :
            expected == CombatEventType.Clash ? 1 : direction;
        Assert.Equal(expectedSparkDirection, Math.Sign(spark.Tip.X - visual.Center.X));
    }

    [Fact]
    public void RealParryProducesItsOwnEffect()
    {
        var match = new Match();
        // Wait заканчивается за один кадр до контакта апперкота.
        match.Play(DecisionChoice.StartMove("uppercut"), Wait);
        int baseIndex = match.Last.FrameIndex;
        var forecast = match.PlayAndCheckForecast(Hold, DecisionChoice.StartMove("high_block"));
        AssertForecastEffect(forecast, CombatEventType.Parry, baseIndex);
        var effect = AssertEffectAndLifetime(match, CombatEventType.Parry);
        var camera = CoordinateTransform.ForViewport(new Size(1280, 620), -18, 18, 0, 6);
        var visual = ContactEffectRenderer.Sample(camera, effect)!.Value;
        Assert.NotNull(ContactEffectRenderer.CreateFlash(visual));
        Assert.True(ContactEffectRenderer.CreateDrop(visual, 0)!.Center.Y < visual.Center.Y);
        var source = match.Frames.First(f => f.Events.Any(e => e.Type == CombatEventType.Parry));
        Assert.Equal(PlayerId.Player2, effect.ActorId);
        var timeline = match.Project();
        for (int age = 0; age < RenderCombatEffect.ParryFlashFrames; age++)
        {
            var frame = timeline.GetFrame(source.FrameIndex + age);
            Assert.True(frame.Player2.ParryGuard);
            Assert.Equal(FighterPoseKind.Block, frame.Player2.Pose);
            Assert.False(frame.Player1.ParryGuard);
            var original = Assert.Single(match.Frames, f => f.FrameIndex == frame.FrameIndex);
            Assert.Equal(original.Player2.Position.X / Unit, frame.Player2.X, 8);
            Assert.Equal(original.Player2.Position.Y / Unit, frame.Player2.Y, 8);
        }
        Assert.False(timeline.GetFrame(source.FrameIndex + RenderCombatEffect.ParryFlashFrames).Player2.ParryGuard);
    }

    [Fact]
    public void RealBurstUsesTorsoAnchorAndDoesNotRestartOnNextDecision()
    {
        var match = new Match();
        match.Play(DecisionChoice.StartMove("quick_strike"), Wait);
        Assert.True(match.Last.Player2.BurstAvailable);
        int baseIndex = match.Last.FrameIndex;
        var forecast = match.PlayAndCheckForecast(Hold, DecisionChoice.Burst());
        AssertForecastEffect(forecast, CombatEventType.Burst, baseIndex);
        // Старое попадание остаётся в проекции для правильной истории,
        // но не рисуется второй раз поверх живой сцены.
        var first = forecast[0];
        var inherited = Assert.Single(first.CombatEffects!, e => e.Type == CombatEventType.Hit);
        Assert.True(FrameEffectsRenderer.ShouldDrawCombatEffect(in inherited, first.FrameIndex, null));
        Assert.False(FrameEffectsRenderer.ShouldDrawCombatEffect(in inherited, first.FrameIndex, baseIndex));
        var effect = AssertEffectAndLifetime(match, CombatEventType.Burst);
        var camera = CoordinateTransform.ForViewport(new Size(1280, 620), -18, 18, 0, 6);
        var visual = CombatEffectRenderer.Sample(camera, effect)!.Value;
        var ring = CombatEffectRenderer.CreateBurst(visual, camera.Scale);
        Assert.NotEqual(ring.Spine[0], ring.Spine[^1]);
    }

    private static void AssertForecastEffect(IEnumerable<RenderFrame> frames,
        CombatEventType type, int baseIndex)
    {
        Assert.Contains(frames, frame => frame.CombatEffects?.Any(effect =>
            effect.Type == type &&
            FrameEffectsRenderer.ShouldDrawCombatEffect(in effect, frame.FrameIndex, baseIndex)) == true);
    }

    [Fact]
    public void ForecastOfRealDodgeUsesDefensePoseAndActualMovement()
    {
        var match = new Match(approach: false);
        double startX = match.Last.Player1.Position.X / Unit;
        var frames = match.PlayAndCheckForecast(
            DecisionChoice.StartMove("dodge", MoveDirection.Backward), Wait);

        Assert.Contains(frames, frame => frame.Player1.X < startX &&
            frame.Player1.Pose == FighterPoseKind.Block && frame.Player1.ResolvedPose is not null);
    }

    private static RenderCombatEffect AssertEffectAndLifetime(Match match, CombatEventType type)
    {
        var source = match.Frames.First(f => f.Events.Any(e => e.Type == type));
        var combatEvent = Assert.Single(source.Events, e => e.Type == type);
        var initial = Assert.Single(RenderFrameAdapter.FromSnapshot(source).CombatEffects!,
            e => e.Type == type);
        var position = combatEvent.Position!.Value;
        Assert.Equal(position.X / Unit, initial.X, 8);
        Assert.Equal(position.Y / Unit + (type == CombatEventType.Burst ? 1 : 0), initial.Y, 8);
        Assert.Equal(0, initial.Age);
        int end = source.FrameIndex + initial.DurationFrames;
        while (match.Last.FrameIndex < end)
            match.IdleTurn();

        var timeline = match.Project();
        for (int i = source.FrameIndex; i < end; i++)
        {
            var frame = timeline.GetFrame(i);
            var effect = Assert.Single(frame.CombatEffects!, e => e.Type == type);
            Assert.Equal(initial with { Age = i - source.FrameIndex }, effect);
        }
        var expired = timeline.GetFrame(end).CombatEffects;
        Assert.True(expired is null || expired.All(e => e.Type != type));
        return initial;
    }

    [Fact]
    public void EarnedEnergyWaveFollowsCoreThroughFlightAndRemoval()
    {
        var match = new Match();
        bool retreated = false, fired = false, observed = false, forecastProjectile = false;
        while (!observed || match.Last.Projectiles.Count != 0)
        {
            var before = match.Last;
            Assert.True(before.FrameIndex < SimulationConstants.FramesPerSecond * 12);
            DecisionChoice first = Hold;
            if (match.Ready(PlayerId.Player1))
            {
                if (fired)
                    first = Wait;
                else if (before.Player1.SuperMeter == SimulationConstants.MaxSuperMeter)
                {
                    if (!retreated)
                    {
                        first = DecisionChoice.StartMove("dash", MoveDirection.Backward, MoveIntensity.High);
                        retreated = true;
                    }
                    else
                    {
                        first = DecisionChoice.StartMove("energy_wave");
                        fired = true;
                    }
                }
                else if (Math.Abs(before.Player2.Position.X - before.Player1.Position.X) > Unit)
                    first = DecisionChoice.StartMove("step", MoveDirection.Forward, MoveIntensity.High);
                else
                    first = DecisionChoice.StartMove("quick_strike");
            }
            var second = match.Ready(PlayerId.Player2) ? Wait : Hold;
            if (fired)
            {
                var forecast = match.PlayAndCheckForecast(first, second);
                forecastProjectile |= forecast.Any(frame => frame.Projectiles is { Count: > 0 });
            }
            else
                match.Play(first, second);

            observed |= match.Frames.Skip(before.FrameIndex + 1).Any(f => f.Projectiles.Count > 0);
        }

        Assert.True(forecastProjectile);
        var timeline = match.Project();
        var flight = match.Frames.Where(f => f.Projectiles.Count > 0).ToArray();
        Assert.True(flight.Length >= 2);
        Assert.Equal(0, flight[0].Player1.SuperMeter);
        foreach (var snapshot in flight)
        {
            var source = Assert.Single(snapshot.Projectiles);
            var visual = Assert.Single(timeline.GetFrame(snapshot.FrameIndex).Projectiles!);
            Assert.Equal(source.Id, visual.Id);
            Assert.Equal(source.OwnerId, visual.OwnerId);
            Assert.Equal(source.Position.X / Unit, visual.X, 8);
            Assert.Equal(source.Position.Y / Unit, visual.Y, 8);
            Assert.Equal(source.WorldHitbox.Width / Unit, visual.HitboxWidth, 8);
            Assert.Equal(source.WorldHitbox.Height / Unit, visual.HitboxHeight, 8);
            var camera = CoordinateTransform.ForViewport(new Size(1280, 620), -18, 18, 0, 6);
            var wave = ProjectileRenderer.Sample(camera, visual)!.Value;
            Assert.NotEmpty(ProjectileRenderer.CreateBrush(wave).Body);
        }
        Assert.NotEqual(flight[0].Projectiles[0].Position, flight[^1].Projectiles[0].Position);
        Assert.Null(timeline.GetFrame(flight[0].FrameIndex - 1).Projectiles);
        Assert.Null(timeline.GetFrame(flight[^1].FrameIndex + 1).Projectiles);
    }

    [Theory]
    [InlineData(1280, 620)]
    [InlineData(340, 800)]
    public void CameraKeepsBothFightersVisibleThroughActualRetreatAndJump(double width, double height)
    {
        var match = new Match(approach: false);
        var retreat = DecisionChoice.StartMove("dash", MoveDirection.Backward, MoveIntensity.High);
        for (int i = 0; i < 3; i++)
            match.Play(retreat, retreat);
        var jump = DecisionChoice.StartMove("jump", MoveDirection.Neutral, MoveIntensity.High);
        match.Play(jump, jump);
        while (!match.Last.Player1.Grounded || !match.Last.Player2.Grounded)
        {
            Assert.True(match.Last.FrameIndex < SimulationConstants.FramesPerSecond * 3);
            match.IdleTurn();
        }
        var size = new Size(width, height);
        var scene = new BattleSceneControl { Snapshot = match.Frames[0] };
        scene.Measure(size);
        scene.Arrange(new Rect(size));
        var initialScale = scene.Camera.Scale;
        Assert.Contains(match.Frames, f => !f.Player1.Grounded);
        double smallestScale = initialScale;
        foreach (var snapshot in match.Frames)
        {
            scene.Snapshot = snapshot;
            smallestScale = Math.Min(smallestScale, scene.Camera.Scale);
            foreach (var fighter in new[] { scene.Frame.Player1, scene.Frame.Player2 })
            {
                Assert.InRange(scene.Camera.ToScreen(fighter.X - AutomaticCamera.SafetySideMargin, fighter.Y).X,
                    -1e-7, width + 1e-7);
                Assert.InRange(scene.Camera.ToScreen(fighter.X + AutomaticCamera.SafetySideMargin, fighter.Y).X,
                    -1e-7, width + 1e-7);
                Assert.InRange(scene.Camera.ToScreen(fighter.X, fighter.Y + AutomaticCamera.PoseHeight(fighter)).Y,
                    height * AutomaticCamera.SafetyTopFraction - 1e-7, height);
            }
        }
        Assert.True(smallestScale < initialScale);
    }
}
