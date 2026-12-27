using System;

namespace Kageyomi.App.Views.Screens;

/// <summary>
/// Метрики отзывчивой компоновки «Как играть» для произвольного размера окна.
/// Значения подобраны по контрольным размерам 1920×1080, 1280×720, 1024×768 и 800×600:
/// левая колонка остаётся читаемой, а область чтения получает всё оставшееся место.
/// </summary>
internal sealed record HowToPlayLayoutMetrics(
    double HorizontalMargin,
    double TopMargin,
    double BottomMargin,
    double SidebarWidth,
    double GutterWidth,
    double TitleFont,
    double TitleLineHeight,
    double TocTopGap,
    double TocTitleFont,
    double TocSpacing,
    double TocItemPaddingVertical,
    double BackWidth,
    double BackHeight,
    double BackFont,
    double BackBrushWidth,
    double BackBrushHeight,
    double ContentTopInset,
    double ContentPaddingRight,
    double SectionTitleFont,
    double SectionTitleLineHeight,
    double LeadFont,
    double LeadLineHeight,
    double SubheadingFont,
    double GroupHeadingFont,
    double CycleTitleFont,
    double BodyFont,
    double BodyLineHeight,
    double ActionNameFont,
    double MetaFont,
    double DiagramLabelFont,
    double DiagramDescFont,
    double ResourceTitleFont,
    double ControlKeyFont,
    double SmallFont,
    double CaptionFont,
    double BlockGap,
    double ActionGap,
    double BulletGap,
    double DividerTop,
    double DividerBottom,
    double IconSize);

internal static class HowToPlayLayout
{
    /// <summary>Минимальный читаемый размер основного текста.</summary>
    public const double MinBodyFont = 15.5;

    /// <summary>Ширина боковой колонки не должна съедать область чтения на узком окне.</summary>
    public const double MinSidebarWidth = 204;

    public static HowToPlayLayoutMetrics Compute(double width, double height)
    {
        width = Math.Max(1.0, width);
        height = Math.Max(1.0, height);

        double horizontalMargin = Math.Clamp(width * 0.045, 30.0, 86.0);
        double topMargin = Math.Clamp(height * 0.075, 34.0, 82.0);
        double bottomMargin = Math.Clamp(height * 0.038, 20.0, 42.0);

        double sidebarWidth = Math.Clamp(width * 0.225, MinSidebarWidth, 430.0);
        double gutterWidth = Math.Clamp(width * 0.028, 26.0, 54.0);

        double titleFont = Math.Clamp(width * 0.045, 40.0, 86.0);
        double titleLineHeight = Round(titleFont * 1.04);

        double tocTopGap = Math.Clamp(height * 0.055, 26.0, 60.0);
        double tocTitleFont = Math.Clamp(width * 0.022, 22.0, 42.0);
        double tocSpacing = Math.Clamp(width * 0.0086, 8.0, 17.0);
        double tocPaddingVertical = Math.Clamp(height * 0.0045, 3.0, 6.0);

        double baseButtonWidth = Math.Min(sidebarWidth, Math.Clamp(width * 0.20, 204.0, 360.0));
        double backFont = Math.Clamp(baseButtonWidth * 46.5 / 360.0, 25.0, 46.5);
        double backBrushWidth = Round(backFont * 4.34);
        double backBrushHeight = Round(backFont * 1.50);
        double backWidth = Round(backBrushWidth + 16.0);
        double backHeight = Round(backBrushHeight + 6.0);

        double contentTopInset = Math.Clamp(height * 0.075, 30.0, 78.0);
        double contentPaddingRight = Math.Clamp(width * 0.012, 12.0, 22.0);

        double sectionTitleFont = Math.Clamp(width * 0.032, 34.0, 60.0);
        double sectionTitleLineHeight = Round(sectionTitleFont * 1.05);

        double leadFont = Math.Clamp(width * 0.0125, 16.0, 23.5);
        double leadLineHeight = Round(leadFont * 1.42);

        double subheadingFont = Math.Clamp(width * 0.0185, 24.0, 36.0);
        double groupHeadingFont = Math.Clamp(subheadingFont * 0.90, 22.0, 32.0);
        double cycleColumnWidth = Math.Max(
            0.0,
            (width - 2.0 * horizontalMargin - sidebarWidth - gutterWidth - contentPaddingRight - 16.0) / 4.0);
        double cycleTextWidth = Math.Max(0.0, cycleColumnWidth - 14.0);
        double cycleTitleFont = Math.Min(groupHeadingFont, Math.Clamp(cycleTextWidth / 6.5, 14.5, 32.0));

        double bodyFont = Math.Clamp(width * 0.0125, MinBodyFont, 22.0);
        double bodyLineHeight = Round(bodyFont * 1.52);
        double actionNameFont = Math.Clamp(bodyFont * 1.08, 17.5, 24.5);
        double metaFont = Math.Clamp(bodyFont * 0.82, 14.5, 17.5);

        double diagramLabelFont = Math.Clamp(bodyFont * 0.82, 15.5, 18.5);
        double diagramDescFont = Math.Clamp(bodyFont * 0.80, 15.0, 17.5);
        double resourceTitleFont = Math.Clamp(bodyFont * 0.96, 17.0, 21.5);
        double controlKeyFont = Math.Clamp(bodyFont * 0.96, 16.0, 21.0);
        double smallFont = Math.Clamp(bodyFont * 0.80, 14.0, 17.0);
        double captionFont = Math.Clamp(bodyFont * 0.82, 14.5, 17.5);

        double blockGap = Math.Clamp(height * 0.020, 11.0, 21.0);
        double actionGap = Math.Clamp(height * 0.018, 10.0, 18.0);
        double bulletGap = Math.Clamp(height * 0.011, 6.0, 11.0);

        double dividerTop = Math.Clamp(height * 0.09, 30.0, 98.0);
        double dividerBottom = backHeight + Math.Clamp(height * 0.012, 8.0, 14.0);

        double iconSize = Math.Clamp(width * 0.028, 34.0, 50.0);

        return new HowToPlayLayoutMetrics(
            horizontalMargin,
            topMargin,
            bottomMargin,
            sidebarWidth,
            gutterWidth,
            titleFont,
            titleLineHeight,
            tocTopGap,
            tocTitleFont,
            tocSpacing,
            tocPaddingVertical,
            backWidth,
            backHeight,
            backFont,
            backBrushWidth,
            backBrushHeight,
            contentTopInset,
            contentPaddingRight,
            sectionTitleFont,
            sectionTitleLineHeight,
            leadFont,
            leadLineHeight,
            subheadingFont,
            groupHeadingFont,
            cycleTitleFont,
            bodyFont,
            bodyLineHeight,
            actionNameFont,
            metaFont,
            diagramLabelFont,
            diagramDescFont,
            resourceTitleFont,
            controlKeyFont,
            smallFont,
            captionFont,
            blockGap,
            actionGap,
            bulletGap,
            dividerTop,
            dividerBottom,
            iconSize);
    }

    private static double Round(double value) => Math.Round(value, 2, MidpointRounding.AwayFromZero);
}
