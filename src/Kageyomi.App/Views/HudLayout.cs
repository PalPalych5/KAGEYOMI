using System;

namespace Kageyomi.App.Views;

internal readonly record struct HudLayoutMetrics(
    double WindowWidth,
    string BreakpointClass,
    double Reserve,
    double ToolButtonsFootprint,
    double IslandMaxWidth,
    double IslandHorizontalPadding,
    double CenterWidth,
    double InnerColumnSpacing,
    bool UsesCompactGrid)
{
    public const double PlayerNameRowHorizontalMargin = 6.0;
    public const double MinGapPlayer2ToCamera = 12.0;

    public double LeftReserve => Reserve;
    public double RightReserve => Reserve;
    public double CenterLaneWidth => Math.Max(0, WindowWidth - 2 * Reserve);
    public double IslandWidth => Math.Min(CenterLaneWidth, IslandMaxWidth);
    public double IslandLeftX => (WindowWidth - IslandWidth) / 2.0;
    public double IslandRightX => (WindowWidth + IslandWidth) / 2.0;
    public double InnerWidth => Math.Max(0, IslandWidth - 2 * IslandHorizontalPadding);
    public double PlayerHudWidth => Math.Max(0, (InnerWidth - CenterWidth - 2 * InnerColumnSpacing) / 2.0);
    public double CenterHudCenterX => WindowWidth / 2.0;
    public double CameraButtonLeftX => WindowWidth - ToolButtonsFootprint;
    public double Player2NameRightX => IslandRightX - IslandHorizontalPadding - PlayerNameRowHorizontalMargin;
    public double GapPlayer2ToCamera => CameraButtonLeftX - Player2NameRightX;
}

internal static class HudLayout
{
    public const double XlMinWidth = 1320.0;
    public const double LgMinWidth = 1080.0;
    public const double MdMinWidth = 1020.0;

    public static HudLayoutMetrics Compute(double windowWidth)
    {
        if (windowWidth >= XlMinWidth)
        {
            return new HudLayoutMetrics(
                WindowWidth: windowWidth,
                BreakpointClass: "hud-xl",
                Reserve: 112.0,
                ToolButtonsFootprint: 42.0 + 8.0 + 42.0 + 14.0,
                IslandMaxWidth: 1176.0,
                IslandHorizontalPadding: 64.0,
                CenterWidth: 248.0,
                InnerColumnSpacing: 16.0,
                UsesCompactGrid: false);
        }

        if (windowWidth >= LgMinWidth)
        {
            return new HudLayoutMetrics(
                WindowWidth: windowWidth,
                BreakpointClass: "hud-lg",
                Reserve: 112.0,
                ToolButtonsFootprint: 42.0 + 8.0 + 42.0 + 14.0,
                IslandMaxWidth: 1072.0,
                IslandHorizontalPadding: 36.0,
                CenterWidth: 236.0,
                InnerColumnSpacing: 12.0,
                UsesCompactGrid: false);
        }

        if (windowWidth >= MdMinWidth)
        {
            return new HudLayoutMetrics(
                WindowWidth: windowWidth,
                BreakpointClass: "hud-md",
                Reserve: 98.0,
                ToolButtonsFootprint: 38.0 + 6.0 + 38.0 + 10.0,
                IslandMaxWidth: 876.0,
                IslandHorizontalPadding: 28.0,
                CenterWidth: 216.0,
                InnerColumnSpacing: 8.0,
                UsesCompactGrid: false);
        }

        return new HudLayoutMetrics(
            WindowWidth: windowWidth,
            BreakpointClass: "hud-sm",
            Reserve: 82.0,
            ToolButtonsFootprint: 33.0 + 5.0 + 33.0 + 6.0,
            IslandMaxWidth: double.PositiveInfinity,
            IslandHorizontalPadding: 22.0,
            CenterWidth: 188.0,
            InnerColumnSpacing: 4.0,
            UsesCompactGrid: true);
    }
}
