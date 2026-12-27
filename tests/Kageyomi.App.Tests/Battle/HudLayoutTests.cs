using Kageyomi.App.Views;
using Xunit;

namespace Kageyomi.App.Tests.Battle;

public sealed class HudLayoutTests
{
    [Fact]
    public void SmoothSweepFrom800To1920HasNoOverlapsAndReadablePlayerHud()
    {
        for (var width = 800; width <= 1920; width++)
        {
            var hud = HudLayout.Compute(width);

            Assert.Equal(hud.LeftReserve, hud.RightReserve);
            Assert.Equal(width / 2.0, hud.CenterHudCenterX, 6);
            Assert.True(hud.IslandWidth <= hud.CenterLaneWidth,
                $"Width {width}: island {hud.IslandWidth} exceeds center lane {hud.CenterLaneWidth}.");
            Assert.True(hud.Player2NameRightX < hud.CameraButtonLeftX,
                $"Width {width}: Player 2 right edge {hud.Player2NameRightX} overlaps camera left edge {hud.CameraButtonLeftX}.");
            Assert.True(hud.GapPlayer2ToCamera >= HudLayoutMetrics.MinGapPlayer2ToCamera,
                $"Width {width}: gap {hud.GapPlayer2ToCamera:F2}px < {HudLayoutMetrics.MinGapPlayer2ToCamera}px.");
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
