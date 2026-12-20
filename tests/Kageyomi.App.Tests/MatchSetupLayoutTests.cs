using System;
using Avalonia;
using Kageyomi.App.Views.Screens;
using SkiaSharp;
using Xunit;

namespace Kageyomi.App.Tests;

/// <summary>
/// Геометрия финального экрана подготовки по концепту: крупный заголовок,
/// два зеркальных поля-мазка слева/справа от бойцов, крупные кнопки в нижних
/// углах. Проверяются пропорции 16:9, адаптация 16:10/4:3, letterbox для
/// квадратных окон, отсутствие наезда на бойцов и контраст типографики.
/// </summary>
public sealed class MatchSetupLayoutTests
{
    private static readonly string Root = FindRepoRoot();
    private static readonly Size FullHd = new(1920, 1080);
    private static readonly Size Hd = new(1280, 720);

    // --- Базовый концепт 16:9 ---

    [Fact]
    public void Concept16By9_FieldsAreMirroredBesideFighters()
    {
        var m = MatchSetupLayout.Compute(FullHd);

        Assert.False(m.Letterboxed);
        Assert.Equal(1.0, m.Scale, 6);
        Assert.Equal(0.0, m.CropX, 6);
        Assert.Equal(0.0, m.CropY, 6);

        Assert.Equal(new Rect(60, 560, 430, 80), m.LeftField);
        Assert.Equal(new Rect(1430, 560, 430, 80), m.RightField);
        AssertFieldSymmetry(m);
    }

    [Fact]
    public void Concept16By9_ButtonsAreLargeAndSitInBottomCorners()
    {
        var m = MatchSetupLayout.Compute(FullHd);

        Assert.Equal(new Rect(40, 942, 360, 88), m.BackButton);
        Assert.Equal(new Rect(1520, 942, 360, 88), m.StartButton);
        AssertButtonSymmetry(m);

        // Нижний край видимого мазка — на 1030, зазор до нижней границы 50.
        Assert.Equal(1030.0, m.BackButton.Bottom, 6);
        Assert.Equal(50.0, 1080.0 - m.BackButton.Bottom, 6);
        Assert.Equal(40.0, m.BackButton.X, 6);
        Assert.Equal(40.0, 1920.0 - m.StartButton.Right, 6);
    }

    [Fact]
    public void Concept16By9_TitleIsLargeAndSeparatedFromFields()
    {
        var m = MatchSetupLayout.Compute(FullHd);

        Assert.Equal(42.0, m.TitleTop, 6);
        Assert.Equal(126.0, m.TitleFontSize, 6);
        Assert.Equal(360.0, m.UnderlineWidth, 6);

        // Старые размеры (104/42/220×72) увеличены до пропорций концепта.
        Assert.True(m.TitleFontSize >= 120.0);
        Assert.True(m.FieldFontSize >= 30.0);
        Assert.Equal(MatchSetupLayout.ButtonFontSize, 56.0);
        Assert.True(MatchSetupLayout.ButtonWidth >= 350.0);
        Assert.True(MatchSetupLayout.ButtonHeight >= 84.0);

        // Заголовок заканчивается выше полей: запас на глифы/подчёркивание/ошибку.
        Assert.True(m.TitleTop + 190.0 < m.LeftField.Y);
        Assert.True(m.LeftField.Bottom < m.BackButton.Y);
    }

    [Fact]
    public void FieldsAndButtons_ClearFighterSilhouettesAndEachOther()
    {
        // Силуэты в полосе полей: синий начинается ~570, красный заканчивается ~1371;
        // ноги/ступни бойцов заканчиваются ~897. Зоны с запасом:
        const double blueKeepOut = 540.0;
        const double redKeepOut = 1380.0;
        const double feetBottom = 900.0;

        foreach (var size in new[]
                 {
                     new Size(1920, 1080), Hd, new Size(1366, 768), new Size(1536, 793),
                     new Size(1120, 760), new Size(1024, 768), new Size(800, 600),
                     new Size(1200, 600), new Size(800, 800)
                 })
        {
            var m = MatchSetupLayout.Compute(size);

            Assert.True(m.LeftField.Right <= blueKeepOut + 0.001,
                $"{size}: левое поле {m.LeftField} заходит на синего бойца.");
            Assert.True(m.RightField.X >= redKeepOut - 0.001,
                $"{size}: правое поле {m.RightField} заходит на красного бойца.");
            Assert.True(m.BackButton.Y >= feetBottom - 0.001,
                $"{size}: левая кнопка {m.BackButton} заходит на ноги бойцов.");
            Assert.True(m.StartButton.Y >= feetBottom - 0.001,
                $"{size}: правая кнопка {m.StartButton} заходит на ноги бойцов.");

            AssertNoOverlap(m.LeftField, m.RightField);
            AssertNoOverlap(m.LeftField, m.BackButton);
            AssertNoOverlap(m.LeftField, m.StartButton);
            AssertNoOverlap(m.RightField, m.BackButton);
            AssertNoOverlap(m.RightField, m.StartButton);
            AssertNoOverlap(m.BackButton, m.StartButton);
            Assert.True(m.RightField.Bottom < m.BackButton.Y, $"{size}: поля и кнопки пересекаются по вертикали.");
        }
    }

