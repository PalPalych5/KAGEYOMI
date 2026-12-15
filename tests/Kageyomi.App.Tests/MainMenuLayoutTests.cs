using Avalonia;
using Xunit;
using Kageyomi.App.Views.MainMenu;

namespace Kageyomi.App.Tests;

public sealed class MainMenuLayoutTests
{
    [Theory]
    [InlineData(1280, 720)]
    [InlineData(1366, 768)]
    [InlineData(1920, 1080)]
    [InlineData(2560, 1440)]
    [InlineData(800, 600)]
    [InlineData(1024, 768)]
    [InlineData(2560, 1080)]
    [InlineData(1920, 820)]
    public void LandscapeCoversViewportWithoutDistortion(double width, double height)
    {
        var viewport = new Size(width, height);
        var placement = MainMenuLayout.Compute(viewport);
        var bg = placement.LandscapeRect;

        // Покрытие всего окна
        Assert.True(bg.Left <= 0.01);
        Assert.True(bg.Top <= 0.01);
        Assert.True(bg.Right >= width - 0.01);
        Assert.True(bg.Bottom >= height - 0.01);

        // Сохранение пропорций исходного пейзажа 1672:941
        var actualAspect = bg.Width / bg.Height;
        Assert.InRange(actualAspect, MainMenuLayout.LandscapeAspect - 0.002, MainMenuLayout.LandscapeAspect + 0.002);
    }

    [Theory]
    [InlineData(1280, 720)]
    [InlineData(1366, 768)]
    [InlineData(1920, 1080)]
    [InlineData(2560, 1440)]
    public void Standard16By9MatchesConceptScaleAndOrigin(double width, double height)
    {
        var placement = MainMenuLayout.Compute(new Size(width, height));

        Assert.Equal(height / MainMenuLayout.VirtualHeight, placement.StageScale, 4);
        Assert.Equal(0.0, placement.StageOffsetX, 4);
        Assert.Equal(0.0, placement.StageOffsetY, 4);
    }

    [Theory]
    [InlineData(1280, 720)]
    [InlineData(1366, 768)]
    [InlineData(1920, 1080)]
    [InlineData(2560, 1440)]
    [InlineData(800, 600)]
    [InlineData(1024, 768)]
    [InlineData(2560, 1080)]
    [InlineData(1920, 820)]
    public void LogoAndAllItemsStayInsideViewportWithPositiveScale(double width, double height)
    {
        var placement = MainMenuLayout.Compute(new Size(width, height));
        Assert.True(placement.StageScale > 0);

        var left = placement.StageOffsetX + MainMenuLayout.UiLeft * placement.StageScale;
        var top = placement.StageOffsetY + MainMenuLayout.UiTop * placement.StageScale;
        var right = placement.StageOffsetX + MainMenuLayout.UiRight * placement.StageScale;
        var bottom = placement.StageOffsetY + MainMenuLayout.UiBottom * placement.StageScale;

        Assert.True(left >= -0.01);
        Assert.True(top >= -0.01);
        Assert.True(right <= width + 0.01);
        Assert.True(bottom <= height + 0.01);
    }

    [Fact]
    public void MenuItemsDoNotOverlapVerticallyAndFitAboveBottomMargin()
    {
        var step = MainMenuLayout.RowHeight + MainMenuLayout.RowSpacing;
        Assert.True(step > MainMenuLayout.RowHeight);

        var lastBottom = MainMenuLayout.ItemsTop
            + (MainMenuLayout.ItemCount - 1) * step
            + MainMenuLayout.RowHeight;

        Assert.True(lastBottom <= MainMenuLayout.UiBottom);
        Assert.True(MainMenuLayout.VirtualHeight - lastBottom >= 100);
        Assert.True(MainMenuLayout.ItemsTop >= MainMenuLayout.LogoTop + MainMenuLayout.LogoHeight);
    }

    [Fact]
    public void LogoKeepsApprovedKageyomiAspectRatio()
    {
        Assert.Equal(660.0 / 195.0, MainMenuLayout.LogoWidth / MainMenuLayout.LogoHeight, 4);
    }

    [Fact]
    public void HoverStrokeAccommodatesLongestLabelAndLeavesVerticalBreathingRoom()
    {
        // Самая длинная надпись «Подключиться к матчу» имеет отношение сторон 1242 / 199.
        var longestLabelWidth = MainMenuLayout.GlyphHeight * (1242.0 / 199.0);
        var strokeLeft = MainMenuLayout.ItemsLeft + MainMenuLayout.StrokeMargin.Left;
        var strokeRight = strokeLeft + MainMenuLayout.StrokeWidth;

        Assert.True(strokeLeft < MainMenuLayout.ItemsLeft);
        Assert.True(strokeRight > MainMenuLayout.ItemsLeft + longestLabelWidth + 40.0);
        Assert.True(MainMenuLayout.StrokeHeight >= MainMenuLayout.RowHeight);
        Assert.True(MainMenuLayout.StrokeHeight <= MainMenuLayout.RowHeight * 1.35);
    }

    [Theory]
    [InlineData(1120, 760)]
    [InlineData(1280, 800)]
    [InlineData(1440, 900)]
    public void NarrowerWindowsBalanceRightArchitectureAndReadability(double width, double height)
    {
        var placement = MainMenuLayout.Compute(new Size(width, height));
        var bg = placement.LandscapeRect;
        // Приоритет читаемости: смещение пейзажа умеренное, чтобы горы не накрывали подписи меню.
        Assert.True(bg.Left < 0.0);
        Assert.True(-bg.Left <= bg.Width * 0.09);
        Assert.True(placement.WashiExtensionStrength > 0.0);
    }

    [Fact]
    public void Wide16By9HasNoWashiExtensionAndNarrowWindowsRampSmoothly()
    {
        var p169 = MainMenuLayout.Compute(new Size(1920, 1080));
        var p1610 = MainMenuLayout.Compute(new Size(1280, 800));
        var p1120 = MainMenuLayout.Compute(new Size(1120, 760));
        var p43 = MainMenuLayout.Compute(new Size(1024, 768));

        Assert.Equal(0.0, p169.WashiExtensionStrength, 4);
        Assert.True(p1610.WashiExtensionStrength > 0.0);
        Assert.True(p1120.WashiExtensionStrength > p1610.WashiExtensionStrength);
        Assert.True(p43.WashiExtensionStrength >= p1120.WashiExtensionStrength);
        Assert.True(p1120.StageScale < p1610.StageScale * 1.05);
    }
}
