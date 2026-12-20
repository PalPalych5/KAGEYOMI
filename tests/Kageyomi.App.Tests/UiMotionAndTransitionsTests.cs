using Kageyomi.App.ViewModels;
using Kageyomi.App.Views;
using Kageyomi.App.Views.Ui;
using Xunit;

namespace Kageyomi.App.Tests;

public sealed class UiMotionAndTransitionsTests
{
    [Theory]
    [InlineData(AppScreen.MainMenu, AppScreen.MainMenu, ScreenTransitionKind.None)]
    [InlineData(AppScreen.Battle, AppScreen.Battle, ScreenTransitionKind.None)]
    [InlineData(AppScreen.MainMenu, AppScreen.LocalSetup, ScreenTransitionKind.WashiVeil)]
    [InlineData(AppScreen.LocalSetup, AppScreen.MainMenu, ScreenTransitionKind.WashiVeil)]
    [InlineData(AppScreen.MainMenu, AppScreen.LanHost, ScreenTransitionKind.WashiVeil)]
    [InlineData(AppScreen.MainMenu, AppScreen.LanJoin, ScreenTransitionKind.WashiVeil)]
    [InlineData(AppScreen.MainMenu, AppScreen.HowToPlay, ScreenTransitionKind.WashiVeil)]
    [InlineData(AppScreen.Results, AppScreen.MainMenu, ScreenTransitionKind.WashiVeil)]
    [InlineData(AppScreen.LocalSetup, AppScreen.Battle, ScreenTransitionKind.InkCurtain)]
    [InlineData(AppScreen.TrainingSetup, AppScreen.Battle, ScreenTransitionKind.InkCurtain)]
    [InlineData(AppScreen.MainMenu, AppScreen.Battle, ScreenTransitionKind.InkCurtain)]
    [InlineData(AppScreen.Battle, AppScreen.MainMenu, ScreenTransitionKind.InkCurtain)]
    [InlineData(AppScreen.Battle, AppScreen.Results, ScreenTransitionKind.InkToWashi)]
    [InlineData(AppScreen.Results, AppScreen.Battle, ScreenTransitionKind.InkToWashi)]
    public void ResolveScreenTransitionMatchesContext(
        AppScreen from,
        AppScreen to,
        ScreenTransitionKind expected)
    {
        Assert.Equal(expected, UiMotion.ResolveScreenTransition(from, to));
    }

    [Fact]
    public void TransitionTokenSourceCancelsPreviousGenerationOnRapidSwitch()
    {
        using var source = new UiMotion.TransitionTokenSource();

        var (gen1, token1) = source.Begin();
        Assert.True(source.IsCurrent(gen1));
        Assert.False(token1.IsCancellationRequested);

        var (gen2, token2) = source.Begin();
        Assert.True(token1.IsCancellationRequested);
        Assert.False(source.IsCurrent(gen1));
        Assert.True(source.IsCurrent(gen2));
        Assert.False(token2.IsCancellationRequested);

        source.Cancel();
        Assert.True(token2.IsCancellationRequested);
        Assert.False(source.IsCurrent(gen2));
    }

    [Fact]
    public void TransitionTokenSourceAfterDisposeReturnsCanceledToken()
    {
        var source = new UiMotion.TransitionTokenSource();
        source.Dispose();

        var (gen, token) = source.Begin();
        Assert.True(token.IsCancellationRequested);
        Assert.False(source.IsCurrent(gen));
    }