    [Fact]
    public void FieldsAndButtons_StayInsideVisibleAreaOnAllSupportedSizes()
    {
        foreach (var size in new[]
                 {
                     new Size(1920, 1080), Hd, new Size(1366, 768), new Size(1536, 793),
                     new Size(1120, 760), new Size(1024, 768), new Size(800, 600),
                     new Size(1200, 600), new Size(800, 800)
                 })
        {
            var m = MatchSetupLayout.Compute(size);
            var left = m.CropX;
            var right = 1920.0 - m.CropX;
            var top = m.CropY;
            var bottom = 1080.0 - m.CropY;

            foreach (var rect in new[] { m.LeftField, m.RightField, m.BackButton, m.StartButton })
            {
                Assert.True(rect.X >= left - 0.001, $"{size}: {rect} выходит влево из видимой зоны {left}.");
                Assert.True(rect.Right <= right + 0.001, $"{size}: {rect} выходит вправо из видимой зоны {right}.");
                Assert.True(rect.Y >= top - 0.001, $"{size}: {rect} выходит вверх из видимой зоны {top}.");
                Assert.True(rect.Bottom <= bottom + 0.001, $"{size}: {rect} выходит вниз из видимой зоны {bottom}.");
            }

            Assert.True(m.TitleTop >= top + 19.9, $"{size}: заголовок срезан сверху.");
        }
    }

    // --- Адаптация к другим пропорциям ---

    [Fact]
    public void Hd16By9_ScalesStageExactlyWithoutLetterbox()
    {
        var m = MatchSetupLayout.Compute(Hd);

        Assert.False(m.Letterboxed);
        Assert.Equal(1280.0, m.StageWidth, 6);
        Assert.Equal(720.0, m.StageHeight, 6);
        Assert.Equal(0.0, m.CropX, 6);
        Assert.Equal(0.0, m.CropY, 6);
        Assert.Equal(new Rect(60, 560, 430, 80), m.LeftField);
        Assert.Equal(new Rect(40, 942, 360, 88), m.BackButton);
    }

    [Fact]
    public void Maximized1536By793_KeepsTitleAndButtonsInsideVerticalCrop()
    {
        var m = MatchSetupLayout.Compute(new Size(1536, 793));

        Assert.False(m.Letterboxed);
        Assert.Equal(0.8, m.Scale, 6);
        Assert.Equal(0.0, m.CropX, 6);
        Assert.InRange(m.CropY, 44.0, 45.0);

        // Заголовок опускается за линию обрезки; кнопки поднимаются над ней.
        Assert.True(m.TitleTop > m.CropY + 19.9);
        Assert.Equal(new Rect(60, 560, 430, 80), m.LeftField);
        Assert.Equal(64.375, m.TitleTop, 3);
        Assert.Equal(927.625, m.BackButton.Y, 3);
        Assert.Equal(1015.625, m.BackButton.Bottom, 3);
        Assert.True(m.BackButton.Bottom <= 1080.0 - m.CropY - 19.9);
    }

    [Fact]
    public void WideShort1200By600_KeepsFieldsAndRaisesButtons()
    {
        var m = MatchSetupLayout.Compute(new Size(1200, 600));

        Assert.False(m.Letterboxed);
        Assert.Equal(0.625, m.Scale, 6);
        Assert.Equal(0.0, m.CropX, 6);
        Assert.Equal(60.0, m.CropY, 6);
        Assert.Equal(80.0, m.TitleTop, 6);
        Assert.Equal(new Rect(60, 560, 430, 80), m.LeftField);
        Assert.Equal(912.0, m.BackButton.Y, 6);
        Assert.Equal(1000.0, m.BackButton.Bottom, 6);
        Assert.True(m.BackButton.Bottom <= 1080.0 - m.CropY - 19.9);
    }

