using System;
using System.Collections.Generic;

namespace Kageyomi.App.Views;

internal readonly record struct BattleDeckLayoutMetrics(
    double WindowWidth,
    double ActionWidth,
    double ActionLayoutWidth,
    double ChoicesWidth,
    double HistoryWidth,
    double HistoryGap,
    double TopRowWidth,
    bool ShowHistory,
    double TopRowHeight,
    bool HistoryCompact,
    bool StackContexts)
{
    public double ActionLayoutLeft => Math.Max(0, (WindowWidth - ActionLayoutWidth) / 2.0);
    public double ActionTrayLeft => Math.Max(0, (WindowWidth - ActionWidth) / 2.0);
    public double TopRowLeft => Math.Max(0, (WindowWidth - TopRowWidth) / 2.0);
    public double HistoryLeft => TopRowLeft;
    public double ChoicesLeft => TopRowLeft + (HistoryWidth > 0 ? HistoryWidth + HistoryGap : 0);
}

internal static class BattleDeckLayout
{
    public const double ActionHorizontalInset = 24.0;
    public const double MaxActionWidth = 1192.0;
    public const double NormalActionContentMaxWidth = 980.0;
    public const double CompactActionContentMaxWidth = 820.0;
    public const double CompactCatalogBelowWidth = 1080.0;
    public const double StackContextsBelowWidth = 980.0;
    public const double HistoryMaxWidth = 292.0;
    public const double HistoryMinWidth = 240.0;
    public const double HistoryCompactMinWidth = 128.0;
    public const double HistoryGap = 16.0;
    public const double HistoryCompactGap = 8.0;
    public const double NormalTopRowHeight = 128.0;
    public const double StackedTopRowHeight = 156.0;

    public static BattleDeckLayoutMetrics Compute(double width, bool hasHistory = false)
    {
        if (width <= 0)
            return new BattleDeckLayoutMetrics(0, 0, 0, 0, 0, HistoryGap, 0, false,
                NormalTopRowHeight, false, false);

        var availableTopWidth = Math.Max(0, width - ActionHorizontalInset);
        var actionWidth = Math.Min(MaxActionWidth, availableTopWidth);
        var compactCatalog = width < CompactCatalogBelowWidth;
        var stackContexts = width < StackContextsBelowWidth;
        var desiredChoicesMax = compactCatalog
            ? CompactActionContentMaxWidth
            : NormalActionContentMaxWidth;
        var historyGap = stackContexts ? HistoryCompactGap : HistoryGap;

        double choicesWidth;
        double historyWidth;
        if (stackContexts)
        {
            // На узких окнах группы «Реакция» и «Восстановление» встают друг под другом,
            // освобождая ширину для компактной хроники и карточки с параметрами.
            historyWidth = HistoryCompactMinWidth;
            choicesWidth = Math.Max(0, availableTopWidth - historyWidth - historyGap);
        }
        else
        {
            // История резервируется по ширине окна, а не по наличию событий:
            // появление первой записи не должно сдвигать остальные элементы верхнего ряда.
            var maxChoicesWithHistory = Math.Max(
                0,
                availableTopWidth - HistoryCompactMinWidth - historyGap);
            choicesWidth = Math.Min(desiredChoicesMax, maxChoicesWithHistory);
            historyWidth = Math.Min(
                HistoryMaxWidth,
                Math.Max(0, availableTopWidth - choicesWidth - historyGap));
        }

        var showHistory = hasHistory && historyWidth > 0;
        var topRowWidth = choicesWidth + (historyWidth > 0 ? historyGap + historyWidth : 0);
        var actionLayoutWidth = Math.Max(actionWidth, topRowWidth);
        var historyCompact = historyWidth > 0 && historyWidth < HistoryMinWidth;
        var topRowHeight = stackContexts ? StackedTopRowHeight : NormalTopRowHeight;

        return new BattleDeckLayoutMetrics(
            width,
            actionWidth,
            actionLayoutWidth,
            choicesWidth,
            historyWidth,
            historyGap,
            topRowWidth,
            showHistory,
            topRowHeight,
            historyCompact,
            stackContexts);
    }
}

internal static class BattleHistoryFitting
{
    private const double Tolerance = 0.01;

    public static int CountFitting(IReadOnlyList<double> heights, double availableHeight)
    {
        if (heights is null || availableHeight <= 0)
            return 0;

        double used = 0;
        int count = 0;
        foreach (double height in heights)
        {
            if (height < 0 || used + height > availableHeight + Tolerance)
                break;

            used += height;
            count++;
        }

        return count;
    }

    /// <summary>
    /// Равномерный шаг между записями и краями области: при вертикальном центрировании
    /// StackPanel одинаковые промежутки получаются сверху, между записями и снизу.
    /// </summary>
    public static double ComputeEvenSpacing(
        IReadOnlyList<double> heights,
        int visibleCount,
        double availableHeight)
    {
        if (heights is null || visibleCount <= 0 || availableHeight <= 0)
            return 0;

        double used = 0;
        int count = Math.Min(visibleCount, heights.Count);
        for (int i = 0; i < count; i++)
            used += heights[i];

        return Math.Max(0, availableHeight - used) / (count + 1);
    }
}
