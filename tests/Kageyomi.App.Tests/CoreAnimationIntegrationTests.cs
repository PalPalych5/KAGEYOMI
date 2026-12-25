using Kageyomi.Core;
using Kageyomi.Rendering.Animation;
using Kageyomi.Rendering.Controls;
using Kageyomi.Rendering.Models;
using Xunit;

namespace Kageyomi.App.Tests;

[Collection(AvaloniaUiTestCollection.Name)]
public sealed class CoreAnimationIntegrationTests
{
    private static readonly DefaultActionCatalog Catalog = new();

    // Оба игрока сближаются из стандартных точек появления.
    // Никакой подмены координат, шкал, снимков или окон решений.
    private sealed class Match
    {
        private readonly SimulationEngine _engine = new(Catalog);
        private GameState _state;
        public List<FrameSnapshot> Frames { get; } = new();
        public FrameSnapshot Last => Frames[^1];

        public Match(int limit = SimulationConstants.DefaultMatchTimeLimitFrames)
        {
            _state = _engine.CreateInitialState(limit);
            Frames.Add(_engine.CreateSnapshot(_state));
            var step = DecisionChoice.StartMove("step", MoveDirection.Forward, MoveIntensity.High);
            Play(step, step);
        }

        public void Play(DecisionChoice first, DecisionChoice second)
        {
            var window = _state.PendingDecisionWindow!;
            var choices = window.Prompts.Select(p => new PlayerChoice(p.PlayerId,
                p.PlayerId == PlayerId.Player1 ? first : second)).ToArray();
            var result = _engine.ApplyChoicesAndSimulate(_state, choices);
            Frames.AddRange(result.FrameSnapshots);
            _state = result.State;
        }

        public RenderFrameTimeline Project()
        {
            var timeline = RenderFrameTimeline.Build(Frames);
            var scene = new BattleSceneControl();
            foreach (var snapshot in Frames)
            {
                scene.Snapshot = snapshot;
                Assert.Equal(scene.Frame, timeline.GetFrame(snapshot.FrameIndex));
            }
            return timeline;
        }
    }

    private static SkeletonPose Pose(RenderFighter fighter)
    {
        Assert.NotNull(fighter.ResolvedPose);
        return FighterAnimationResolver.ResolvePose(in fighter);
    }

    [Fact]
    public void StrikeIntoBurstUsesActualContactAndRecoveryAcrossWindows()
    {
        var match = new Match();
        match.Play(DecisionChoice.StartMove("quick_strike"), DecisionChoice.StartMove("wait"));
        var hit = match.Last;
        Assert.Equal(FighterAnimationState.Hitstun, hit.Player2.AnimationState);
        Assert.True(hit.Player2.BurstAvailable);
        match.Play(DecisionChoice.Continue(), DecisionChoice.Burst());
        var contact = match.Last;
        Assert.Equal(FighterAnimationState.Hitstun, contact.Player1.AnimationState);
        var burst = DefaultActionCatalog.BurstAction;
        Assert.Equal(burst.StartupFrames + 1, contact.Player2.MoveFrame);
        Assert.Equal(FighterAnimationState.Burst, contact.Player2.AnimationState);
        match.Play(DecisionChoice.Continue(), DecisionChoice.Continue());
        var timeline = match.Project();
        var strike = timeline.GetFrame(hit.FrameIndex);
        Assert.Equal(FighterPoseKind.Attack, strike.Player1.Pose);
        Assert.Equal(FighterPoseKind.Hitstun, strike.Player2.Pose);
        var defender = timeline.GetFrame(contact.FrameIndex).Player2;
        Assert.Equal(FighterPoseKind.Block, defender.Pose);
        var release = Pose(defender);
        Assert.True(release.FrontHand.X > release.Shoulder.X + .6);
        Assert.True(release.RearHand.X < release.Shoulder.X - .6);
        Assert.NotEqual(release, Pose(timeline.GetFrame(contact.FrameIndex - 1).Player2));
        int endActive = hit.FrameIndex + burst.StartupFrames + burst.ActiveFrames;
        Assert.Equal(release, Pose(timeline.GetFrame(endActive).Player2));
        Assert.NotEqual(release, Pose(timeline.GetFrame(endActive + 1).Player2));
        Assert.Equal(MovePhase.Recovery, match.Last.Player2.MovePhase);
    }