    [Fact]
    public void Narrow16By10_ShrinksAndMovesFieldsInwardSymmetrically()
    {
        var m = MatchSetupLayout.Compute(new Size(1120, 760));

        Assert.False(m.Letterboxed);
        Assert.InRange(m.CropX, 163.0, 165.0);
        Assert.InRange(m.LeftField.Width, 315.0, 320.0);
        Assert.InRange(m.LeftField.Height, 58.0, 60.0);
        Assert.True(m.LeftField.X >= m.CropX + 30.0);
        Assert.True(m.RightField.Right <= 1920.0 - m.CropX - 30.0);
        AssertFieldSymmetry(m);
        AssertButtonSymmetry(m);
        Assert.True(m.BackButton.X >= m.CropX + 24.0);
        Assert.True(m.StartButton.Right <= 1920.0 - m.CropX - 24.0);
    }

    [Fact]
    public void FourByThree_KeepsBothFieldsBetweenEdgeAndFighterSymmetrically()
    {
        var a = MatchSetupLayout.Compute(new Size(1024, 768));
        var b = MatchSetupLayout.Compute(new Size(800, 600));

        foreach (var m in new[] { a, b })
        {
            Assert.False(m.Letterboxed);
            Assert.Equal(240.0, m.CropX, 6);
            Assert.Equal(0.0, m.CropY, 6);
            Assert.Equal(265.0, m.LeftField.Width, 6);
            Assert.Equal(265.0, m.RightField.Width, 6);
            Assert.Equal(260.0, m.LeftField.X, 6);
            Assert.Equal(1395.0, m.RightField.X, 6);
            Assert.Equal(525.0, m.LeftField.Right, 6);
            Assert.Equal(1660.0, m.RightField.Right, 6);
            AssertFieldSymmetry(m);
            AssertButtonSymmetry(m);
            Assert.Equal(258.0, m.BackButton.X, 6);
            Assert.Equal(1302.0, m.StartButton.X, 6);
            Assert.True(m.BackButton.X >= m.CropX + 18.0);
            Assert.True(m.StartButton.Right <= 1920.0 - m.CropX - 18.0);
        }
    }

    [Fact]
    public void SquareWindow_UsesWarmLetterbox16By9StageWithBaseConcept()
    {
        var m = MatchSetupLayout.Compute(new Size(800, 800));

        Assert.True(m.Letterboxed);
        Assert.Equal(800.0 / 1920.0, m.Scale, 6);
        Assert.Equal(800.0, m.StageWidth, 3);
        Assert.Equal(450.0, m.StageHeight, 3);
        Assert.Equal(0.0, m.CropX, 6);
        Assert.Equal(0.0, m.CropY, 6);
        Assert.Equal(new Rect(60, 560, 430, 80), m.LeftField);
        Assert.Equal(new Rect(40, 942, 360, 88), m.BackButton);
    }

    [Fact]
    public void SoftPaperWash_IsOnlyNeededWhenAdaptiveInsetMovesButtonsInward()
    {
        // На 16:9, 2:1, maximized и letterbox кнопки стоят на светлой бумаге
        // живописи — чёрная каллиграфия читается без какой-либо подложки.
        foreach (var size in new[]
                 {
                     new Size(1920, 1080), Hd, new Size(1366, 768), new Size(1536, 793),
                     new Size(1200, 600), new Size(800, 800)
                 })
        {
            var m = MatchSetupLayout.Compute(size);
            Assert.False(m.BackButton.X > 40.1, $"{size}: «Назад» неожиданно сдвинут внутрь.");
            Assert.False(m.StartButton.X < 1519.9, $"{size}: «Начать бой» неожиданно сдвинут внутрь.");
        }

        // Только 16:10/4:3 сдвигают кнопки на тёмный камень — там включается
        // мягкое бумажное пятно (класс inset), чтобы чёрный текст оставался читаемым.
        foreach (var size in new[] { new Size(1120, 760), new Size(1024, 768), new Size(800, 600) })
        {
            var m = MatchSetupLayout.Compute(size);
            Assert.True(m.BackButton.X > 40.1, $"{size}: «Назад» должен получить мягкое пятно.");
            Assert.True(m.StartButton.X < 1519.9, $"{size}: «Начать бой» должен получить мягкое пятно.");
        }
    }

