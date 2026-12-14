using System;
using Xunit;
using YomiLite.App.Views.MainMenu;

namespace YomiLite.App.Tests;

public sealed class MainMenuAnimationTests
{
    [Fact]
    public void ClockClampsLargeDeltaAndRespectsPause()
    {
        var clock = new MainMenuAnimationClock();
        Assert.Equal(0.0, clock.TotalSeconds);

        var applied = clock.Advance(5.0);
        Assert.Equal(MainMenuAnimationClock.MaxDeltaSeconds, applied, 6);
        Assert.Equal(MainMenuAnimationClock.MaxDeltaSeconds, clock.TotalSeconds, 6);

        clock.Pause();
        Assert.Equal(0.0, clock.Advance(0.016));
        Assert.Equal(MainMenuAnimationClock.MaxDeltaSeconds, clock.TotalSeconds, 6);

        clock.Resume();
        Assert.True(clock.Advance(0.016) > 0.0);
        clock.Reset();
        Assert.Equal(0.0, clock.TotalSeconds);
    }

    [Fact]
    public void ClockIsFrameRateIndependentForSmallSteps()
    {
        var c60 = new MainMenuAnimationClock();
        var c120 = new MainMenuAnimationClock();

        for (var i = 0; i < 60; i++) c60.Advance(1.0 / 60.0);
        for (var i = 0; i < 120; i++) c120.Advance(1.0 / 120.0);

        Assert.InRange(Math.Abs(c60.TotalSeconds - c120.TotalSeconds), 0.0, 0.0001);
    }

    [Fact]
    public void WindAndBranchSwayAreSmoothAndBounded()
    {
        var cfg = MainMenuAnimationConfig.Default;
        for (var t = 0.0; t < 60.0; t += 0.25)
        {
            var wind = MainMenuAnimationClock.EvaluateWind(t, cfg);
            var sway = MainMenuAnimationClock.EvaluateBranchSway(t);
            Assert.True(double.IsFinite(wind));
            Assert.True(Math.Abs(wind - cfg.WindBaseSpeed) <= cfg.WindGustAmplitude + 0.001);
            Assert.True(Math.Abs(sway) <= 1.001);
        }
    }

    [Fact]
    public void PetalSystemInitializesWithVarietyAndWrapsCleanly()
    {
        var cfg = MainMenuAnimationConfig.Default;
        var sys = new SakuraPetalSystem(cfg, seed: 42);
        var petals = sys.Petals;
        Assert.Equal(cfg.PetalCount, petals.Length);

        var minSize = float.MaxValue;
        var maxSize = float.MinValue;
        var minSpeed = float.MaxValue;
        var maxSpeed = float.MinValue;
        for (var i = 0; i < petals.Length; i++)
        {
            Assert.InRange(petals[i].SpriteIndex, 0, SakuraPetalSystem.SpriteCount - 1);
            Assert.InRange(petals[i].Y, -30f, SakuraPetalSystem.CanvasHeight + 30f);
            minSize = Math.Min(minSize, petals[i].Size);
            maxSize = Math.Max(maxSize, petals[i].Size);
            minSpeed = Math.Min(minSpeed, petals[i].FallSpeed);
            maxSpeed = Math.Max(maxSpeed, petals[i].FallSpeed);
        }
        Assert.True(maxSize > minSize + 4f);
        Assert.True(maxSpeed > minSpeed + 6f);

        // Длительная симуляция: нет NaN и все лепестки остаются в разумных границах.
        for (var i = 0; i < 600; i++)
            sys.Update(1.0 / 30.0, i / 30.0);

        foreach (ref readonly var p in sys.Petals)
        {
            Assert.True(float.IsFinite(p.X) && float.IsFinite(p.Y) && float.IsFinite(p.Angle));
            Assert.InRange(p.Y, -250f, SakuraPetalSystem.CanvasHeight + 120f);
        }
    }

    [Fact]
    public void DisabledConfigTurnsOffEveryEffect()
    {
        var d = MainMenuAnimationConfig.Disabled;
        Assert.False(d.AnimationsEnabled);
        Assert.False(d.EnableClouds);
        Assert.False(d.EnableMist);
        Assert.False(d.EnableWaterfalls);
        Assert.False(d.EnableLake);
        Assert.False(d.EnableLantern);
        Assert.False(d.EnableSakuraBranches);
        Assert.False(d.EnableSakuraPetals);
    }

    [Fact]
    public void ClockResumeAfterLongBattleDoesNotJumpTime()
    {
        var clock = new MainMenuAnimationClock();
        clock.Advance(0.016);
        var before = clock.TotalSeconds;

        clock.Pause();
        // Имитация длительного боя (10 минут)
        Assert.Equal(0.0, clock.Advance(600.0));
        clock.Resume();

        var after = clock.Advance(600.0);
        Assert.Equal(MainMenuAnimationClock.MaxDeltaSeconds, after, 6);
        Assert.Equal(before + MainMenuAnimationClock.MaxDeltaSeconds, clock.TotalSeconds, 6);
    }

    [Fact]
    public void EffectIsolationPresetsEnableOnlyExpectedEffects()
    {
        var staticOnly = MainMenuAnimationConfig.StaticOnly;
        Assert.True(staticOnly.AnimationsEnabled);
        Assert.False(staticOnly.EnableClouds || staticOnly.EnableMist || staticOnly.EnableWaterfalls
            || staticOnly.EnableLake || staticOnly.EnableLantern || staticOnly.EnableSakuraBranches
            || staticOnly.EnableSakuraPetals);

        var wf = MainMenuAnimationConfig.WaterfallsOnly;
        Assert.True(wf.EnableWaterfalls);
        Assert.False(wf.EnableClouds || wf.EnableMist || wf.EnableLake || wf.EnableLantern
            || wf.EnableSakuraBranches || wf.EnableSakuraPetals);

        var lake = MainMenuAnimationConfig.LakeOnly;
        Assert.True(lake.EnableLake);
        Assert.False(lake.EnableClouds || lake.EnableMist || lake.EnableWaterfalls || lake.EnableLantern
            || lake.EnableSakuraBranches || lake.EnableSakuraPetals);

        var branches = MainMenuAnimationConfig.BranchesOnly;
        Assert.True(branches.EnableSakuraBranches);
        Assert.False(branches.EnableClouds || branches.EnableMist || branches.EnableWaterfalls
            || branches.EnableLake || branches.EnableLantern || branches.EnableSakuraPetals);

        var lantern = MainMenuAnimationConfig.LanternOnly;
        Assert.True(lantern.EnableLantern);
        Assert.False(lantern.EnableClouds || lantern.EnableMist || lantern.EnableWaterfalls
            || lantern.EnableLake || lantern.EnableSakuraBranches || lantern.EnableSakuraPetals);
    }
}