    [Theory]
    [InlineData(InkGauge.Health, false, true, 100, 60, 100, true)]
    [InlineData(InkGauge.Health, true, false, 100, 60, 100, true)]
    [InlineData(InkGauge.Cancel, true, true, 2, 1, 3, true)]
    [InlineData(InkGauge.Air, true, true, 1, 0, 2, true)]
    [InlineData(InkGauge.Health, true, true, 25, 100, 100, true)]
    [InlineData(InkGauge.Health, true, true, 80, 80, 100, true)]
    [InlineData(InkGauge.Health, true, true, 100, 65, 100, false)]
    [InlineData(InkGauge.Burst, true, true, 0, 50, 100, false)]
    [InlineData(InkGauge.Super, true, true, 20, 45, 100, false)]
    public void InkMeterSnapLogicHandlesResetAndDiscreteGauges(
        InkGauge gauge,
        bool isAttached,
        bool hasPrevious,
        double previous,
        double target,
        double maximum,
        bool expectedSnap)
    {
        Assert.Equal(expectedSnap, InkMeter.ShouldSnapImmediately(gauge, isAttached, hasPrevious, previous, target, maximum));
    }

    [Fact]
    public void BuildPerfSampleComputesFpsPercentilesAndDroppedFrames()
    {
        var freq = System.Diagnostics.Stopwatch.Frequency;
        long t0 = 1_000_000;
        long first = t0 + (long)(freq * 0.012); // 12 ms first frame latency
        long last = first + (long)(freq * 0.250); // 250 ms total duration
        var deltas = new System.Collections.Generic.List<double> { 16.0, 16.5, 17.0, 28.0, 16.2 };

        var sample = UiMotion.BuildPerfSample("Screen:WashiVeil", 6, first, last, t0, deltas);

        Assert.Equal(6, sample.FrameCount);
        Assert.InRange(sample.Fps, 19.5, 20.5);
        Assert.InRange(sample.FirstFrameLatencyMs, 11.5, 12.5);
        Assert.Equal(1, sample.DroppedFrames);
        Assert.Equal(28.0, sample.MaxFrameMs, 3);
    }

    [Fact]
    public void SmoothScrollStateAccumulatesImpulsesAndClampsToBounds()
    {
        var state = new SmoothScrollState();
        state.AddWheelImpulse(-1.0, 600.0, 0.0, 400.0);
        Assert.True(state.IsAnimating);
        var firstTarget = state.TargetY;
        Assert.InRange(firstTarget, 72.0, 128.0);

        state.AddWheelImpulse(-2.0, 600.0, 10.0, 400.0);
        Assert.True(state.TargetY > firstTarget);

        state.AddWheelImpulse(-10.0, 600.0, 50.0, 400.0);
        Assert.Equal(400.0, state.TargetY);
    }

    [Fact]
    public void SmoothScrollStateReversesDirectionImmediatelyFromCurrentPosition()
    {
        var state = new SmoothScrollState();
        state.AddWheelImpulse(-3.0, 600.0, 0.0, 800.0);
        var initialTarget = state.TargetY;
        Assert.True(initialTarget > 200.0);

        // Продвигаемся чуть вниз, затем резко крутим вверх.
        state.Step(0.016);
        var currentBeforeReverse = state.CurrentY;
        state.AddWheelImpulse(1.0, 600.0, currentBeforeReverse, 800.0);

        Assert.True(state.TargetY < currentBeforeReverse);
    }

    [Theory]
    [InlineData(-0.25, 10.0, true)]
    [InlineData(0.5, 12.0, true)]
    [InlineData(-1.35, 16.0, true)]
    [InlineData(-1.0, 120.0, false)]
    [InlineData(2.0, 50.0, false)]
    public void SmoothScrollDetectsTouchpadVsMouseWheel(double deltaY, double dtMs, bool expectedTouchpad)
    {
        Assert.Equal(expectedTouchpad, SmoothScrollState.IsLikelyTouchpadDelta(deltaY, dtMs));
    }

    [Fact]
    public void SmoothScrollStateCancelsAndSettlesCleanly()
    {
        var state = new SmoothScrollState();
        state.AddWheelImpulse(-1.0, 600.0, 0.0, 500.0);
        Assert.True(state.IsAnimating);

        state.Cancel(123.0);
        Assert.False(state.IsAnimating);
        Assert.Equal(123.0, state.CurrentY);
        Assert.Equal(123.0, state.TargetY);
    }
}