    [Fact]
    public void Title_RemainsLargeOnWideAndExtremeNarrowWindows()
    {
        var wide = MatchSetupLayout.Compute(FullHd);
        var narrow = MatchSetupLayout.Compute(new Size(100, 1000));

        Assert.Equal(126.0, wide.TitleFontSize, 6);
        Assert.True(narrow.Letterboxed);
        Assert.Equal(126.0, narrow.TitleFontSize, 6);
        Assert.Equal(360.0, narrow.UnderlineWidth, 6);
        Assert.Equal(42.0, narrow.TitleTop, 6);
    }

    // --- Типографика: длинные имена и подписи ---

    [Fact]
    public void ShortNames_FitInsideBrushFieldWithoutScrollingAtEveryCoverLayout()
    {
        using var typeface = SKTypeface.FromFile(Path.Combine(Root, "src", "Kageyomi.App", "Assets", "Fonts", "Caveat", "Caveat.ttf"));
        Assert.NotNull(typeface);

        string[] names =
        [
            "Игрок 1", "Игрок 2", "Ая", "Рэн", "Самурай", "Кэн"
        ];

        foreach (var size in new[] { new Size(1280, 720), new Size(1120, 760), new Size(1024, 768), new Size(800, 600) })
        {
            var m = MatchSetupLayout.Compute(size);
            var innerWidth = m.LeftField.Width - 2.0 * m.FieldHorizontalPadding;
            using var font = new SKFont(typeface!, (float)m.FieldFontSize);

            foreach (var name in names)
            {
                var width = font.MeasureText(name);
                Assert.True(width <= innerWidth,
                    $"{size}: '{name}' ({width:F1}) не помещается в поле {innerWidth:F1} (шрифт {m.FieldFontSize:F1}).");
            }
        }
    }

    [Fact]
    public void LongNames_KeepFieldFontAndNeedHorizontalScrollingInsteadOfShrinking()
    {
        using var typeface = SKTypeface.FromFile(Path.Combine(Root, "src", "Kageyomi.App", "Assets", "Fonts", "Caveat", "Caveat.ttf"));
        Assert.NotNull(typeface);

        const string longName = "Александр Македонский Великий Полководец";
        foreach (var size in new[] { new Size(1280, 720), new Size(1120, 760), new Size(1024, 768), new Size(800, 600) })
        {
            var m = MatchSetupLayout.Compute(size);
            var innerWidth = m.LeftField.Width - 2.0 * m.FieldHorizontalPadding;
            using var font = new SKFont(typeface!, (float)m.FieldFontSize);
            Assert.True(font.MeasureText(longName) > innerWidth,
                $"{size}: длинное имя должно требовать штатной горизонтальной прокрутки, а не уменьшения шрифта.");
        }
    }

    [Fact]
    public void FieldTextSafeInset_StaysInsideOpaqueBrushAtAllAdaptiveSizes()
    {
        var assets = new[]
        {
            ("brush_input_player1.png", true),
            ("brush_input_player2.png", false)
        };

        foreach (var (asset, left) in assets)
        {
            using var bitmap = SKBitmap.Decode(System.IO.Path.Combine(Root, "src", "Kageyomi.App", "Assets", "Screens", "MatchSetup", asset));
            Assert.NotNull(bitmap);
            var firstOpaque = -1;
            var lastOpaque = -1;
            for (var x = 0; x < bitmap!.Width; x++)
            {
                var opaque = false;
                for (var y = 0; y < bitmap.Height && !opaque; y++)
                    opaque = bitmap.GetPixel(x, y).Alpha > 128;
                if (!opaque) continue;
                if (firstOpaque < 0) firstOpaque = x;
                lastOpaque = x;
            }
            Assert.True(firstOpaque > 0 && lastOpaque < bitmap.Width - 1, $"{asset}: не найдена непрозрачная часть мазка.");

            foreach (var size in new[]
                     {
                         new Size(1280, 720), new Size(1120, 760), new Size(1024, 768),
                         new Size(800, 600), new Size(1200, 600), new Size(800, 800), new Size(1536, 793)
                     })
            {
                var m = MatchSetupLayout.Compute(size);
                var field = left ? m.LeftField : m.RightField;
                var opaqueLeft = field.X + firstOpaque / (double)bitmap.Width * field.Width;
                var opaqueRight = field.X + (lastOpaque + 1) / (double)bitmap.Width * field.Width;
                var textLeft = field.X + m.FieldHorizontalPadding;
                var textRight = field.Right - m.FieldHorizontalPadding;

                Assert.True(textLeft > opaqueLeft + 4.0,
                    $"{size} {asset}: текст слева ({textLeft:F1}) выходит к краю мазка ({opaqueLeft:F1}).");
                Assert.True(textRight < opaqueRight - 4.0,
                    $"{size} {asset}: текст справа ({textRight:F1}) выходит к краю мазка ({opaqueRight:F1}).");
            }
        }
    }

