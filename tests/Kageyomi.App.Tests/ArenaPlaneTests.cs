using Avalonia;
using Kageyomi.App.Views;
using Xunit;
using Kageyomi.Rendering.Geometry;
using Kageyomi.Rendering.Models;

namespace Kageyomi.App.Tests;

public class ArenaPlaneTests
{
    [Theory]
    [InlineData(800, 230)]
    [InlineData(1440, 480)]
    [InlineData(1440, 260)]
    [InlineData(960, 490)]
    [InlineData(2560, 260)]
    public void SakuraKeepsFloorAndShoreRegistered(double width, double height)
    {
        var scene = new Size(width, height + 130);
        var viewport = new Size(width, height);
        var unit = CoordinateTransform.ForViewport(viewport, -18, 18, 0, 9).Scale;
        var overview = CoordinateTransform.OverviewZoom(width, unit, 36);
        for (var step = 0; step <= 20; step++)
        {
            var zoom = overview + (CoordinateTransform.MaxZoom - overview) * step / 20;
            var limit = CoordinateTransform.PanLimit(36, width / (unit * zoom));
            foreach (var pan in new[] { -limit, 0, limit })
            {
                var camera = CoordinateTransform.ForViewport(viewport, -18, 18, 0, 9, pan, zoom);
                var ground = SakuraArena.Foreground.Calculate(scene, height, camera, zoom, 2);
                var shore = SakuraArena.Shore.Calculate(scene, height, camera, zoom, 3);
                Assert.True(shore.Left <= 1e-6 && shore.Right >= width - 1e-6);
                Assert.True(shore.Bottom >= camera.GroundY + 130);
                Assert.Equal(camera.GroundY + 130, ground.Top + ground.Height * 1671 / 1920, 7);
                foreach (var x in new[] { -18d, 0, 18 })
                    Assert.Equal(camera.ToScreen(x, 0).X, ground.Center.X + x * ground.Width * 3456 / (3840 * 38.5), 7);
                if (step == 0)
                {
                    Assert.True(camera.Left >= 0 && camera.Right <= width);
                    Assert.True(ground.Width * 3456 / 3840 <= width * 1.03);
                }
            }
        }
    }

    [Theory]
    [InlineData(800, 230)]
    [InlineData(1440, 480)]
    [InlineData(2560, 420)]
    [InlineData(900, 1000)]
    public void CameraTravelKeepsCoverageAndFloorRegistration(double width, double height)
    {
        var scene = new Size(width, height + 130);
        var viewport = new Size(width, height);
        var ground = new PlaneLayout(new Point(.5, .7875), 1, 1, 1, 1, WorldWidth: 45);
        var sky = new PlaneLayout(new Point(.5, .75), 1.34, .02, .02, 0);
        var forest = new PlaneLayout(new Point(.5, .74), 1.32, .55, .55, .4);
        var initial = CoordinateTransform.ForViewport(viewport, -18, 18, 0, 9);
        var baseWidth = ground.Calculate(scene, height, initial, 1, 3).Width;

        var minimum = CoordinateTransform.OverviewZoom(width, initial.Scale, 36);
        for (int step = 0; step <= 100; step++)
        {
            var zoom = minimum + (CoordinateTransform.MaxZoom - minimum) * step / 100;
            var limit = CoordinateTransform.PanLimit(36, width / (initial.Scale * zoom));
            foreach (var pan in new[] { -limit, 0, limit })
            {
                var camera = CoordinateTransform.ForViewport(viewport, -18, 18, 0, 9, pan, zoom);
                if (step == 0)
                {
                    Assert.Equal(0, limit, 7);
                    Assert.True(camera.Left > 0 && camera.Right < width);
                    if (minimum < CoordinateTransform.StartZoom)
                        Assert.Equal(width * .02, camera.Left, 7);
                }
                var floor = ground.Calculate(scene, height, camera, zoom, 3);
                var background = sky.Calculate(scene, height, camera, zoom, 3);
                var trees = forest.Calculate(scene, height, camera, zoom, 3);
                foreach (var rect in new[] { floor, background, trees })
                {
                    Assert.True(rect.Left <= 1e-7 && rect.Right >= width - 1e-7);
                    Assert.Equal(3, rect.Width / rect.Height, 8);
                }
                Assert.True(background.Top <= 0 && background.Bottom >= scene.Height);
                Assert.True(floor.Bottom >= scene.Height);
                Assert.Equal(baseWidth * zoom, floor.Width, 7);
                Assert.Equal(camera.ToScreen(0, 0).X, floor.Center.X, 7);
                // Один и тот же тексель остаётся под каждой ногой при масштабировании, панорамировании и изменении размера окна.
                foreach (var x in new[] { -18d, -1.5, 0, 1.5, 18 })
                {
                    var foot = camera.ToScreen(x, camera.WorldFloorY);
                    Assert.Equal(.5 + x / 45, (foot.X - floor.Left) / floor.Width, 9);
                    Assert.Equal(.7875, (foot.Y + scene.Height - height - floor.Top) / floor.Height, 9);
                }
                Assert.Equal(width / 2 - pan * initial.Scale * sky.PanX, background.Center.X, 7);
            }
        }
    }
}
