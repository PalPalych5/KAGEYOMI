using System;
using System.IO;
using Kageyomi.App.Views.Screens;
using SkiaSharp;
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
        Assert.Equal(19.0, m.SubtitleFont, 3);
        Assert.Equal(1070.0, m.HostContentWidth, 3);
        Assert.Equal(520.0, m.FormWidth, 3);
        Assert.Equal(90.0, m.ColumnGap, 3);
        Assert.Equal(460.0, m.AddressColumnWidth, 3);
        Assert.Equal(42.0, m.HostFieldTextInsetX, 3);
        Assert.Equal(42.0, m.JoinFieldTextInsetX, 3);
        Assert.Equal(25.52, m.PortFieldTextInsetX, 3);
        Assert.Equal(6.44, m.FieldBottomOpticalPadding, 3);
        Assert.Equal(12.0, m.FieldGlyphOverhangX, 3);
        Assert.Equal(27.88, m.CopyIconSize, 3);
        Assert.Equal(35.88, m.CopyHitSize, 3);
        Assert.Equal(8.84, m.CopyGap, 3);
        Assert.Equal(31.88, m.CopyUnderlineWidth, 3);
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
        Assert.Equal(14.0, m.SubtitleFont, 3);
        Assert.Equal(26.0, m.FieldFont, 3);
        Assert.Equal(52.0, m.FieldHeight, 3);
        Assert.Equal(648.4, m.HostContentWidth, 3);
        Assert.Equal(310.0, m.FormWidth, 3);
        Assert.Equal(300.0, m.AddressColumnWidth, 3);
        Assert.Equal(380.0, m.JoinWidth, 3);
        Assert.Equal(25.04, m.HostFieldTextInsetX, 3);
        Assert.Equal(26.6, m.JoinFieldTextInsetX, 3);
        Assert.Equal(18.0, m.PortFieldTextInsetX, 3);
        Assert.Equal(3.64, m.FieldBottomOpticalPadding, 3);
        Assert.Equal(7.0, m.FieldGlyphOverhangX, 3);
        Assert.Equal(20.0, m.CopyIconSize, 3);
        Assert.Equal(32.0, m.CopyHitSize, 3);
        Assert.Equal(5.2, m.CopyGap, 3);
        Assert.Equal(24.0, m.CopyUnderlineWidth, 3);
        Assert.Equal(30.0, m.ButtonFont, 3);
        Assert.Equal(192.86, m.ButtonWidth, 3);
        Assert.Equal(47.14, m.ButtonHeight, 3);
        Assert.True(m.AddressFont >= 20.0);
        Assert.True(m.AddressMetaFont >= 14.0);
        Assert.True(m.CopyIconSize >= 20.0);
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
        Assert.True(m.AddressColumnWidth >= 300.0, $"Колонка адресов слишком узкая: {m.AddressColumnWidth}.");
        Assert.True(m.AddressColumnWidth <= 460.0, $"Колонка адресов растянута: {m.AddressColumnWidth}.");
        Assert.True(m.HostContentWidth < available - 50.0,
            $"{width}×{height}: список адресов не должен растягивать всю строку до {available}.");
        Assert.True(m.JoinWidth <= available + 0.001);
        Assert.True(m.PortWidth <= m.FormWidth);
        Assert.True(m.HostFieldTextInsetX >= 24.0);
        Assert.True(m.JoinFieldTextInsetX >= 24.0);
        Assert.True(m.JoinFieldTextInsetX >= m.HostFieldTextInsetX);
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
        Assert.True(m.SubtitleFont >= 14.0);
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

    [Fact]
    public void TextInsets_ScaleFrom42AtBaseAndNeverLeaveRaggedBrushEdge()
    {
        var baseMetrics = LanSetupLayout.Compute(1920, 1080);
        Assert.Equal(42.0, baseMetrics.HostFieldTextInsetX, 3);
        Assert.Equal(42.0, baseMetrics.JoinFieldTextInsetX, 3);

        // Доля безопасного поля не уменьшается на малых окнах: текст не подходит
        // ближе к неровному краю, чем на базовом 1920×1080.
        foreach (var (width, height) in new[] { (1280, 720), (1024, 768), (800, 600) })
        {
            var m = LanSetupLayout.Compute(width, height);
            Assert.True(m.HostFieldTextInsetX / m.FormWidth >= 42.0 / 520.0 - 0.001);
            Assert.True(m.JoinFieldTextInsetX / m.JoinWidth >= 42.0 / 600.0 - 0.001);
        }
    }

    [Fact]
    public void MaximumIPv4Address_FitsCompletelyInsideSafeTextAreaAtEveryTargetSize()
    {
        var root = new DirectoryInfo(AppContext.BaseDirectory);
        while (root is not null && !File.Exists(Path.Combine(root.FullName, "KAGEYOMI.slnx")))
            root = root.Parent;
        Assert.NotNull(root);
        using var typeface = SKTypeface.FromFile(Path.Combine(root!.FullName,
            "src", "Kageyomi.App", "Assets", "Fonts", "Caveat", "Caveat.ttf"));
        Assert.NotNull(typeface);

        foreach (var (width, height) in new[] { (1920, 1080), (1280, 720), (1024, 768), (800, 600) })
        {
            var m = LanSetupLayout.Compute(width, height);
            using var font = new SKFont(typeface!, (float)m.FieldFont);
            var maxIpWidth = font.MeasureText("255.255.255.255");
            var safeWidth = m.JoinWidth - 2.0 * m.JoinFieldTextInsetX - 2.0 * m.FieldGlyphOverhangX;
            Assert.True(maxIpWidth + 8.0 <= safeWidth,
                $"{width}×{height}: IPv4 {maxIpWidth:F1}px + запас не входит в безопасные {safeWidth:F1}px.");

            var maxPortWidth = font.MeasureText("65535");
            var safePortWidth = m.PortWidth - 2.0 * m.PortFieldTextInsetX;
            Assert.True(maxPortWidth <= safePortWidth,
                $"{width}×{height}: порт {maxPortWidth:F1}px не входит в безопасные {safePortWidth:F1}px.");
            Assert.True(m.PortFieldTextInsetX / m.PortWidth >= 0.08);
        }
    }

    [Theory]
    [MemberData(nameof(TargetSizes))]
    public void NaturalCaveatLineHeightPlusOpticalPadding_FitsInsideFieldHeight(int width, int height)
    {
        var m = LanSetupLayout.Compute(width, height);
        // Нативная высота строки Caveat Bold составляет ~1.26 em.
        var naturalLineHeight = m.FieldFont * 1.26;
        Assert.True(naturalLineHeight + m.FieldBottomOpticalPadding <= m.FieldHeight,
            $"{width}×{height}: нативная строка {naturalLineHeight:F1} + оптический отступ {m.FieldBottomOpticalPadding:F1} > FieldHeight {m.FieldHeight:F1}.");
    }
}
