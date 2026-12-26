using Avalonia;
using Xunit;
using Kageyomi.Core;
using Kageyomi.Rendering.Controls.Layers;
using Kageyomi.Rendering.Geometry;
using Kageyomi.Rendering.Models;
using Kageyomi.Rendering.Renderers;

namespace Kageyomi.Rendering.Tests;

[Collection(AvaloniaUiTestCollection.Name)]
public sealed class EffectsAndArenaLayerTests
{
    [Fact]
    public void EffectsLayerHandlesImpactAppearMoveAndDisappear()
    {
        var layer = new EffectsLayer();
        var camera = CoordinateTransform.ForViewport(new Size(1280, 720), -18, 18, 0, 9);
        var baseFrame = new RenderFrame(
            FrameIndex: 0,
            WorldLeft: -18,
            WorldRight: 18,
            WorldFloorY: 0,
            ArenaHeight: 9,
            Player1: new RenderFighter(-1.5, 0, 1),
            Player2: new RenderFighter(1.5, 0, -1));

        // Без эффекта удара обновление камеры безопасно пропускается.
        layer.UpdateFrame(in baseFrame);
        layer.UpdateCamera(in camera);

        // Появление эффекта удара.
        var activeEffect = new RenderCombatEffect(CombatEventType.Hit, PlayerId.Player1, PlayerId.Player2, 0, 1.2, 0);
        var impactFrame = baseFrame with
        {
            FrameIndex = 1,
            CombatEffects = new RenderCombatEffects([activeEffect])
        };
        layer.UpdateFrame(in impactFrame);
        Assert.True(activeEffect.IsVisible);

        // Движение камеры при видимом эффекте остаётся корректным.
        var zoomed = CoordinateTransform.ForViewport(new Size(1280, 720), -18, 18, 0, 9, horizontalPan: 2.0, zoom: 1.5);
        layer.UpdateCamera(in zoomed);

        // Истечение длительности эффекта (Age >= DurationFrames) и переход в null.
        var expiredEffect = new RenderCombatEffect(CombatEventType.Hit, PlayerId.Player1, PlayerId.Player2, 0, 1.2, RenderCombatEffect.HitDurationFrames);
        var expired = baseFrame with
        {
            FrameIndex = 20,
            CombatEffects = new RenderCombatEffects([expiredEffect])
        };
        Assert.False(expiredEffect.IsVisible);
        layer.UpdateFrame(in expired);
        layer.UpdateFrame(in baseFrame);
    }

    [Fact]
    public void ArenaLayerSkipsEmptyInvalidationSafelyWhenGridIsHidden()
    {
        var layer = new ArenaLayer();
        var camera = CoordinateTransform.ForViewport(new Size(1280, 720), -18, 18, 0, 9);

        layer.UpdateCamera(in camera, showGrid: false);
        layer.UpdateCamera(in camera, showGrid: true);
        layer.UpdateCamera(in camera, showGrid: false);
    }

    [Fact]
    public void ArenaRendererShowsMinorTicksAtStandardZoom()
    {
        var defaultCam = CoordinateTransform.ForViewport(new Size(1280, 720), -18, 18, 0, 9);
        var startCam = CoordinateTransform.ForViewport(new Size(1280, 720), -18, 18, 0, 9, zoom: CoordinateTransform.StartZoom);
        var maxZoomCam = CoordinateTransform.ForViewport(new Size(1280, 720), -18, 18, 0, 9, zoom: CoordinateTransform.MaxZoom);

        Assert.Equal((1d, true), ArenaRenderer.CalculateMarkerStep(in defaultCam));
        Assert.Equal((1d, true), ArenaRenderer.CalculateMarkerStep(in startCam));
        Assert.Equal((1d, true), ArenaRenderer.CalculateMarkerStep(in maxZoomCam));
    }

    [Fact]
    public void ArenaRendererSuppressesMinorTicksWhenZoomedFarOut()
    {
        var farOutCam = CoordinateTransform.ForViewport(new Size(400, 300), -18, 18, 0, 9, zoom: 0.4);
        Assert.True(farOutCam.Scale < 16);

        var (step, showMinor) = ArenaRenderer.CalculateMarkerStep(in farOutCam);
        Assert.False(showMinor);
        Assert.True(step >= 5);
        Assert.Equal(0d, step % 5);
    }
}