    [Fact]
    public void ButtonLabelsAndTitle_FitTheirBrushAndSafeAreaAtConceptSizes()
    {
        using var typeface = SKTypeface.FromFile(Path.Combine(Root, "src", "Kageyomi.App", "Assets", "Fonts", "Caveat", "Caveat.ttf"));
        Assert.NotNull(typeface);
        using var buttonFont = new SKFont(typeface!, (float)MatchSetupLayout.ButtonFontSize);
        using var titleFont = new SKFont(typeface!, (float)MatchSetupLayout.TitleBaseFontSize);

        Assert.True(buttonFont.MeasureText("Начать бой") <= MatchSetupLayout.ButtonWidth - 40.0);
        Assert.True(buttonFont.MeasureText("Назад") <= MatchSetupLayout.ButtonWidth - 40.0);
        Assert.True(titleFont.MeasureText("Подготовка к бою") <= 1000.0);

        // На 4:3 заголовок 126 px умещается в видимую ширину 1440 с полями.
        Assert.True(titleFont.MeasureText("Подготовка к бою") + 80.0 <= 1440.0);
    }

    // --- Контраст типографики во всех состояниях ---

    [Fact]
    public void TypographyContrast_MeetsWcagForDefaultHoverPressedFocusAndSelection()
    {
        // Палитра кисти: медианные цвета из brush-assets/qa_report.json.
        const string blueBrush = "#306E93";
        const string redBrush = "#BF412F";
        const string startBrush = "#923526";
        const string inkBrush = "#150F0C";
        const string paper = "#F1E8D5";

        // Поля всегда: белый текст на постоянном насыщенном синем/красном мазке
        // (100% и в покое, и при наведении/фокусе).
        Assert.True(Contrast("#FFFFFF", blueBrush) >= 4.5);
        Assert.True(Contrast("#FFFFFF", redBrush) >= 4.5);

        // Кнопки как в главном меню: покой — тушь на бумаге; наведение/фокус —
        // кремовый #F3E2C2 на чёрной туши либо киновари; нажатие — #DCC39A на
        // мазке 90%; disabled — приглушённая тушь #655A4F.
        Assert.True(Contrast("#18110D", paper) >= 7.0);
        Assert.True(Contrast("#F3E2C2", inkBrush) >= 7.0);
        Assert.True(Contrast("#F3E2C2", startBrush) >= 4.5);
        Assert.True(Contrast("#DCC39A", Blend(inkBrush, paper, 0.90)) >= 4.5);
        Assert.True(Contrast("#DCC39A", Blend(startBrush, paper, 0.90)) >= 3.0); // крупный 56 px bold
        Assert.True(Contrast("#655A4F", paper) >= 4.5);

        // Выделение имени: 35% нейтральной туши поверх мазка, текст остаётся белым.
        // На плотном центре кисти — AAA; даже на светлой продольной полосе — AA.
        var selectedBlue = Blend("#18110D", blueBrush, 0.35);
        var selectedRed = Blend("#18110D", redBrush, 0.35);
        Assert.True(Contrast("#FFFFFF", selectedBlue) >= 7.0, $"selected blue {selectedBlue}");
        Assert.True(Contrast("#FFFFFF", selectedRed) >= 7.0, $"selected red {selectedRed}");
        Assert.True(Contrast("#FFFFFF", Blend("#18110D", "#C6A2A0", 0.35)) >= 4.5);

        // Ошибка валидации на светлой бумажной плашке и заголовок на бумаге.
        Assert.True(Contrast("#7A2418", "#F7F0E2") >= 7.0);
        Assert.True(Contrast("#18110D", "#F6EFDD") >= 7.0);
    }

