using System;
using Avalonia;

namespace Kageyomi.App.Views.MainMenu;

/// <summary>
/// Параметры адаптивной компоновки статического главного меню.
/// Все координаты заданы в виртуальном пространстве 1920×1080 по утверждённому концепту.
/// </summary>
public readonly record struct MainMenuPlacement(
    Rect LandscapeRect,
    double StageScale,
    double StageOffsetX,
    double StageOffsetY,
    double WashiExtensionStrength = 0.0);

public static class MainMenuLayout
{
    public const double VirtualWidth = 1920.0;
    public const double VirtualHeight = 1080.0;
    public const double LandscapeAspect = 1672.0 / 941.0;

    // Положение и размер утверждённого логотипа KAGEYOMI: 572×169 (86,7% от 660×195,
    // пропорции сохранены), с просветом от ветвей сакуры и ближе к списку пунктов.
    public const double LogoLeft = 126.0;
    public const double LogoTop = 155.0;
    public const double LogoWidth = 572.0;
    public const double LogoHeight = 169.0;

    // Вертикальная колонка навигации под логотипом на светлой бумаге васи.
    public const double ItemsLeft = 118.0;
    public const double ItemsTop = 354.0;
    public const double RowHeight = 74.0;
    public const double RowSpacing = 4.0;
    public const double GlyphHeight = 66.0;
    public const double ItemMinWidth = 440.0;

    // Универсальный чёрный мазок наведения (Этап I.1: высота -16%, ширина -7.5%, единый размер для всех 6 пунктов).
    public const double StrokeWidth = 606.0;
    public const double StrokeHeight = 92.0;
    public static Thickness StrokeMargin { get; } = new(-96.0, 0.0, 0.0, 0.0);

    // Границы значимой области интерфейса в виртуальной системе (для безопасных отступов).
    public const double UiLeft = 44.0;
    public const double UiTop = 120.0;
    public const double UiRight = 768.0;
    public const double UiBottom = 936.0;
    // Тренировка временно исключена из пользовательской навигации (отдельное продуктовое решение).
    public const int ItemCount = 6;

    /// <summary>
    /// Рассчитывает неискажающее размещение пейзажа (UniformToFill) и равномерный масштаб
    /// блока интерфейса под произвольный размер окна/экрана.
    /// </summary>
    public static MainMenuPlacement Compute(Size viewport)
    {
        var width = Math.Max(1.0, viewport.Width);
        var height = Math.Max(1.0, viewport.Height);
        var viewAspect = width / height;

        // 1. Пейзаж: всегда без искажения пропорций (1672:941).
        double bgWidth;
        double bgHeight;
        double bgX;
        double bgY;
        double washiStrength = 0.0;
        if (viewAspect >= LandscapeAspect)
        {
            // Более широкое окно (ultrawide > 16:9): заполняем по ширине, центрируем по вертикали.
            bgWidth = width;
            bgHeight = width / LandscapeAspect;
            bgX = 0.0;
            bgY = (height - bgHeight) * 0.5;
        }
        else
        {
            // Более узкое окно (< 16:9): приоритет читаемости навигации — умеренно смещаем пейзаж,
            // чтобы тёмные горы не уходили под длинные подписи меню.
            bgHeight = height;
            bgWidth = height * LandscapeAspect;
            var excessW = bgWidth - width;
            bgX = -Math.Min(excessW * 0.35, bgWidth * 0.085);
            bgY = 0.0;
            washiStrength = Math.Clamp((LandscapeAspect - viewAspect) / (LandscapeAspect - 4.0 / 3.0), 0.0, 1.0);
        }

        // 2. Блок интерфейса: равномерное масштабирование виртуального холста 1920×1080.
        var baseScale = height / VirtualHeight;
        double stageScale;
        double offsetX = 0.0;
        double offsetY = 0.0;

        if (viewAspect >= LandscapeAspect)
        {
            // На 16:9 и более широких соотношениях масштаб задаётся высотой окна;
            // на 16:9 offset == (0, 0) — точное соответствие утверждённому концепту.
            stageScale = baseScale;
            offsetX = 0.0;
            offsetY = 0.0;
        }
        else
        {
            // На узких окнах плавно уменьшаем масштаб пропорционально доступной ширине,
            // чтобы логотип и все 6 пунктов оставались на светлой бумаге васи.
            var safeMargin = Math.Min(24.0, width * 0.025);
            var maxScaleByWidth = (width - safeMargin * 2.0) / (UiRight - UiLeft);
            var widthScale = (width / VirtualWidth) * 1.06;
            stageScale = Math.Min(baseScale, Math.Min(widthScale, maxScaleByWidth));

            if (stageScale < baseScale)
            {
                var uiHeight = (UiBottom - UiTop) * stageScale;
                var scaledTop = UiTop * stageScale;
                var targetTop = Math.Max(safeMargin, (height - uiHeight) * 0.44);
                offsetY = targetTop - scaledTop;
                offsetX = Math.Max(-UiLeft * stageScale + safeMargin, (safeMargin - UiLeft * stageScale) * washiStrength);
            }
        }

        return new MainMenuPlacement(
            new Rect(bgX, bgY, bgWidth, bgHeight),
            stageScale,
            offsetX,
            offsetY,
            washiStrength);
    }
}
