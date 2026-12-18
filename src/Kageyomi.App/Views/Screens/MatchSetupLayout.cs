using System;
using Avalonia;

namespace Kageyomi.App.Views.Screens;

/// <summary>
/// Компоновка финального экрана подготовки по концепту-живописи.
/// 16:9 — базовые координаты концепта (1920×1080): крупный заголовок сверху,
/// два имени-мазка слева/справа от бойцов, крупные кнопки в нижних углах.
/// Более узкие окна подтягивают поля и кнопки внутрь и уменьшают поля, чтобы
/// мазки не наезжали на силуэты; очень узкие/квадратные — 16:9-сцена по ширине
/// с тёплыми полями васи.
/// </summary>
internal readonly record struct MatchSetupMetrics(
    double Scale,
    double StageWidth,
    double StageHeight,
    bool Letterboxed,
    double CropX,
    double CropY,
    double TitleTop,
    double TitleFontSize,
    double UnderlineWidth,
    Rect LeftField,
    Rect RightField,
    double FieldFontSize,
    double FieldHorizontalPadding,
    Rect BackButton,
    Rect StartButton);

internal static class MatchSetupLayout
{
    public const double StageWidth = 1920.0;
    public const double StageHeight = 1080.0;

    // Ниже этого соотношения cover-кадр оставил бы от полей у бойцов слишком мало места:
    // переходим на 16:9-сцену по ширине с бумажными полями сверху/снизу.
    public const double LetterboxAspect = 1.30;

    public const double TitleBaseFontSize = 126.0;
    public const double TitleMinFontSize = 72.0;
    public const double TitleBaseTop = 42.0;
    public const double TitleEdgeGap = 20.0;
    public const double TitleWidthPerFont = 5.95; // измеренная ширина «Подготовка к бою» Caveat Bold
    public const double UnderlineBaseWidth = 360.0;

    public const double FieldBaseWidth = 430.0;
    public const double FieldBaseHeight = 80.0;
    public const double FieldHeightPerWidth = FieldBaseHeight / FieldBaseWidth;
    public const double FieldCenterY = 600.0;
    public const double FieldBaseMargin = 60.0;
    public const double FieldMinMargin = 20.0;
    public const double FieldBaseEnd = 490.0;
    public const double FieldSafeEnd = 525.0;
    // Caveat Bold визуально сопоставим с прежним Lora SemiBold 32: рукописный
    // глиф уже при том же кегле, поэтому база увеличена до 42.
    public const double FieldBaseFontSize = 42.0;
    // Безопасный внутренний отступ текста: держит вьюпорт имени строго внутри
    // плотной окрашенной части мазка, не доходя до рваных краёв.
    public const double FieldBasePaddingX = 42.0;

    public const double ButtonWidth = 360.0;
    public const double ButtonHeight = 88.0;
    public const double ButtonBaseMargin = 40.0;
    public const double ButtonMinMargin = 18.0;
    public const double ButtonBaseBottomMargin = 50.0;
    public const double ButtonEdgeGap = 20.0;
    public const double ButtonFontSize = 56.0;

    public static MatchSetupMetrics Compute(Size viewport)
    {
        var width = Math.Max(1.0, viewport.Width);
        var height = Math.Max(1.0, viewport.Height);
        var aspect = width / height;

        var letterboxed = aspect < LetterboxAspect;
        double scale;
        double cropX;
        double cropY;

        if (letterboxed)
        {
            // 16:9 целиком по ширине; сверху/снизу — тёплые поля васи (фон окна).
            scale = width / StageWidth;
            cropX = 0.0;
            cropY = 0.0;
        }
        else
        {
            // Cover: фон и интерфейс в одной системе координат; обрезка симметрична.
            scale = Math.Max(width / StageWidth, height / StageHeight);
            cropX = Math.Max(0.0, (StageWidth - width / scale) / 2.0);
            cropY = Math.Max(0.0, (StageHeight - height / scale) / 2.0);
        }

        var visibleWidth = StageWidth - 2.0 * cropX;

        // Заголовок: крупная каллиграфия; при широком/коротком окне опускается
        // внутрь видимой области, при узком — при необходимости уменьшается.
        var titleTop = Math.Max(TitleBaseTop, cropY + TitleEdgeGap);
        var titleFont = Math.Clamp((visibleWidth - 90.0) / TitleWidthPerFont, TitleMinFontSize, TitleBaseFontSize);
        var underlineWidth = UnderlineBaseWidth * (titleFont / TitleBaseFontSize);

        // Поля имён: строго зеркальные координаты относительно x=960; размеры
        // считаются по реальным видимым границам мазков (текстуры обрезаны по alpha).
        double fieldLeft;
        double fieldWidth;
        if (letterboxed)
        {
            fieldLeft = FieldBaseMargin;
            fieldWidth = FieldBaseWidth;
        }
        else
        {
            var narrow = Math.Clamp(cropX / 240.0, 0.0, 1.0); // 0 при 16:9, 1 при 4:3 и уже
            var margin = FieldBaseMargin - (FieldBaseMargin - FieldMinMargin) * narrow;
            var end = FieldBaseEnd + (FieldSafeEnd - FieldBaseEnd) * narrow;
            fieldLeft = cropX + margin;
            fieldWidth = Math.Max(120.0, end - fieldLeft);
        }

        var fieldHeight = fieldWidth * FieldHeightPerWidth;
        var fieldY = FieldCenterY - fieldHeight / 2.0;
        var leftField = new Rect(fieldLeft, fieldY, fieldWidth, fieldHeight);
        var rightField = new Rect(StageWidth - fieldLeft - fieldWidth, fieldY, fieldWidth, fieldHeight);
        var fieldScale = fieldWidth / FieldBaseWidth;
        var fieldFont = FieldBaseFontSize * fieldScale;
        var fieldPadding = FieldBasePaddingX * fieldScale;

        // Кнопки: крупные, по нижним углам; при обрезке/нехватке места сдвигаются
        // внутрь видимой области, сохраняя зеркальность и размер.
        double buttonInset;
        double buttonTop;
        if (letterboxed)
        {
            buttonInset = ButtonBaseMargin;
            buttonTop = StageHeight - ButtonBaseBottomMargin - ButtonHeight;
        }
        else
        {
            var narrow = Math.Clamp(cropX / 240.0, 0.0, 1.0);
            buttonInset = cropX + ButtonBaseMargin - (ButtonBaseMargin - ButtonMinMargin) * narrow;
            var bottomMargin = Math.Max(ButtonBaseBottomMargin, cropY + ButtonEdgeGap);
            buttonTop = StageHeight - bottomMargin - ButtonHeight;
        }

        var backButton = new Rect(buttonInset, buttonTop, ButtonWidth, ButtonHeight);
        var startButton = new Rect(StageWidth - buttonInset - ButtonWidth, buttonTop, ButtonWidth, ButtonHeight);

        return new MatchSetupMetrics(
            scale,
            StageWidth * scale,
            StageHeight * scale,
            letterboxed,
            cropX,
            cropY,
            titleTop,
            titleFont,
            underlineWidth,
            leftField,
            rightField,
            fieldFont,
            fieldPadding,
            backButton,
            startButton);
    }
}
