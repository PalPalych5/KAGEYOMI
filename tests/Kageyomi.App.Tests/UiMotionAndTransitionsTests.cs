using System;
using System.IO;
using System.Linq;
using System.Xml.Linq;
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

    [Fact]
    public void BattleActionTileTemplateHasHitTestableRootAndNonInterceptingLayers()
    {
        var repoRoot = FindRepoRoot();
        var path = Path.Combine(repoRoot, "src", "Kageyomi.App", "Views", "BattleResources.axaml");
        var doc = XDocument.Load(path);
        XNamespace ns = "https://github.com/avaloniaui";
        XNamespace x = "http://schemas.microsoft.com/winfx/2006/xaml";

        var tileTheme = doc.Descendants(ns + "ControlTheme")
            .First(e => (string?)e.Attribute(x + "Key") == "BattleActionTile");
        var template = tileTheme.Descendants(ns + "ControlTemplate").First();
        var rootBorder = template.Elements(ns + "Border").First();

        // Внешний Border обязан иметь Background (иначе Avalonia исключает края/углы из hit testing).
        var rootBg = (string?)rootBorder.Attribute("Background");
        Assert.True(rootBg is "{TemplateBinding Background}" or "Transparent",
            $"Outer BattleActionTile Border Background must be hit-testable, got '{rootBg ?? "null"}'.");

        // Декоративные текстурные слои не должны перехватывать ввод.
        foreach (var layerName in new[] { "NormalTileSurface", "DisabledTileSurface", "HoverTileSurface", "SelectedTileSurface" })
        {
            var layer = template.Descendants(ns + "Border")
                .First(b => (string?)b.Attribute("Name") == layerName);
            Assert.Equal("False", (string?)layer.Attribute("IsHitTestVisible"));
        }
    }

    [Fact]
    public void HowToPlayCaveatLabelsHaveLeftAndVerticalPaddingWithoutClipping()
    {
        var repoRoot = FindRepoRoot();
        var path = Path.Combine(repoRoot, "src", "Kageyomi.App", "Views", "Screens", "HowToPlayView.axaml");
        var doc = XDocument.Load(path);
        XNamespace ns = "https://github.com/avaloniaui";

        var caveatSelectors = new[]
        {
            "TextBlock.section-title",
            "TextBlock.guide-title",
            "TextBlock.guide-section-title",
            "TextBlock.guide-subheading",
            "TextBlock.guide-group-heading",
            "TextBlock.cycle-title",
            "TextBlock.guide-diagram-title",
            "TextBlock.brush-button-label"
        };

        foreach (var selector in caveatSelectors)
        {
            var style = doc.Descendants(ns + "Style")
                .First(s => (string?)s.Attribute("Selector") == selector);
            var padding = style.Elements(ns + "Setter")
                .FirstOrDefault(s => (string?)s.Attribute("Property") == "Padding")
                ?.Attribute("Value")?.Value;
            Assert.NotNull(padding);
            var parts = padding!.Split(',').Select(double.Parse).ToArray();
            Assert.Equal(4, parts.Length);
            Assert.True(parts[0] >= 6.0, $"{selector}: left padding {parts[0]} < 6 (Caveat overhangs clip).");
            Assert.True(parts[1] >= 2.0, $"{selector}: top padding {parts[1]} < 2.");
            Assert.True(parts[2] >= 10.0, $"{selector}: right padding {parts[2]} < 10.");
            Assert.True(parts[3] >= 4.0, $"{selector}: bottom padding {parts[3]} < 4.");

            var clip = style.Elements(ns + "Setter")
                .FirstOrDefault(s => (string?)s.Attribute("Property") == "ClipToBounds")
                ?.Attribute("Value")?.Value;
            Assert.Equal("False", clip);
        }
    }

    private static string FindRepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "KAGEYOMI.slnx")))
            dir = dir.Parent;
        return dir?.FullName ?? throw new InvalidOperationException("Repository root not found.");
    }
}
