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
    bool ShowHistory)
{
    public double ActionLayoutLeft => Math.Max(0, (WindowWidth - ActionLayoutWidth) / 2.0);
    public double ActionTrayLeft => Math.Max(0, (WindowWidth - ActionWidth) / 2.0);
    public double TopRowLeft => Math.Max(0, (WindowWidth - TopRowWidth) / 2.0);
    public double HistoryLeft => TopRowLeft;
    public double ChoicesLeft => TopRowLeft + (ShowHistory ? HistoryWidth + HistoryGap : 0);
}

internal static class BattleDeckLayout
{
    public const double ActionHorizontalInset = 24.0;
    public const double MaxActionWidth = 1192.0;
    public const double NormalActionContentMaxWidth = 980.0;
    public const double CompactActionContentMaxWidth = 820.0;
    public const double CompactCatalogBelowWidth = 1080.0;
    public const double HistoryMaxWidth = 292.0;
    public const double HistoryMinWidth = 240.0;
    public const double HistoryGap = 16.0;

    public static BattleDeckLayoutMetrics Compute(double width, bool hasHistory = false)
    {
        if (width <= 0)
            return new BattleDeckLayoutMetrics(0, 0, 0, 0, 0, HistoryGap, 0, false);

        var actionWidth = Math.Min(MaxActionWidth, Math.Max(0, width - ActionHorizontalInset));
        var actionContentMaxWidth = width < CompactCatalogBelowWidth
            ? CompactActionContentMaxWidth
            : NormalActionContentMaxWidth;
        var choicesWidth = Math.Min(actionWidth, actionContentMaxWidth);

        var availableTopWidth = Math.Max(0, width - ActionHorizontalInset);
        var availableHistoryWidth = Math.Max(
            0,
            availableTopWidth - choicesWidth - HistoryGap);
        var showHistory = hasHistory && availableHistoryWidth >= HistoryMinWidth;
        var historyWidth = showHistory
            ? Math.Min(HistoryMaxWidth, availableHistoryWidth)
            : 0;
        var topRowWidth = choicesWidth + (showHistory ? HistoryGap + historyWidth : 0);
        var actionLayoutWidth = Math.Max(actionWidth, topRowWidth);

        return new BattleDeckLayoutMetrics(
            width,
            actionWidth,
            actionLayoutWidth,
            choicesWidth,
            historyWidth,
            HistoryGap,
            topRowWidth,
            showHistory);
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
}