    [Theory]
    [InlineData("low_block", true)]
    [InlineData("high_block", false)]
    public void GuardHeightSurvivesContactUntilBlockstunEnds(string action, bool low)
    {
        var match = new Match();
        match.Play(DecisionChoice.StartMove("quick_strike"), DecisionChoice.StartMove(action));
        var timeline = match.Project();
        var blocked = match.Frames.Where(f => f.Player2.AnimationState == FighterAnimationState.Blockstun).ToList();
        Assert.NotEmpty(blocked);
        foreach (var snapshot in blocked)
        {
            var guard = Pose(timeline.GetFrame(snapshot.FrameIndex).Player2);
            Assert.Equal(low, guard.FrontHand.Y < guard.Shoulder.Y);
        }
        Assert.Equal(FighterAnimationState.Idle, match.Last.Player2.AnimationState);
        Assert.False(timeline.GetFrame(match.Last.FrameIndex).Player2.LowGuard);
    }

    [Theory]
    [InlineData("getup", FighterAnimationState.Getup)]
    [InlineData("tech_roll", FighterAnimationState.TechRoll)]
    public void SweepThroughHighGuardLeadsToWakeup(string action, FighterAnimationState expected)
    {
        var match = new Match();
        match.Play(DecisionChoice.StartMove("sweep"), DecisionChoice.StartMove("high_block"));
        var fall = match.Last;
        Assert.Equal(FighterAnimationState.Knockdown, fall.Player2.AnimationState);
        Assert.False(fall.Player2.Grounded);
        var wait = DecisionChoice.StartMove("wait");
        while (match.Last.Player2.KnockdownFrames > 0)
        {
            Assert.True(match.Last.FrameIndex - fall.FrameIndex < SimulationConstants.FramesPerSecond * 2);
            match.Play(wait, DecisionChoice.Continue());
        }
        var down = match.Last;
        Assert.True(down.Player2.Grounded);
        match.Play(wait, DecisionChoice.StartMove(action,
            action == "tech_roll" ? MoveDirection.Backward : MoveDirection.Neutral));
        var timeline = match.Project();
        var rising = match.Frames[down.FrameIndex + 1];
        Assert.Equal(expected, rising.Player2.AnimationState);
        var fallenPose = Pose(timeline.GetFrame(down.FrameIndex).Player2);
        var landing = match.Frames.First(f => f.FrameIndex > fall.FrameIndex && f.Player2.Grounded);
        var landingFrame = timeline.GetFrame(landing.FrameIndex).Player2;
        Assert.Equal(0, timeline.GetFrame(fall.FrameIndex).Player2.KnockdownGroundedFrames);
        Assert.Equal(1, landingFrame.KnockdownGroundedFrames);
        Assert.Equal(6, timeline.GetFrame(down.FrameIndex).Player2.KnockdownGroundedFrames);
        var landingPose = Pose(landingFrame);
        Assert.NotEqual(landingPose, Pose(timeline.GetFrame(fall.FrameIndex).Player2));
        Assert.NotEqual(fallenPose, landingPose);
        Assert.NotEqual(fallenPose, Pose(timeline.GetFrame(rising.FrameIndex).Player2));
    }

    [Theory]
    [InlineData("heavy_strike", FighterAnimationState.Hitstun)]
    [InlineData("uppercut", FighterAnimationState.Hitstun)]
    [InlineData("grab", FighterAnimationState.Knockdown)]
    public void FirstActiveFrameShowsContactEvenForSingleFrameGrab(string id, FighterAnimationState reaction)
    {
        var match = new Match();
        var wait = DecisionChoice.StartMove("wait");
        match.Play(DecisionChoice.StartMove(id), wait);
        // Wait короче замаха тяжёлого удара и апперкота.
        if (match.Last.Player2.AnimationState == FighterAnimationState.Idle)
            match.Play(DecisionChoice.Continue(), wait);
        var hit = match.Last;
        Assert.Equal(reaction, hit.Player2.AnimationState);
        Assert.Equal(Catalog.GetById(id)!.StartupFrames + 1, hit.Player1.MoveFrame);
        var timeline = match.Project();
        var contact = timeline.GetFrame(hit.FrameIndex);
        Assert.Equal(FighterPoseKind.Attack, contact.Player1.Pose);
        Assert.NotEqual(Pose(timeline.GetFrame(hit.FrameIndex - 1).Player1), Pose(contact.Player1));
        Assert.NotNull(contact.Player2.ResolvedPose);
    }

