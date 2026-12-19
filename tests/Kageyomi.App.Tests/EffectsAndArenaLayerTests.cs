using Avalonia;
using Xunit;
using Kageyomi.App.Models;
using Kageyomi.Rendering.Controls.Layers;
using Kageyomi.Rendering.Geometry;
using Kageyomi.Rendering.Models;
using Kageyomi.Rendering.Renderers;

namespace Kageyomi.App.Tests;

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
            Player2: new RenderFighter(1.5, 0, -1),
            Impact: null);

        // Без эффекта удара обновление камеры безопасно пропускается даже при SkipEmptyInvalidation = true.
        EffectsLayer.SkipEmptyInvalidation = true;
        layer.UpdateFrame(in baseFrame);
        layer.UpdateCamera(in camera);

        // Появление эффекта удара.
        var impactFrame = baseFrame with
        {
            FrameIndex = 1,
            Impact = new RenderImpact(0, 1.2, 0)
        };
        layer.UpdateFrame(in impactFrame);
        Assert.True(impactFrame.Impact!.Value.IsVisible);

        // Движение камеры при видимом эффекте остаётся корректным.
        var zoomed = CoordinateTransform.ForViewport(new Size(1280, 720), -18, 18, 0, 9, horizontalPan: 2.0, zoom: 1.5);
        layer.UpdateCamera(in zoomed);

        // Истечение длительности эффекта (Age >= DurationFrames) и переход в null.
        var expired = baseFrame with
        {
            FrameIndex = 20,
            Impact = new RenderImpact(0, 1.2, RenderImpact.DurationFrames)
        };
        Assert.False(expired.Impact!.Value.IsVisible);
        layer.UpdateFrame(in expired);
        layer.UpdateFrame(in baseFrame);
    }

    [Fact]
    public void ArenaLayerSkipsEmptyInvalidationSafelyWhenGridIsHidden()
    {
        var layer = new ArenaLayer();
        var camera = CoordinateTransform.ForViewport(new Size(1280, 720), -18, 18, 0, 9);

        ArenaLayer.SkipEmptyInvalidation = true;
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

    [Fact]
    public void SettingsLabelUsesArenaMarkersName()
    {
        var repoRoot = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", ".."));
        var settingsXaml = File.ReadAllText(Path.Combine(repoRoot, "src", "Kageyomi.App", "Views", "Screens", "SettingsView.axaml"));
        var windowXaml = File.ReadAllText(Path.Combine(repoRoot, "src", "Kageyomi.App", "Views", "MainWindow.axaml"));

        Assert.Contains("Label=\"Разметка арены\"", settingsXaml);
        Assert.DoesNotContain("Сетка арены", settingsXaml);
        Assert.DoesNotContain("Сетка арены", windowXaml);
    }

    [Fact]
    public void BattleViewReservesActiveRibbonSlotAndCenterHudWidth()
    {
        var repoRoot = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", ".."));
        var xaml = File.ReadAllText(Path.Combine(repoRoot, "src", "Kageyomi.App", "Views", "BattleView.axaml"));

        Assert.Contains("x:Name=\"ActiveRibbonSlot\"", xaml);
        Assert.Contains("Classes.ribbon-hidden=\"{Binding !CanEdit}\"", xaml);
        Assert.DoesNotContain("Classes=\"active-ribbon\" HorizontalAlignment=\"Center\" Margin=\"0,-1,0,0\" IsVisible=\"{Binding CanEdit}\"", xaml);
        Assert.Contains("Panel.active-ribbon.ribbon-hidden", xaml);
        Assert.Contains("<Setter Property=\"Opacity\" Value=\"0\" />", xaml);
        Assert.Contains("StackPanel.hud-center", xaml);
        Assert.Contains("views|BattleView.hud-lg StackPanel.hud-center", xaml);
        Assert.Contains("views|BattleView.hud-md StackPanel.hud-center", xaml);
        Assert.Contains("views|BattleView.hud-sm StackPanel.hud-center", xaml);
    }

    [Fact]
    public void BattleViewUsesSharedActionTooltipTemplateForAllActions()
    {
        var repoRoot = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", ".."));
        var xaml = File.ReadAllText(Path.Combine(repoRoot, "src", "Kageyomi.App", "Views", "BattleView.axaml"));

        Assert.Contains("x:Key=\"ActionTooltipTemplate\"", xaml);
        Assert.Contains("<TextBlock Text=\"{Binding Name}\" FontWeight=\"Bold\" TextWrapping=\"Wrap\" />", xaml);
        Assert.Contains("<TextBlock Text=\"{Binding Description}\" FontWeight=\"Normal\" TextWrapping=\"Wrap\" />", xaml);
        Assert.Contains("Foreground=\"#5C5347\"", xaml);

        foreach (var action in new[] { "Burst", "Getup", "TechRoll", "Hold", "FreeCancel" })
        {
            Assert.DoesNotContain($"ToolTip.Tip=\"{{Binding {action}.Tooltip}}\"", xaml);
            Assert.Contains($"<ContentControl Content=\"{{Binding {action}}}\" ContentTemplate=\"{{StaticResource ActionTooltipTemplate}}\" />", xaml);
        }

        Assert.Contains("<ContentControl Content=\"{Binding}\" ContentTemplate=\"{StaticResource ActionTooltipTemplate}\" />", xaml);

        var contextActions = BattleActionCatalog.CreateContextActions(null);
        var byKey = contextActions.ToDictionary(a => a.Key);
        Assert.Equal("Сохранить выполнение текущего приёма.", byKey[BattleActionCatalog.Hold].Description);
        Assert.DoesNotContain("Продолжить", byKey[BattleActionCatalog.Hold].Description);
        Assert.True(byKey[BattleActionCatalog.Burst].HasResourceCost);
        Assert.True(byKey[BattleActionCatalog.FreeCancel].HasResourceCost);
        foreach (var key in new[] { BattleActionCatalog.Burst, BattleActionCatalog.Getup, BattleActionCatalog.TechRoll, BattleActionCatalog.Hold, BattleActionCatalog.FreeCancel })
        {
            Assert.False(string.IsNullOrWhiteSpace(byKey[key].Name));
            Assert.False(string.IsNullOrWhiteSpace(byKey[key].Description));
            Assert.False(string.IsNullOrWhiteSpace(byKey[key].AvailabilityText));
        }

        var jump = BattleActionCatalog.CreateLocalGroups(null).SelectMany(g => g.Options).Single(o => o.Key == "jump");
        Assert.Equal("Подняться в воздух с выбором направления и высоты.", jump.Description);
        Assert.DoesNotContain("Прыжок", jump.Description);
    }
}
