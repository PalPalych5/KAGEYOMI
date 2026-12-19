using System;

namespace Kageyomi.App.Views.Screens;

/// <summary>
/// Метрики отзывчивой компоновки экранов создания LAN-матча и подключения.
/// 1920×1080 задаёт просторную шкалу, а на 1280×720, 1024×768 и 800×600 поля,
/// подписи и угловые кнопки уменьшаются по высоте/ширине, не превращаясь в
/// нечитаемую миниатюру. Пейзаж остаётся полноэкранным фоном.
/// </summary>
internal readonly record struct LanSetupMetrics(
    double HorizontalMargin,
    double TopMargin,
    double BottomMargin,
    double TitleFont,
    double SubtitleFont,
    double LabelFont,
    double FieldFont,
    double FieldHeight,
    double FieldPaddingX,
    double LabelGap,
    double FieldBlockGap,
    double ErrorFont,
    double ErrorLineHeight,
    double ErrorReserve,
    double ErrorHeadingFont,
    double ErrorDetailFont,
    double ErrorDetailLineHeight,
    double ErrorBlockGap,
    double FormWidth,
    double PortWidth,
    double ColumnGap,
    double JoinWidth,
    double HostContentWidth,
    double AddressWidth,
    double AddressHeadingFont,
    double AddressFont,
    double AddressMetaFont,
    double AddressRowHeight,
    double AddressRowGap,
    double AddressViewportHeight,
    double CopyFont,
    double CopyActionWidth,
    double ButtonFont,
    double ButtonWidth,
    double ButtonHeight,
    double StatusHeadingFont,
    double StatusDetailFont)
{
    /// <summary>Ширина правой колонки адресов: остаток строки хоста после формы и зазора.</summary>
    public double AddressColumnWidth => Math.Max(0, HostContentWidth - FormWidth - ColumnGap);
}

internal static class LanSetupLayout
{
    public static LanSetupMetrics Compute(double width, double height)
    {
        width = Math.Max(1.0, width);
        height = Math.Max(1.0, height);

        var horizontalMargin = Clamp(width * 0.05, 28.0, 96.0);
        var topMargin = Clamp(height * 0.052, 22.0, 56.0);
        var bottomMargin = Clamp(height * 0.036, 18.0, 40.0);

        var titleFont = Clamp(width * 0.060, 52.0, 118.0);
        var subtitleFont = Clamp(width * 0.0145, 18.0, 28.0);
        var labelFont = Clamp(width * 0.013, 18.0, 26.0);
        var fieldFont = Clamp(width * 0.024, 26.0, 46.0);
        var fieldHeight = Clamp(height * 0.078, 52.0, 88.0);
        var fieldPaddingX = Clamp(width * 0.018, 18.0, 36.0);

        var errorFont = Clamp(width * 0.0105, 15.0, 20.0);
        var errorLine = Round(errorFont * 1.32);
        var errorReserve = Math.Ceiling(errorLine + 2.0);
        var errorHeadingFont = Clamp(width * 0.022, 28.0, 40.0);
        var errorDetailFont = Clamp(width * 0.0105, 15.0, 19.0);
        var errorDetailLine = Round(errorDetailFont * 1.35);

        var availableWidth = Math.Max(1.0, width - 2.0 * horizontalMargin);
        var hostContentWidth = Math.Min(availableWidth, 1320.0);
        var formWidth = Clamp(width * 0.30, 310.0, 520.0);
        var columnGap = Clamp(width * 0.048, 28.0, 90.0);
        var portWidth = Clamp(formWidth * 0.45, 144.0, 232.0);
        // Одна колонка примерно на 18% шире имени-мазка хоста: достаточно для
        // сообщений валидации, но не превращается в три гигантских красных ленты.
        var joinWidth = Clamp(formWidth * 1.18, 380.0, 600.0);

        var addressHeadingFont = Clamp(width * 0.014, 18.0, 27.0);
        var addressFont = Clamp(width * 0.019, 20.0, 34.0);
        var addressMetaFont = Clamp(width * 0.0115, 14.0, 18.0);
        var addressRowHeight = Clamp(height * 0.066, 50.0, 72.0);
        // Строка должна вмещать адрес и метаданные по фактической высоте шрифтов,
        // иначе ScrollViewer начинает прокручивать уже три строки вместо показа
        // первых трёх адресов без прокрутки.
        var metaLines = width < 900.0 ? 2.7 : 1.35;
        addressRowHeight = Math.Max(
            addressRowHeight,
            Round(addressFont * 1.4 + addressMetaFont * metaLines + 4.0));
        var addressRowGap = Clamp(height * 0.009, 5.0, 10.0);
        // Три строки целиком; следующий адрес появляется только при прокрутке.
        // На минимальном окне шрифтовые метрики дают небольшой запас снизу;
        // +3 px не показывают четвёртую строку, но убирают ложную прокрутку трёх.
        var addressViewport = Round(
            (addressRowHeight + addressRowGap) * 3.0 + (width < 900.0 ? 3.0 : 1.0));
        var copyFont = Clamp(width * 0.014, 16.0, 23.0);
        var copyWidth = Clamp(width * 0.079, 112.0, 152.0);

        var buttonFont = Clamp(width * 0.0292, 30.0, 56.0);
        var buttonWidth = Round(buttonFont * 360.0 / 56.0);
        var buttonHeight = Round(buttonFont * 88.0 / 56.0);

        var statusHeadingFont = Clamp(width * 0.027, 28.0, 48.0);
        var statusDetailFont = Clamp(width * 0.0128, 17.0, 24.0);

        return new LanSetupMetrics(
            Round(horizontalMargin),
            Round(topMargin),
            Round(bottomMargin),
            Round(titleFont),
            Round(subtitleFont),
            Round(labelFont),
            Round(fieldFont),
            Round(fieldHeight),
            Round(fieldPaddingX),
            Round(Clamp(height * 0.0045, 2.0, 5.0)),
            Round(Clamp(height * 0.011, 6.0, 12.0)),
            Round(errorFont),
            errorLine,
            errorReserve,
            Round(errorHeadingFont),
            Round(errorDetailFont),
            errorDetailLine,
            Round(Clamp(height * 0.009, 5.0, 10.0)),
            Round(formWidth),
            Round(portWidth),
            Round(columnGap),
            Round(joinWidth),
            Round(hostContentWidth),
            Round(hostContentWidth - formWidth - columnGap),
            Round(addressHeadingFont),
            Round(addressFont),
            Round(addressMetaFont),
            Round(addressRowHeight),
            Round(addressRowGap),
            addressViewport,
            Round(copyFont),
            Round(copyWidth),
            Round(buttonFont),
            buttonWidth,
            buttonHeight,
            Round(statusHeadingFont),
            Round(statusDetailFont));
    }

    private static double Clamp(double value, double minimum, double maximum) =>
        Math.Clamp(value, minimum, maximum);

    private static double Round(double value) =>
        Math.Round(value, 2, MidpointRounding.AwayFromZero);
}
