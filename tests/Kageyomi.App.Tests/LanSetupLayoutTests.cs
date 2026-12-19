using System;
using Kageyomi.App.Views.Screens;
using Xunit;

namespace Kageyomi.App.Tests;

/// <summary>
/// Геометрия LAN-экранов на четырёх контрольных размерах окна: содержимое
/// остаётся внутри доступной ширины, кнопки — в нижних углах, адреса — компактны,
/// а шрифты не проваливаются ниже читаемого минимума.
/// </summary>
public sealed class LanSetupLayoutTests
{
    public static TheoryData<int, int> TargetSizes => new()
    {
        { 1920, 1080 },
        { 1280, 720 },
        { 1024, 768 },
        { 800, 600 }
    };

    [Fact]
    public void FullHd_UsesGenerousStageAndApprovedButtonProportions()
    {
        var m = LanSetupLayout.Compute(1920, 1080);

        Assert.Equal(96.0, m.HorizontalMargin, 3);
        Assert.Equal(56.0, m.TopMargin, 3);
        Assert.Equal(38.88, m.BottomMargin, 3);
        Assert.Equal(115.2, m.TitleFont, 3);
        Assert.Equal(27.84, m.SubtitleFont, 3);
        Assert.Equal(1320.0, m.HostContentWidth, 3);
        Assert.Equal(520.0, m.FormWidth, 3);
        Assert.Equal(90.0, m.ColumnGap, 3);
        Assert.Equal(710.0, m.AddressColumnWidth, 3);
        Assert.Equal(360.0, m.ButtonWidth, 3);
        Assert.Equal(88.0, m.ButtonHeight, 3);
        Assert.Equal(56.0, m.ButtonFont, 3);
        Assert.Equal(46.0, m.FieldFont, 3);
        Assert.Equal(600.0, m.JoinWidth, 3);
    }

    [Fact]
    public void SmallWindow_KeepsReadableTypeAndCompactControls()
    {
        var m = LanSetupLayout.Compute(800, 600);

        Assert.Equal(40.0, m.HorizontalMargin, 3);
        Assert.Equal(52.0, m.TitleFont, 3);
        Assert.Equal(18.0, m.SubtitleFont, 3);
        Assert.Equal(26.0, m.FieldFont, 3);
        Assert.Equal(52.0, m.FieldHeight, 3);
        Assert.Equal(720.0, m.HostContentWidth, 3);
        Assert.Equal(310.0, m.FormWidth, 3);
        Assert.Equal(371.6, m.AddressColumnWidth, 3);
        Assert.Equal(380.0, m.JoinWidth, 3);
        Assert.Equal(30.0, m.ButtonFont, 3);
        Assert.Equal(192.86, m.ButtonWidth, 3);
        Assert.Equal(47.14, m.ButtonHeight, 3);
        Assert.True(m.AddressFont >= 20.0);
        Assert.True(m.AddressMetaFont >= 14.0);
        Assert.True(m.CopyFont >= 16.0);
        Assert.True(m.ErrorFont >= 15.0);
    }

    [Theory]
    [MemberData(nameof(TargetSizes))]
    public void EveryTargetSize_FitsFormAndAddressColumnsInsideMargins(int width, int height)
    {
        var m = LanSetupLayout.Compute(width, height);
        var available = width - 2.0 * m.HorizontalMargin;

        Assert.True(m.HostContentWidth <= available + 0.001);
        Assert.Equal(m.HostContentWidth - m.FormWidth - m.ColumnGap, m.AddressColumnWidth, 3);
        Assert.True(m.AddressColumnWidth >= 360.0, $"Колонка адресов слишком узкая: {m.AddressColumnWidth}.");
        Assert.True(m.JoinWidth <= available + 0.001);
        Assert.True(m.PortWidth <= m.FormWidth);
        Assert.True(m.ButtonWidth * 2.0 < available);
        Assert.True(m.ButtonHeight / m.ButtonWidth >= 0.24);
    }

    [Theory]
    [MemberData(nameof(TargetSizes))]
    public void EveryTargetSize_KeepsThreeAddressRowsFullyVisibleAndScalesTypography(int width, int height)
    {
        var m = LanSetupLayout.Compute(width, height);
        var threeRows = (m.AddressRowHeight + m.AddressRowGap) * 3.0;

        Assert.True(m.AddressViewportHeight >= threeRows + 0.9,
            $"{width}×{height}: окно списка {m.AddressViewportHeight} меньше трёх строк {threeRows}.");
        Assert.True(m.AddressViewportHeight <= 330.0);
        Assert.True(m.TitleFont >= 52.0);
        Assert.True(m.SubtitleFont >= 18.0);
        Assert.True(m.LabelFont >= 18.0);
        Assert.True(m.FieldFont >= 26.0);
        Assert.True(m.FieldHeight >= 52.0);
        Assert.True(m.ButtonFont >= 30.0);
        Assert.True(m.ButtonWidth >= 190.0);
        Assert.True(m.StatusHeadingFont >= 28.0);
        Assert.True(m.StatusDetailFont >= 17.0);
    }

    [Fact]
    public void GrowingWindow_DoesNotShrinkControlsOrOverflowMargins()
    {
        var sizes = new[] { (800, 600), (1024, 768), (1280, 720), (1920, 1080) };
        LanSetupMetrics? previous = null;

        foreach (var (width, height) in sizes)
        {
            var current = LanSetupLayout.Compute(width, height);
            if (previous is { } prior)
            {
                Assert.True(current.TitleFont >= prior.TitleFont);
                Assert.True(current.ButtonFont >= prior.ButtonFont);
                Assert.True(current.FieldFont >= prior.FieldFont);
                Assert.True(current.FieldHeight >= 52.0);
            }

            Assert.True(current.TopMargin + current.BottomMargin < height * 0.2);
            Assert.True(current.HorizontalMargin * 2 < width);
            previous = current;
        }
    }
}