    [Fact]
    public void ViewColors_MatchTheContrastPalette()
    {
        var xaml = File.ReadAllText(Path.Combine(Root, "src", "Kageyomi.App", "Views", "Screens", "MatchSetupView.axaml"));

        Assert.Contains("Source=\"{x:Static screens:MatchSetupAssets.SelectionPlayerOne}\" Stretch=\"Fill\" Opacity=\"0.52\"", xaml);
        Assert.Contains("Source=\"{x:Static screens:MatchSetupAssets.SelectionPlayerTwo}\" Stretch=\"Fill\" Opacity=\"0.52\"", xaml);
        Assert.Contains("SelectionForegroundBrush\" Value=\"#FFFFFF\"", xaml);
        Assert.Contains("Foreground\" Value=\"#18110D\"", xaml);
        Assert.Contains("Foreground\" Value=\"#FFFFFF\"", xaml);
        Assert.Contains("Foreground\" Value=\"#F3E2C2\"", xaml);
        Assert.Contains("Foreground\" Value=\"#DCC39A\"", xaml);
        Assert.Contains("Foreground\" Value=\"#655A4F\"", xaml);
        Assert.Contains("PlaceholderForeground\" Value=\"#D9FFFFFF\"", xaml);
        Assert.Contains("Opacity\" Value=\"1\"", xaml);
        Assert.Contains("Opacity\" Value=\"0.90\"", xaml);
        Assert.Contains("Color=\"#E6F3E8D6\"", xaml);
        Assert.DoesNotContain("Value=\"0.35\"", xaml);
        Assert.DoesNotContain("Value=\"#2C2520\"", xaml);
    }

    // --- Вспомогательные методы ---

    private static void AssertFieldSymmetry(MatchSetupMetrics m)
    {
        Assert.Equal(m.LeftField.Width, m.RightField.Width, 6);
        Assert.Equal(m.LeftField.Height, m.RightField.Height, 6);
        Assert.Equal(m.LeftField.Y, m.RightField.Y, 6);
        Assert.Equal(1920.0, m.LeftField.X + m.RightField.Right, 6);
        Assert.Equal(1920.0, m.LeftField.Right + m.RightField.X, 6);
        Assert.Equal(960.0, (m.LeftField.X + m.LeftField.Width / 2.0 + m.RightField.X + m.RightField.Width / 2.0) / 2.0, 6);
    }

    private static void AssertButtonSymmetry(MatchSetupMetrics m)
    {
        Assert.Equal(m.BackButton.Width, m.StartButton.Width, 6);
        Assert.Equal(m.BackButton.Height, m.StartButton.Height, 6);
        Assert.Equal(m.BackButton.Y, m.StartButton.Y, 6);
        Assert.Equal(1920.0, m.BackButton.X + m.StartButton.Right, 6);
        Assert.Equal(1920.0, m.BackButton.Right + m.StartButton.X, 6);
        Assert.Equal(960.0, (m.BackButton.X + m.BackButton.Width / 2.0 + m.StartButton.X + m.StartButton.Width / 2.0) / 2.0, 6);
    }

    private static void AssertNoOverlap(Rect a, Rect b) =>
        Assert.False(a.Intersects(b), $"Прямоугольники {a} и {b} пересекаются.");

    private static double Contrast(string foreground, string background)
    {
        var a = RelativeLuminance(foreground);
        var b = RelativeLuminance(background);
        var hi = Math.Max(a, b);
        var lo = Math.Min(a, b);
        return (hi + 0.05) / (lo + 0.05);
    }

    private static double RelativeLuminance(string hex)
    {
        var h = hex.TrimStart('#');
        var r = Channel(int.Parse(h[..2], System.Globalization.NumberStyles.HexNumber));
        var g = Channel(int.Parse(h.Substring(2, 2), System.Globalization.NumberStyles.HexNumber));
        var b = Channel(int.Parse(h.Substring(4, 2), System.Globalization.NumberStyles.HexNumber));
        return 0.2126 * r + 0.7152 * g + 0.0722 * b;
    }

    private static double Channel(int value)
    {
        var c = value / 255.0;
        return c <= 0.04045 ? c / 12.92 : Math.Pow((c + 0.055) / 1.055, 2.4);
    }

    private static string Blend(string foreground, string background, double alpha)
    {
        var f = foreground.TrimStart('#');
        var b = background.TrimStart('#');
        var result = "#";
        for (var i = 0; i < 6; i += 2)
        {
            var fc = int.Parse(f.Substring(i, 2), System.Globalization.NumberStyles.HexNumber);
            var bc = int.Parse(b.Substring(i, 2), System.Globalization.NumberStyles.HexNumber);
            result += ((int)Math.Round(fc * alpha + bc * (1.0 - alpha))).ToString("X2");
        }

        return result;
    }

    private static string FindRepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "KAGEYOMI.slnx")))
            dir = dir.Parent;
        return dir?.FullName ?? throw new DirectoryNotFoundException("Repository root not found.");
    }
}
