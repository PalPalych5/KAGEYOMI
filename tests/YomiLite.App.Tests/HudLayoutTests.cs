using Xunit;
using YomiLite.App.Views;

namespace YomiLite.App.Tests;

public sealed class HudLayoutTests
{
    [Theory]
    [InlineData(800)]
    [InlineData(840)]
    [InlineData(879)]
    [InlineData(880)]
    [InlineData(920)]
    [InlineData(960)]
    [InlineData(979)]
    [InlineData(980)]
    [InlineData(1020)]
    [InlineData(1079)]
    [InlineData(1080)]
    [InlineData(1120)]
    [InlineData(1200)]
    [InlineData(1319)]
    [InlineData(1320)]
    [InlineData(1440)]
    [InlineData(1536)]
    [InlineData(1920)]
    public void ReservedLanesPreventOverlapAndKeepCenterHudCentered(double width)
    {
        var hud = HudLayout.Compute(width);

        Assert.Equal(hud.LeftReserve, hud.RightReserve);
        Assert.Equal(width / 2.0, hud.CenterHudCenterX, 6);
        Assert.True(hud.IslandWidth <= hud.CenterLaneWidth,
            $"Width {width}: island {hud.IslandWidth} exceeds center lane {hud.CenterLaneWidth}.");
        Assert.True(hud.Player2NameRightX < hud.CameraButtonLeftX,
            $"Width {width}: Player 2 right edge {hud.Player2NameRightX} overlaps camera left edge {hud.CameraButtonLeftX}.");
        Assert.True(hud.GapPlayer2ToCamera >= HudLayoutMetrics.MinGapPlayer2ToCamera,
            $"Width {width}: gap {hud.GapPlayer2ToCamera:F2}px is below required {HudLayoutMetrics.MinGapPlayer2ToCamera}px.");
    }

    [Fact]
    public void SmoothSweepFrom800To1920HasNoOverlapsAndReadablePlayerHud()
    {
        for (var width = 800; width <= 1920; width++)
        {
            var hud = HudLayout.Compute(width);

            Assert.Equal(hud.LeftReserve, hud.RightReserve);
            Assert.True(hud.GapPlayer2ToCamera >= HudLayoutMetrics.MinGapPlayer2ToCamera,
                $"Width {width}: gap {hud.GapPlayer2ToCamera:F2}px < 12px.");
            Assert.True(hud.IslandLeftX >= hud.LeftReserve - 0.001,
                $"Width {width}: island left {hud.IslandLeftX} enters left reserve {hud.LeftReserve}.");
            Assert.True(hud.IslandRightX <= width - hud.RightReserve + 0.001,
                $"Width {width}: island right {hud.IslandRightX} enters right reserve {hud.RightReserve}.");

            var minPlayerWidth = hud.UsesCompactGrid ? 180.0 : 245.0;
            Assert.True(hud.PlayerHudWidth >= minPlayerWidth,
                $"Width {width} ({hud.BreakpointClass}): player HUD width {hud.PlayerHudWidth:F2}px < {minPlayerWidth}px.");
        }
    }
}
