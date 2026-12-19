using System;

namespace Kageyomi.App.Views.Screens;

/// <summary>
/// Вычисленные параметры компоновки экрана настроек для конкретного размера окна.
/// </summary>
public readonly record struct SettingsLayoutMetrics(
    bool IsTwoColumn,
    bool UseScrollableBody,
    bool IsCompact,
    double SheetWidth,
    double SheetHeight,
    double ContentMarginHorizontal,
    double ContentMarginTop,
    double ContentMarginBottom,
    double TitleFontSize,
    double GroupTitleFontSize,
    double ValueColumnWidth,
    double SliderTrackWidth);

/// <summary>
/// Чистый расчёт адаптивной компоновки экрана настроек без зависимости от UI-дерева.
/// На широких окнах с активной секцией «Звук» используется двухколоночный альбомный
/// лист; на узких (например, 800×600) — одноколоночная прокручиваемая раскладка,
/// сохраняющая читаемый размер шрифта.
/// </summary>
public static class SettingsLayout
{
    public const double TwoColumnMinWidth = 980.0;

    public static SettingsLayoutMetrics Calculate(double viewportWidth, double viewportHeight, bool showAudio)
    {
        var safeWidth = Math.Max(320.0, viewportWidth);
        var safeHeight = Math.Max(320.0, viewportHeight);

        if (!showAudio)
        {
            var isCompact = safeWidth < 700 || safeHeight < 620;
            var marginX = isCompact ? 18.0 : 28.0;
            var marginY = isCompact ? 16.0 : 24.0;
            var targetWidth = Math.Min(640.0, Math.Max(520.0, safeWidth - marginX * 2));
            var targetHeight = Math.Min(568.0, Math.Max(460.0, safeHeight - marginY * 2));

            return new SettingsLayoutMetrics(
                IsTwoColumn: false,
                UseScrollableBody: false,
                IsCompact: isCompact,
                SheetWidth: targetWidth,
                SheetHeight: targetHeight,
                ContentMarginHorizontal: 52.0,
                ContentMarginTop: 42.0,
                ContentMarginBottom: 40.0,
                TitleFontSize: 48.0,
                GroupTitleFontSize: 28.0,
                ValueColumnWidth: 204.0,
                SliderTrackWidth: 156.0);
        }

        if (safeWidth >= TwoColumnMinWidth)
        {
            var isMedium = safeWidth < 1180;
            var marginX = isMedium ? 24.0 : 38.0;
            var marginY = safeHeight < 700 ? 22.0 : 30.0;

            var maxW = Math.Min(1160.0, safeWidth - marginX * 2);
            var maxH = Math.Min(610.0, safeHeight - marginY * 2);

            // Ориентируемся на пропорции альбомного листа washi_sheet_confirm (814×550 ≈ 1.48),
            // сохраняя компактную высоту без лишних пустот и достаточный нижний отступ футера.
            var sheetWidth = maxW;
            var sheetHeight = Math.Min(maxH, sheetWidth / 1.92);
            if (sheetHeight < 520 && maxH >= 520)
            {
                sheetHeight = Math.Min(maxH, 560);
                sheetWidth = Math.Min(maxW, sheetHeight * 2.02);
            }

            return new SettingsLayoutMetrics(
                IsTwoColumn: true,
                UseScrollableBody: false,
                IsCompact: isMedium,
                SheetWidth: Math.Round(sheetWidth),
                SheetHeight: Math.Round(sheetHeight),
                ContentMarginHorizontal: isMedium ? 44.0 : 58.0,
                ContentMarginTop: isMedium ? 34.0 : 38.0,
                ContentMarginBottom: isMedium ? 46.0 : 54.0,
                TitleFontSize: isMedium ? 44.0 : 50.0,
                GroupTitleFontSize: isMedium ? 29.0 : 33.0,
                ValueColumnWidth: isMedium ? 168.0 : 190.0,
                SliderTrackWidth: isMedium ? 128.0 : 154.0);
        }

        // Узкое окно с секцией звука (например, 800×600): одна колонка с прокруткой,
        // чтобы не сжимать шрифты до нечитаемого размера.
        var narrowMarginX = 22.0;
        var narrowMarginY = 16.0;
        var narrowWidth = Math.Min(660.0, Math.Max(460.0, safeWidth - narrowMarginX * 2));
        var narrowHeight = Math.Min(568.0, Math.Max(420.0, safeHeight - narrowMarginY * 2));

        return new SettingsLayoutMetrics(
            IsTwoColumn: false,
            UseScrollableBody: true,
            IsCompact: true,
            SheetWidth: Math.Round(narrowWidth),
            SheetHeight: Math.Round(narrowHeight),
            ContentMarginHorizontal: 46.0,
            ContentMarginTop: 28.0,
            ContentMarginBottom: 38.0,
            TitleFontSize: 40.0,
            GroupTitleFontSize: 27.0,
            ValueColumnWidth: 184.0,
            SliderTrackWidth: 146.0);
    }
}