    [Fact]
    public void AirStrikeMeetsAirBlockAfterSimultaneousJump()
    {
        var match = new Match();
        var jump = DecisionChoice.StartMove("jump", MoveDirection.Neutral, MoveIntensity.High);
        match.Play(jump, jump);
        Assert.False(match.Last.Player1.Grounded);
        Assert.False(match.Last.Player2.Grounded);
        match.Play(DecisionChoice.StartMove("air_strike"), DecisionChoice.StartMove("air_block"));
        var hit = match.Frames.First(f => f.Player2.AnimationState == FighterAnimationState.Blockstun);
        var timeline = match.Project();
        var contact = timeline.GetFrame(hit.FrameIndex);
        Assert.Equal(FighterPoseKind.Attack, contact.Player1.Pose);
        Assert.Equal(FighterPoseKind.Block, timeline.GetFrame(hit.FrameIndex - 1).Player2.Pose);
        Assert.Equal(FighterPoseKind.Hitstun, contact.Player2.Pose);
        Assert.True(contact.Player2.Y > 0);
        Assert.NotNull(contact.Player2.ResolvedPose);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void RepeatedStrikesLeadToEarnedSuperOrKnockout(bool useSuper)
    {
        var match = new Match();
        // Набираем шкалу попаданиями. После отбрасывания снова идём вперёд.
        while (match.Last.MatchStatus != MatchStatus.Finished)
        {
            var f = match.Last;
            Assert.True(f.FrameIndex < SimulationConstants.FramesPerSecond * 12);
            bool Ready(PlayerId id) =>
                f.ActiveDecisionWindow?.GetPrompt(id)?.Reasons.Contains(DecisionReason.Ready) == true;
            DecisionChoice first = DecisionChoice.Continue();
            if (Ready(PlayerId.Player1))
            {
                if (useSuper && f.Player1.SuperMeter == SimulationConstants.MaxSuperMeter)
                    first = DecisionChoice.StartMove("energy_wave");
                else if (Math.Abs(f.Player2.Position.X - f.Player1.Position.X) > SimulationConstants.UnitsPerWorldUnit)
                    first = DecisionChoice.StartMove("step", MoveDirection.Forward, MoveIntensity.High);
                else
                    first = DecisionChoice.StartMove("quick_strike");
            }
            match.Play(first, Ready(PlayerId.Player2) ? DecisionChoice.StartMove("wait") : DecisionChoice.Continue());
            if (useSuper && match.Frames.Skip(f.FrameIndex + 1)
                .Any(frame => frame.Events.Any(e => e.Type == CombatEventType.ProjectileSpawned)))
                break;
        }

        var timeline = match.Project();
        if (useSuper)
        {
            var spawn = Assert.Single(match.Frames, f =>
                f.Events.Any(e => e.Type == CombatEventType.ProjectileSpawned));
            Assert.Equal(0, spawn.Player1.SuperMeter);
            var shot = timeline.GetFrame(spawn.FrameIndex).Player1;
            Assert.Equal(FighterPoseKind.Attack, shot.Pose);
            Assert.NotEqual(Pose(timeline.GetFrame(spawn.FrameIndex - 1).Player1), Pose(shot));
        }
        else
        {
            Assert.Equal(MatchOutcome.Knockout(PlayerId.Player1), match.Last.Outcome);
            var end = timeline.GetFrame(match.Last.FrameIndex);
            var loser = Pose(end.Player2);
            Assert.True(Math.Abs(loser.Shoulder.Y - loser.Hip.Y) < .20);
            var winner = Pose(end.Player1);
            Assert.True(winner.FrontHand.Y > winner.Shoulder.Y);
        }
    }

    [Fact]
    public void TimeoutOnContactShowsResultInsteadOfAttackAndStun()
    {
        int limit = Catalog.GetById("step")!.TotalFrames + Catalog.GetById("quick_strike")!.StartupFrames + 1;
        var match = new Match(limit);
        match.Play(DecisionChoice.StartMove("quick_strike"), DecisionChoice.StartMove("wait"));
        var end = match.Last;
        Assert.Equal(MatchStatus.Finished, end.MatchStatus);
        Assert.Equal(MatchOutcome.TimeoutWin(PlayerId.Player1), end.Outcome);
        Assert.Equal(FighterAnimationState.Victory, end.Player1.AnimationState);
        Assert.Equal(FighterAnimationState.Defeat, end.Player2.AnimationState);
        var final = match.Project().GetFrame(end.FrameIndex);
        var win = Pose(final.Player1);
        var loss = Pose(final.Player2);
        Assert.True(win.FrontHand.Y > win.Shoulder.Y);
        Assert.True(loss.FrontHand.Y < loss.Shoulder.Y);
    }
}
