using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Xml.Linq;
using Kageyomi.App.Localization;
using Kageyomi.App.Models;
using Kageyomi.App.ViewModels;
using Kageyomi.App.Views.Screens;
using SkiaSharp;
using Xunit;

namespace Kageyomi.App.Tests;

/// <summary>
/// Финальный экран подготовки локального матча по утверждённому концепту:
/// крупный заголовок, два имя-мазка слева/справа от бойцов, большие кнопки в
/// нижних углах, кистевая фокусировка без рамки, читаемая типографика.
/// Старая нижняя полоса из четырёх элементов и дублирующие подписи отсутствуют.
/// </summary>
public sealed class MatchSetupPresentationTests
{
    private static readonly XNamespace Xaml = "http://schemas.microsoft.com/winfx/2006/xaml";
    private static readonly string Root = FindRepoRoot();
    private static readonly string ViewPath = Path.Combine(Root, "src", "Kageyomi.App", "Views", "Screens", "MatchSetupView.axaml");
    private static readonly string CodePath = Path.Combine(Root, "src", "Kageyomi.App", "Views", "Screens", "MatchSetupView.axaml.cs");
    private static readonly string AssetsCodePath = Path.Combine(Root, "src", "Kageyomi.App", "Views", "Screens", "MatchSetupAssets.cs");
    private static readonly string AssetDir = Path.Combine(Root, "src", "Kageyomi.App", "Assets", "Screens", "MatchSetup");

    // --- Тексты и модель ---

    [Fact]
    public void LocalCopy_MatchesFinalBrief()
    {
        var vm = new MatchSetupViewModel();

        Assert.False(vm.IsTraining);
        Assert.True(vm.IsLocal);
        Assert.Equal("Подготовка к бою", vm.Title);
        Assert.Equal("Начать бой", vm.PrimaryActionLabel);
        Assert.Equal("Игрок 1", vm.PlayerOneName);
        Assert.Equal("Игрок 2", vm.PlayerTwoName);
    }

    [Fact]
    public void RemovedLabelsAreGoneFromModelAndView()
    {
        var xaml = File.ReadAllText(ViewPath);
        var type = typeof(MatchSetupViewModel);

        foreach (var removedProperty in new[]
                 {
                     "Eyebrow", "Subtitle", "ModeNote", "PlayerOneLabel", "PlayerTwoLabel",
                     "PlayerOneColorName", "PlayerTwoColorName", "PlayerOneColorHex", "PlayerTwoColorHex",
                     "ColorsNote", "NameHint"
                 })
        {
            Assert.Null(type.GetProperty(removedProperty));
        }

        foreach (var removedCopy in new[]
                 {
                     "Лазурь", "Киноварь", "Локальный матч", "ЛОКАЛЬНЫЙ МАТЧ", "ЛОКАЛЬНЫЙ",
                     "ИГРОК 1 ·", "ИГРОК 2 ·", "До 20 символов", "Цветовые метки",
                     "Два бойца за одним экраном", "Один человек управляет"
                 })
        {
            Assert.DoesNotContain(removedCopy, xaml, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void TrainingCopyContract_IsPreservedForInfrastructureTests()
    {
        var vm = new MatchSetupViewModel(MatchMode.Training);

        Assert.True(vm.IsTraining);
        Assert.False(vm.IsLocal);
        Assert.Equal("Тренировка", vm.Title);
        Assert.Equal("Начать тренировку", vm.PrimaryActionLabel);
        Assert.Equal("Игрок 1", vm.PlayerOneName);
        Assert.Equal("Игрок 2", vm.PlayerTwoName);
    }

    [Fact]
    public void NamesHaveNoArtificialLengthLimitAndStayWholeInModelAndConfiguration()
    {
        var vm = new MatchSetupViewModel();
        var longFirst = "Александр Македонский Великий Полководец";
        var longSecond = "  " + new string('р', 96) + "  ";

        vm.PlayerOneName = longFirst;
        vm.PlayerTwoName = longSecond;

        Assert.True(longFirst.Length > 20);
        Assert.Equal(longFirst, vm.PlayerOneName);
        Assert.Equal(longSecond, vm.PlayerTwoName);

        var config = vm.BuildConfiguration();
        Assert.Equal(longFirst, config.PlayerOneName);
        Assert.Equal(longSecond.Trim(), config.PlayerTwoName);

        // Свойство ограничения длины удалено, а не спрятано в UI.
        Assert.Null(typeof(MatchSetupViewModel).GetProperty("MaxNameLength"));
    }

    [Fact]
    public void BuildConfiguration_TrimsAndFallsBackToDefaultNames()
    {
        var vm = new MatchSetupViewModel
        {
            PlayerOneName = "   ",
            PlayerTwoName = "  Самурай  "
        };

        var config = vm.BuildConfiguration();

        Assert.Equal(BattleText.PlayerOne, config.PlayerOneName);
        Assert.Equal("Самурай", config.PlayerTwoName);
    }

    // --- Концепт: живопись, заголовок, поля у бойцов, угловые кнопки ---

    [Fact]
    public void View_UsesSinglePaintingAndFourIndependentBrushesNeverSpriteSheet()
    {
        var doc = XDocument.Parse(File.ReadAllText(ViewPath));
        var images = doc.Descendants().Where(e => e.Name.LocalName == "Image").ToArray();

        Assert.Equal(5, images.Length);
        Assert.Equal("{x:Static screens:MatchSetupAssets.Background}", Attribute(Named(doc, "BackgroundImage"), "Source"));

        var brushSources = images.Where(e => Classes(e).Contains("brush-surface")).Select(e => Attribute(e, "Source")).ToArray();
        Assert.Equal(
            new[]
            {
                "{x:Static screens:MatchSetupAssets.InputPlayerOne}",
                "{x:Static screens:MatchSetupAssets.InputPlayerTwo}",
                "{x:Static screens:MatchSetupAssets.ButtonBack}",
                "{x:Static screens:MatchSetupAssets.ButtonStart}"
            },
            brushSources);

        var all = File.ReadAllText(ViewPath) + File.ReadAllText(CodePath) + File.ReadAllText(AssetsCodePath);
        Assert.DoesNotContain("kageyomi_brush_sprite_sheet", all, StringComparison.Ordinal);
        Assert.DoesNotContain("sprite_sheet", all, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void View_RemovesUnifiedBottomBandAndPlacesInteractiveElementsOnStage()
    {
        var doc = XDocument.Parse(File.ReadAllText(ViewPath));
        var xaml = File.ReadAllText(ViewPath);
        var canvas = doc.Descendants().Single(e => e.Name.LocalName == "Canvas");

        Assert.Equal("StageCanvas", Attribute(canvas, Xaml + "Name"));
        Assert.Equal("1920", Attribute(canvas, "Width"));
        Assert.Equal("1080", Attribute(canvas, "Height"));
        Assert.Equal(
            new[] { "PlayerOneField", "PlayerTwoField", "BackFromSetup", "StartMatchButton" },
            canvas.Elements().Select(e => Attribute(e, Xaml + "Name")).ToArray());

        Assert.DoesNotContain("BottomBand", xaml, StringComparison.Ordinal);
        Assert.DoesNotContain("bottom-band", xaml, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("Canvas Width=\"1400\"", xaml, StringComparison.Ordinal);
        Assert.DoesNotContain("Canvas Width=\"1920\" Height=\"138\"", xaml, StringComparison.Ordinal);

        // В XAML — базовые координаты концепта 16:9; дальше их уточняет MatchSetupLayout.
        var one = Named(doc, "PlayerOneField");
        var two = Named(doc, "PlayerTwoField");
        var back = Named(doc, "BackFromSetup");
        var start = Named(doc, "StartMatchButton");

        Assert.Equal("60", Attribute(one, "Canvas.Left"));
        Assert.Equal("560", Attribute(one, "Canvas.Top"));
        Assert.Equal("430", Attribute(one, "Width"));
        Assert.Equal("80", Attribute(one, "Height"));
        Assert.Equal("1430", Attribute(two, "Canvas.Left"));
        Assert.Equal("560", Attribute(two, "Canvas.Top"));
        Assert.Equal("430", Attribute(two, "Width"));
        Assert.Equal("80", Attribute(two, "Height"));

        Assert.Equal("40", Attribute(back, "Canvas.Left"));
        Assert.Equal("942", Attribute(back, "Canvas.Top"));
        Assert.Equal("360", Attribute(back, "Width"));
        Assert.Equal("88", Attribute(back, "Height"));
        Assert.Equal("1520", Attribute(start, "Canvas.Left"));
        Assert.Equal("942", Attribute(start, "Canvas.Top"));
        Assert.Equal("360", Attribute(start, "Width"));
        Assert.Equal("88", Attribute(start, "Height"));
    }

    [Fact]
    public void View_StageUsesWarmBackdropAndSingleCoordinateSystem()
    {
        var doc = XDocument.Parse(File.ReadAllText(ViewPath));
        var viewbox = doc.Descendants().Single(e => e.Name.LocalName == "Viewbox");
        var stage = doc.Descendants().Single(e =>
            e.Name.LocalName == "Grid" && Attribute(e, "Width") == "1920" && Attribute(e, "Height") == "1080");

        Assert.Equal("StageViewbox", Attribute(viewbox, Xaml + "Name"));
        Assert.Equal("Fill", Attribute(viewbox, "Stretch"));
        Assert.Equal("Center", Attribute(viewbox, "HorizontalAlignment"));
        Assert.Equal("Center", Attribute(viewbox, "VerticalAlignment"));
        Assert.Equal("True", Attribute(stage, "ClipToBounds"));
        Assert.Equal("True", Attribute(doc.Root!, "ClipToBounds"));
        Assert.Equal("#EFE6D3", Attribute(doc.Root!, "Background"));

        // Все интерактивные элементы и фон — в одной сцене 1920×1080;
        // нижней полосы/второй сцены с четырьмя элементами нет.
        Assert.Single(doc.Descendants(), e => e.Name.LocalName == "Canvas");
        Assert.Null(doc.Descendants().FirstOrDefault(e => Attribute(e, Xaml + "Name") == "BottomBand"));
    }

    [Fact]
    public void View_TitleIsLargerAndExpressiveWithSingleBrushUnderline()
    {
        var doc = XDocument.Parse(File.ReadAllText(ViewPath));
        var xaml = File.ReadAllText(ViewPath);
        var title = Named(doc, "SetupTitle");
        var header = title.Parent!;

        Assert.Equal("StackPanel", header.Name.LocalName);
        Assert.Equal("Center", Attribute(header, "HorizontalAlignment"));
        Assert.Equal("Top", Attribute(header, "VerticalAlignment"));
        Assert.Equal("0,42,0,0", Attribute(header, "Margin"));
        Assert.Equal(
            new string?[] { "SetupTitle", "TitleUnderline" },
            header.Elements().Select(e => Attribute(e, Xaml + "Name")).ToArray());

        Assert.Contains("typo-display", Classes(title));
        Assert.Contains("setup-title", Classes(title));
        Assert.Equal("{Binding Title}", Attribute(title, "Text"));
        Assert.Equal("Center", Attribute(title, "HorizontalAlignment"));
        Assert.Equal("1", Attribute(title, "AutomationProperties.HeadingLevel"));

        var titleStyle = StyleSetters(doc, "TextBlock.setup-title");
        Assert.Equal("{DynamicResource DisplayFont}", titleStyle["FontFamily"]);
        Assert.Equal("126", titleStyle["FontSize"]);
        Assert.Equal("{DynamicResource WashiInk}", titleStyle["Foreground"]);

        var underline = Named(doc, "TitleUnderline");
        Assert.Contains("washi-underline", Classes(underline));
        Assert.Equal("360", Attribute(underline, "Width"));
        Assert.Equal("5", Attribute(underline, "Height"));
        Assert.Equal("0,-18,0,0", Attribute(underline, "Margin"));

        // Заголовок чуть уменьшен с 136 до 126; подчёркивание и позиция сохранены.
        Assert.DoesNotContain("typo-eyebrow", xaml, StringComparison.Ordinal);
        Assert.DoesNotContain("Eyebrow", xaml, StringComparison.Ordinal);
    }

    [Fact]
    public void View_HasMinimalTextElementsAndNoLabelsAboveFields()
    {
        var doc = XDocument.Parse(File.ReadAllText(ViewPath));
        var texts = doc.Descendants().Where(e => e.Name.LocalName == "TextBlock").ToArray();

        Assert.Equal(5, texts.Length);
        var values = texts.Select(e => Attribute(e, "Text")).ToArray();
        Assert.Contains("{Binding Title}", values);
        Assert.Contains("{Binding PrimaryActionLabel}", values);
        Assert.Contains("{Binding PlayerOneName}", values);
        Assert.Contains("{Binding PlayerTwoName}", values);
        Assert.Contains("Назад", values);

        foreach (var fieldName in new[] { "PlayerOneField", "PlayerTwoField" })
        {
            var grid = Named(doc, fieldName);
            Assert.Equal(
                new[] { "Image", "TextBox", "TextBlock" },
                grid.Elements().Select(e => e.Name.LocalName).ToArray());
            var display = grid.Elements().Single(e => e.Name.LocalName == "TextBlock");
            Assert.Contains("brush-field-display", Classes(display));
            Assert.Equal(fieldName == "PlayerOneField" ? "{Binding PlayerOneName}" : "{Binding PlayerTwoName}",
                Attribute(display, "Text"));
        }
    }

    [Fact]
    public void View_FieldsUseTightBrushBackgroundReadableCaveatAndAccessibility()
    {
        var doc = XDocument.Parse(File.ReadAllText(ViewPath));
        var fields = doc.Descendants().Where(e => e.Name.LocalName == "TextBox").ToArray();
        Assert.Equal(2, fields.Length);

        CheckField(fields[0], "PlayerOneInput", "PlayerOneName", "Игрок 1", "Имя первого бойца", "PlayerOneField");
        CheckField(fields[1], "PlayerTwoInput", "PlayerTwoName", "Игрок 2", "Имя второго бойца", "PlayerTwoField");

        static void CheckField(XElement field, string name, string bindingName, string placeholder,
            string automationName, string gridName)
        {
            Assert.Equal(name, Attribute(field, Xaml + "Name"));
            Assert.Equal(gridName, Attribute(field.Parent!, Xaml + "Name"));
            Assert.Contains("brush-field-input", Classes(field));
            Assert.Null(Attribute(field, "MaxLength"));
            Assert.Equal("True", Attribute(field.Parent!, "ClipToBounds"));
            Assert.Equal(placeholder, Attribute(field, "PlaceholderText"));
            Assert.Equal(automationName, Attribute(field, "AutomationProperties.Name"));
            Assert.Equal($"{{Binding {bindingName}, Mode=TwoWay, UpdateSourceTrigger=PropertyChanged}}", Attribute(field, "Text"));
        }

        var style = StyleSetters(doc, "TextBox.brush-field-input");
        Assert.Equal("{DynamicResource DisplayFont}", style["FontFamily"]);
        Assert.Equal("42", style["FontSize"]);
        Assert.Equal("Bold", style["FontWeight"]);
        Assert.Equal("#FFFFFF", style["Foreground"]);
        Assert.Equal("#FFFFFF", style["CaretBrush"]);
        AssertSelectionBrush(doc, "TextBox.brush-field-input", "{x:Static screens:MatchSetupAssets.SelectionPlayerOne}", "0.52");
        AssertSelectionBrush(doc, "TextBox.brush-field-input.player-one", "{x:Static screens:MatchSetupAssets.SelectionPlayerOne}", "0.52");
        AssertSelectionBrush(doc, "TextBox.brush-field-input.player-two", "{x:Static screens:MatchSetupAssets.SelectionPlayerTwo}", "0.52");
        Assert.Equal("#FFFFFF", style["SelectionForegroundBrush"]);
        Assert.Equal("#D9FFFFFF", style["PlaceholderForeground"]);
        Assert.Equal("Transparent", style["Background"]);
        Assert.Equal("42,0", style["Padding"]);
        Assert.Equal("0", style["BorderThickness"]);
        Assert.Equal("{x:Null}", style["FocusAdorner"]);

        var border = StyleSetters(doc, "TextBox.brush-field-input /template/ Border#PART_BorderElement");
        Assert.Equal("Transparent", border["Background"]);
        Assert.Equal("0", border["BorderThickness"]);

        // Вне редактирования штатный TextPresenter скрыт, а имя показывает
        // TextBlock с началом строки и многоточием в конце; фокус возвращает TextBox.
        Assert.Equal("0", StyleSetters(doc, "TextBox.brush-field-input /template/ TextPresenter#PART_TextPresenter")["Opacity"]);
        Assert.Equal("1", StyleSetters(doc, "TextBox.brush-field-input:focus /template/ TextPresenter#PART_TextPresenter")["Opacity"]);
        // В Avalonia 12 placeholder называется PART_Placeholder (не PART_Watermark);
        // Stretch предотвращает обрезание правых выносов Caveat Bold по границе текста.
        Assert.DoesNotContain("PART_Watermark", File.ReadAllText(Path.Combine(
            Root, "src", "Kageyomi.App", "Views", "Screens", "MatchSetupView.axaml")));
        var placeholder = StyleSetters(doc, "TextBox.brush-field-input /template/ TextBlock#PART_Placeholder");
        Assert.Equal("Stretch", placeholder["HorizontalAlignment"]);
        Assert.Equal("0,4", placeholder["Padding"]);
        Assert.Equal("False", placeholder["ClipToBounds"]);
        var display = StyleSetters(doc, "TextBlock.brush-field-display");
        Assert.Equal("{DynamicResource DisplayFont}", display["FontFamily"]);
        Assert.Equal("42", display["FontSize"]);
        Assert.Equal("Bold", display["FontWeight"]);
        Assert.Equal("#FFFFFF", display["Foreground"]);
        Assert.Equal("42,0", display["Padding"]);
        Assert.Equal("Center", display["TextAlignment"]);
        Assert.Equal("NoWrap", display["TextWrapping"]);
        Assert.Equal("CharacterEllipsis", display["TextTrimming"]);
        Assert.Equal("Center", display["VerticalAlignment"]);
        Assert.Equal("False", display["IsHitTestVisible"]);
        Assert.Equal("False", StyleSetters(doc, "Grid.brush-field:focus-within TextBlock.brush-field-display")["IsVisible"]);

        // Мазок постоянный и насыщенный (100%) в любом состоянии; текст, каретка
        // и placeholder всегда светлые, выделение — 35% туши с белым текстом.
        // Наведение/фокус не меняют подложку и текст полей (они уже активны).
        Assert.Equal("1", StyleSetters(doc, "Grid.brush-field Image.brush-surface")["Opacity"]);
        var selectors = doc.Descendants()
            .Where(e => e.Name.LocalName == "Style" && e.Attribute("Selector") is not null)
            .Select(e => (string)e.Attribute("Selector")!)
            .ToArray();
        Assert.DoesNotContain(selectors, s => s.Contains("brush-field:pointerover", StringComparison.Ordinal));
        Assert.DoesNotContain(selectors, s => s.Contains("brush-field:focus-within", StringComparison.Ordinal) &&
                                             !s.Contains("brush-field-display", StringComparison.Ordinal));

        var xaml = File.ReadAllText(ViewPath);
        Assert.DoesNotContain("washi-input", xaml, StringComparison.Ordinal);
        Assert.DoesNotContain("UiFont", style["FontFamily"], StringComparison.Ordinal);
    }

    [Fact]
    public void Fields_UseNativeSingleLineHorizontalScrollingWithoutCustomLogic()
    {
        var doc = XDocument.Parse(File.ReadAllText(ViewPath));
        var xaml = File.ReadAllText(ViewPath);
        var code = File.ReadAllText(CodePath);
        var style = StyleSetters(doc, "TextBox.brush-field-input");

        // Штатный однострочный TextBox: без переноса и возврата каретки,
        // с горизонтальной прокруткой и без видимой полосы прокрутки.
        Assert.Equal("False", style["AcceptsReturn"]);
        Assert.Equal("NoWrap", style["TextWrapping"]);
        Assert.Equal("True", style["ClipToBounds"]);
        Assert.Equal("Hidden", style["ScrollViewer.HorizontalScrollBarVisibility"]);
        Assert.Equal("Disabled", style["ScrollViewer.VerticalScrollBarVisibility"]);
        Assert.Equal("Center", style["TextAlignment"]);
        Assert.Equal("Center", style["HorizontalContentAlignment"]);
        Assert.Equal("42", style["FontSize"]);
        Assert.DoesNotContain("<ScrollBar", xaml);
        Assert.DoesNotContain("ScrollBarVisibility=\"Visible\"", xaml);
        Assert.DoesNotContain("ScrollBarVisibility=\"Auto\"", xaml);

        // Никакого самописного скролла/подстройки шрифта по длине:
        // прокруткой и видимостью каретки управляет сам Avalonia TextBox.
        Assert.DoesNotContain("MaxLength", xaml, StringComparison.Ordinal);
        Assert.DoesNotContain("long-name", xaml, StringComparison.Ordinal);
        Assert.DoesNotContain("long-name", code, StringComparison.Ordinal);
        foreach (var custom in new[]
                 {
                     "ScrollViewer", "Offset", "BringIntoView", "ScrollTo",
                     "MeasureOverride", "ArrangeOverride", "SelectionStart =", "CaretIndex ="
                 })
        {
            Assert.DoesNotContain(custom, code, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void View_ButtonsAreLargeBrushControlsWithReadableCaveatLabels()
    {
        var doc = XDocument.Parse(File.ReadAllText(ViewPath));
        var back = Named(doc, "BackFromSetup");
        var start = Named(doc, "StartMatchButton");

        Assert.Equal("Button", back.Name.LocalName);
        Assert.Equal("Button", start.Name.LocalName);
        Assert.Contains("brush-button", Classes(back));
        Assert.Contains("brush-button", Classes(start));
        Assert.Equal("OnBack", Attribute(back, "Click"));
        Assert.Equal("OnStart", Attribute(start, "Click"));
        Assert.Equal("Назад к главному меню", Attribute(back, "AutomationProperties.Name"));
        Assert.Null(Attribute(start, "IsEnabled"));
        Assert.Equal("{Binding PrimaryActionLabel}", Attribute(start, "AutomationProperties.Name"));
        // Дублирующая подсказка «Начать бой» над одноимённой кнопкой удалена;
        // доступное имя для accessibility сохранено.
        Assert.Null(Attribute(start, "ToolTip.Tip"));
        Assert.DoesNotContain("ToolTip", File.ReadAllText(ViewPath), StringComparison.Ordinal);

        foreach (var (button, literal) in new[] { (back, "Назад"), (start, "{Binding PrimaryActionLabel}") })
        {
            var grid = button.Elements().Single();
            Assert.Equal("Grid", grid.Name.LocalName);
            Assert.Equal("360", Attribute(grid, "Width"));
            Assert.Equal("88", Attribute(grid, "Height"));
            Assert.Equal(
                new[] { "Ellipse", "Image", "TextBlock" },
                grid.Elements().Select(e => e.Name.LocalName).ToArray());

            var label = grid.Elements().Single(e => e.Name.LocalName == "TextBlock");
            Assert.Equal(literal, Attribute(label, "Text"));
            Assert.Contains("typo-display", Classes(label));
            Assert.Contains("brush-button-label", Classes(label));
        }

        var labelStyle = StyleSetters(doc, "TextBlock.brush-button-label");
        Assert.Equal("{DynamicResource DisplayFont}", labelStyle["FontFamily"]);
        Assert.Equal("56", labelStyle["FontSize"]);
        Assert.Equal("Bold", labelStyle["FontWeight"]);
        // Спокойная подпись — чёрная каллиграфия, как пункт главного меню.
        Assert.Equal("#18110D", labelStyle["Foreground"]);
        Assert.Equal("0", StyleSetters(doc, "Button.brush-button Image.brush-surface")["Opacity"]);
        Assert.Equal("1", StyleSetters(doc, "Button.brush-button:pointerover Image.brush-surface")["Opacity"]);
        Assert.Equal("1", StyleSetters(doc, "Button.brush-button:focus-visible Image.brush-surface")["Opacity"]);
        Assert.Equal("#F3E2C2", StyleSetters(doc, "Button.brush-button:pointerover TextBlock.brush-button-label")["Foreground"]);
        Assert.Equal("#F3E2C2", StyleSetters(doc, "Button.brush-button:focus-visible TextBlock.brush-button-label")["Foreground"]);
        Assert.Equal("0.90", StyleSetters(doc, "Button.brush-button:pressed Image.brush-surface")["Opacity"]);
        Assert.Equal("#DCC39A", StyleSetters(doc, "Button.brush-button:pressed TextBlock.brush-button-label")["Foreground"]);
        Assert.Equal("0", StyleSetters(doc, "Button.brush-button:disabled Image.brush-surface")["Opacity"]);
        Assert.Equal("#655A4F", StyleSetters(doc, "Button.brush-button:disabled TextBlock.brush-button-label")["Foreground"]);
        Assert.Equal("Arrow", StyleSetters(doc, "Button.brush-button:disabled")["Cursor"]);

        var xaml = File.ReadAllText(ViewPath);
        var code = File.ReadAllText(CodePath);
        Assert.DoesNotContain("washi-btn", xaml, StringComparison.Ordinal);
        Assert.DoesNotContain("WashiStroke", xaml, StringComparison.Ordinal);
        Assert.DoesNotContain("WashiStroke", code, StringComparison.Ordinal);
        Assert.DoesNotContain("PrimaryStroke", code, StringComparison.Ordinal);
        Assert.DoesNotContain("washi-underline-btn", xaml, StringComparison.Ordinal);
    }

    [Fact]
    public void View_HasNoExtraInteractiveUnderlinesFramesOrFocusMarks()
    {
        var doc = XDocument.Parse(File.ReadAllText(ViewPath));
        var xaml = File.ReadAllText(ViewPath);

        // Дополнительные подчёркивания, рамки, halo и focus-mark у интерактивных
        // элементов удалены: состояние показывает сам кистевой мазок.
        foreach (var removed in new[]
                 {
                     "focus-mark", "brush-focus-ring", "field-focus-ring", "field-ring",
                     "brush-halo", "field-keyboard-focus", "field-selection"
                 })
        {
            Assert.DoesNotContain(removed, xaml, StringComparison.Ordinal);
            Assert.DoesNotContain(removed, File.ReadAllText(CodePath), StringComparison.Ordinal);
        }

        // Поле — мазок, штатный TextBox для редактирования и слой отображения
        // имени вне редактирования; кнопка — мягкое бумажное пятно, мазок и
        // подпись. Никаких Border-индикаторов.
        foreach (var fieldName in new[] { "PlayerOneField", "PlayerTwoField" })
        {
            var field = Named(doc, fieldName);
            Assert.Equal(new[] { "Image", "TextBox", "TextBlock" }, field.Elements().Select(e => e.Name.LocalName).ToArray());
        }

        foreach (var buttonName in new[] { "BackFromSetup", "StartMatchButton" })
        {
            var button = Named(doc, buttonName);
            var grid = button.Elements().Single();
            Assert.Equal(new[] { "Ellipse", "Image", "TextBlock" }, grid.Elements().Select(e => e.Name.LocalName).ToArray());
            Assert.DoesNotContain(button.Descendants(), e => e.Name.LocalName == "Border");
        }

        // Единственное декоративное подчёркивание — у заголовка, не у контролов.
        var underlines = doc.Descendants().Where(e => Classes(e).Contains("washi-underline")).ToArray();
        Assert.Equal("TitleUnderline", Attribute(underlines.Single(), Xaml + "Name"));
        foreach (var control in new[] { Named(doc, "BackFromSetup"), Named(doc, "StartMatchButton"), Named(doc, "PlayerOneField") })
            Assert.DoesNotContain(control.Descendants(), e => Classes(e).Contains("washi-underline"));

        // В XAML не осталось скруглённых рамок: ненулевой CornerRadius — только 2
        // у небольшой бумажной плашки ошибки.
        var corners = doc.Descendants()
            .Select(e => Attribute(e, "CornerRadius"))
            .Where(v => v is not null)
            .Select(v => double.Parse(v!, System.Globalization.CultureInfo.InvariantCulture))
            .ToArray();
        Assert.All(corners, c => Assert.True(c <= 2.0, $"Неожиданный CornerRadius={c}."));

        // Мягкое светлое бумажное пятно под подписью — не рамка/плашка и не
        // насыщенный мазок: радиальный градиент без контура, только в inset-режиме
        // (когда адаптивная раскладка сдвигает кнопку на тёмный камень).
        var washes = doc.Descendants().Where(e => e.Name.LocalName == "Ellipse" && Classes(e).Contains("button-paper-wash")).ToArray();
        Assert.Equal(2, washes.Length);
        Assert.All(washes, wash =>
        {
            Assert.Equal("340", Attribute(wash, "Width"));
            Assert.Equal("84", Attribute(wash, "Height"));
            var stops = wash.Descendants().Where(e => e.Name.LocalName == "GradientStop").ToArray();
            Assert.Equal(3, stops.Length);
            Assert.Contains(stops, s => Attribute(s, "Color") == "#E6F3E8D6");
            Assert.Contains(stops, s => Attribute(s, "Color") == "#00F3E8D6");
        });
        Assert.Equal("0", StyleSetters(doc, "Ellipse.button-paper-wash")["Opacity"]);
        Assert.Equal("1", StyleSetters(doc, "Button.brush-button.inset Ellipse.button-paper-wash")["Opacity"]);
    }

    [Fact]
    public void View_ProvidesSimpleStatesWithoutAnimationOrNewDependencies()
    {
        var doc = XDocument.Parse(File.ReadAllText(ViewPath));
        var selectors = doc.Descendants()
            .Where(e => e.Name.LocalName == "Style" && e.Attribute("Selector") is not null)
            .Select(e => (string)e.Attribute("Selector")!)
            .ToArray();

        foreach (var required in new[]
                 {
                     "Button.brush-button:pointerover Image.brush-surface",
                     "Button.brush-button:focus-visible Image.brush-surface",
                     "Button.brush-button:pressed Image.brush-surface",
                     "Button.brush-button:disabled Image.brush-surface",
                     "Button.brush-button:pointerover TextBlock.brush-button-label",
                     "Button.brush-button:focus-visible TextBlock.brush-button-label",
                     "Button.brush-button:pressed TextBlock.brush-button-label",
                     "Button.brush-button:disabled TextBlock.brush-button-label",
                     "Button.brush-button:disabled",
                     "Button.brush-button:pointerover /template/ ContentPresenter#PART_ContentPresenter",
                     "Button.brush-button:pressed /template/ ContentPresenter#PART_ContentPresenter",
                     "Button.brush-button:focus-visible /template/ ContentPresenter#PART_ContentPresenter",
                     "Button.brush-button:disabled /template/ ContentPresenter#PART_ContentPresenter",
                     "Grid.brush-field Image.brush-surface",
                     "TextBox.brush-field-input:focus /template/ Border#PART_BorderElement"
                 })
        {
            Assert.Contains(required, selectors);
        }

        var xaml = File.ReadAllText(ViewPath);
        var code = File.ReadAllText(CodePath);
        // Issue #43 permits restrained Avalonia property Transitions on brush controls,
        // while still forbidding heavy keyframe animations, shaders, parallax, or timers.
        Assert.DoesNotContain("Animation", xaml, StringComparison.Ordinal);
        Assert.DoesNotContain("KeyFrame", xaml, StringComparison.Ordinal);
        Assert.DoesNotContain("Shader", xaml, StringComparison.Ordinal);
        Assert.DoesNotContain("Parallax", xaml, StringComparison.Ordinal);
        Assert.DoesNotContain("DoubleAnimation", xaml, StringComparison.Ordinal);
        Assert.DoesNotContain("DispatcherTimer", code, StringComparison.Ordinal);

        // Не добавлялись новые пакеты.
        var csproj = File.ReadAllText(Path.Combine(Root, "src", "Kageyomi.App", "Kageyomi.App.csproj"));
        Assert.DoesNotContain("SkiaSharp.Extended", csproj, StringComparison.Ordinal);
        Assert.DoesNotContain("Avalonia.Headless", csproj, StringComparison.Ordinal);
        Assert.DoesNotContain("LiveCharts", csproj, StringComparison.Ordinal);
    }

    // --- Код-behind: расчёт компоновки, фокус, клавиатура ---

    [Fact]
    public void CodeBehind_AppliesConceptLayoutFromMatchSetupLayout()
    {
        var code = File.ReadAllText(CodePath);

        Assert.Contains("SizeChanged += (_, _) => FitStage();", code);
        Assert.Contains("var metrics = MatchSetupLayout.Compute(Bounds.Size);", code);
        Assert.Contains("StageViewbox.Width = metrics.StageWidth;", code);
        Assert.Contains("StageViewbox.Height = metrics.StageHeight;", code);
        Assert.Contains("TitleBlock.Margin = new Thickness(0, metrics.TitleTop, 0, 0);", code);
        Assert.Contains("SetupTitle.FontSize = metrics.TitleFontSize;", code);
        Assert.Contains("TitleUnderline.Width = metrics.UnderlineWidth;", code);
        Assert.Contains("ApplyField(PlayerOneField, PlayerOneInput, PlayerOneNameDisplay, metrics.LeftField,", code);
        Assert.Contains("ApplyField(PlayerTwoField, PlayerTwoInput, PlayerTwoNameDisplay, metrics.RightField,", code);
        Assert.Contains("display.FontSize = fontSize;", code);
        Assert.Contains("display.Padding = new Thickness(horizontalPadding, 0, horizontalPadding, 0);", code);
        Assert.Contains("ApplyButton(BackFromSetup, metrics.BackButton, metrics.BackButton.X > 40.1);", code);
        Assert.Contains("ApplyButton(StartMatchButton, metrics.StartButton, metrics.StartButton.X < 1519.9);", code);
        Assert.Contains("button.Classes.Set(\"inset\", inset);", code);
        Assert.Contains("Canvas.SetLeft(field, rect.X);", code);
        Assert.Contains("Canvas.SetTop(field, rect.Y);", code);

        // Старой логики общей нижней полосы/cover-масштаба с bandScale нет.
        Assert.DoesNotContain("BottomBand", code, StringComparison.Ordinal);
        Assert.DoesNotContain("bandScale", code, StringComparison.Ordinal);
        Assert.DoesNotContain("StageWidth = 1920", code, StringComparison.Ordinal);
    }

    [Fact]
    public void CodeBehind_KeepsKeyboardContractWithoutCustomFieldState()
    {
        var code = File.ReadAllText(CodePath);
        var doc = XDocument.Parse(File.ReadAllText(ViewPath));

        Assert.NotNull(Named(doc, "PlayerOneInput"));
        Assert.NotNull(Named(doc, "PlayerTwoInput"));
        Assert.NotNull(Named(doc, "StartMatchButton"));
        Assert.NotNull(Named(doc, "BackFromSetup"));
        Assert.NotNull(Named(doc, "SetupTitle"));
        Assert.DoesNotContain(
            doc.Descendants(),
            element => Attribute(element, Xaml + "Name") == "ValidationPlate");

        Assert.Contains("public event EventHandler<RoutedEventArgs>? StartRequested;", code);
        Assert.Contains("public event EventHandler<RoutedEventArgs>? BackRequested;", code);
        Assert.Contains("public void FocusInitial()", code);
        Assert.Contains("if (Focus(NavigationMethod.Unspecified))", code);
        Assert.Contains("DispatcherPriority.Loaded", code);
        Assert.DoesNotContain("PlayerOneInput.Focus", code);
        Assert.DoesNotContain("PlayerTwoInput.Focus", code);
        Assert.Contains("e.Key == Key.Escape", code);
        Assert.Contains("e.Key == Key.Enter", code);
        Assert.Contains("DataContext is MatchSetupViewModel", code);
        Assert.DoesNotContain("ValidationMessage", code);
        Assert.Contains("StartRequested?.Invoke(this, new RoutedEventArgs())", code);
        Assert.Contains("BackRequested?.Invoke(this, new RoutedEventArgs())", code);
        Assert.Contains("private void OnStart(", code);
        Assert.Contains("private void OnBack(", code);
        Assert.Contains("private void RequestStart()", code);

        // Никакой собственной обработки фокуса/выделения/каретки TextBox:
        // наведение, фокус и нажатие — стили, редактирование — штатный TextBox.
        foreach (var removed in new[]
                 {
                     "BindFieldState", "field-focused", "field-keyboard-focus", "field-selection",
                     "ClearAutoSelection", "ClearSelection", "SelectionStart", "SelectionEnd",
                     "PointerPressed +=", "SelectAll", "PropertyChanged +="
                 })
        {
            Assert.DoesNotContain(removed, code, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void ViewAndCode_OpenWithoutAutomaticFocusOrNameSelection()
    {
        var doc = XDocument.Parse(File.ReadAllText(ViewPath));
        var code = File.ReadAllText(CodePath);
        var root = doc.Root!;

        // Экран получает невидимый фокус-контейнер, но не поле: Tab сразу ведёт
        // к первому имени, Shift+Tab — к последней кнопке; поля при открытии
        // полностью равноправны и не содержат ни каретки, ни выделения.
        Assert.Equal("True", Attribute(root, "Focusable"));
        Assert.Equal("False", Attribute(root, "IsTabStop"));
        Assert.Equal("{x:Null}", Attribute(root, "FocusAdorner"));
        Assert.Equal("Cycle", Attribute(root, "KeyboardNavigation.TabNavigation"));
        Assert.Equal("Подготовка к бою", Attribute(root, "AutomationProperties.Name"));
        Assert.DoesNotContain("SelectAll", code, StringComparison.Ordinal);
        Assert.DoesNotContain("SelectAll", File.ReadAllText(ViewPath), StringComparison.Ordinal);
        Assert.DoesNotContain("PlayerOneInput.Focus", code, StringComparison.Ordinal);
        Assert.DoesNotContain("PlayerTwoInput.Focus", code, StringComparison.Ordinal);

        // Собственных классов/логики фокуса и выделения нет: работают
        // штатный TextBox и CSS-состояния :pointerover / :focus-within.
        Assert.DoesNotContain("ClearSelection", code, StringComparison.Ordinal);
        Assert.DoesNotContain("CaretIndex =", code, StringComparison.Ordinal);

        var inputs = doc.Descendants().Where(e => e.Name.LocalName == "TextBox").ToArray();
        Assert.Equal(2, inputs.Length);
        Assert.All(inputs, input =>
        {
            Assert.Contains("brush-field-input", Classes(input));
            Assert.Null(Attribute(input, "SelectionStart"));
            Assert.Null(Attribute(input, "SelectionEnd"));
            Assert.Null(Attribute(input, "CaretIndex"));
            Assert.Null(Attribute(input, "ToolTip.Tip"));
        });
    }

    [Fact]
    public void States_AreMenuAlignedAndMinimal()
    {
        var doc = XDocument.Parse(File.ReadAllText(ViewPath));
        var xaml = File.ReadAllText(ViewPath);

        // Кнопки повторяют пункт главного меню: покой — только чёрная тушь;
        // наведение/клавиатурный фокус — полноценный мазок + светлая подпись;
        // нажатие — мазок 0.90 и подпись #DCC39A; disabled — тушь #655A4F.
        Assert.Equal("0", StyleSetters(doc, "Button.brush-button Image.brush-surface")["Opacity"]);
        Assert.Equal("#18110D", StyleSetters(doc, "TextBlock.brush-button-label")["Foreground"]);
        Assert.Equal("1", StyleSetters(doc, "Button.brush-button:pointerover Image.brush-surface")["Opacity"]);
        Assert.Equal("1", StyleSetters(doc, "Button.brush-button:focus-visible Image.brush-surface")["Opacity"]);
        Assert.Equal("#F3E2C2", StyleSetters(doc, "Button.brush-button:pointerover TextBlock.brush-button-label")["Foreground"]);
        Assert.Equal("#F3E2C2", StyleSetters(doc, "Button.brush-button:focus-visible TextBlock.brush-button-label")["Foreground"]);
        Assert.Equal("0.90", StyleSetters(doc, "Button.brush-button:pressed Image.brush-surface")["Opacity"]);
        Assert.Equal("#DCC39A", StyleSetters(doc, "Button.brush-button:pressed TextBlock.brush-button-label")["Foreground"]);
        Assert.Equal("0", StyleSetters(doc, "Button.brush-button:disabled Image.brush-surface")["Opacity"]);
        Assert.Equal("#655A4F", StyleSetters(doc, "Button.brush-button:disabled TextBlock.brush-button-label")["Foreground"]);
        Assert.Equal("Arrow", StyleSetters(doc, "Button.brush-button:disabled")["Cursor"]);

        // Поля: постоянный насыщенный цветной мазок 100% (виден всегда, в том
        // числе в покое) + всегда светлый текст; наведение не раскрывает мазок.
        var fieldBase = StyleSetters(doc, "TextBox.brush-field-input");
        Assert.Equal("1", StyleSetters(doc, "Grid.brush-field Image.brush-surface")["Opacity"]);
        Assert.Equal("#FFFFFF", fieldBase["Foreground"]);
        Assert.Equal("#FFFFFF", fieldBase["CaretBrush"]);
        Assert.Equal("#D9FFFFFF", fieldBase["PlaceholderForeground"]);
        AssertSelectionBrush(doc, "TextBox.brush-field-input", "{x:Static screens:MatchSetupAssets.SelectionPlayerOne}", "0.52");
        AssertSelectionBrush(doc, "TextBox.brush-field-input.player-one", "{x:Static screens:MatchSetupAssets.SelectionPlayerOne}", "0.52");
        AssertSelectionBrush(doc, "TextBox.brush-field-input.player-two", "{x:Static screens:MatchSetupAssets.SelectionPlayerTwo}", "0.52");
        Assert.Equal("#FFFFFF", fieldBase["SelectionForegroundBrush"]);

        // Фокус не меняет мазок/текст: он лишь скрывает слой отображения имени
        // и показывает штатный TextBox с прокруткой; мазок и цвета постоянны.
        var fieldSelectors = doc.Descendants()
            .Where(e => e.Name.LocalName == "Style" && e.Attribute("Selector") is not null)
            .Select(e => (string)e.Attribute("Selector")!)
            .Where(s => s.StartsWith("Grid.brush-field", StringComparison.Ordinal))
            .ToArray();
        Assert.Equal(new[]
        {
            "Grid.brush-field Image.brush-surface",
            "Grid.brush-field:focus-within TextBlock.brush-field-display"
        }, fieldSelectors);
        Assert.DoesNotContain("0.35", xaml, StringComparison.Ordinal);

        // Никаких дополнительных индикаторов и наложения состояний.
        Assert.DoesNotContain("focus-mark", xaml, StringComparison.Ordinal);
        Assert.Equal(1, xaml.Split("washi-underline").Length - 1);
    }

    [Fact]
    public void Tooltips_RemoveRedundantVisibleTextHintsOnly()
    {
        // Подготовка: ни одной ToolTip; доступные имена остаются.
        Assert.DoesNotContain("ToolTip", File.ReadAllText(ViewPath), StringComparison.Ordinal);
        var setupDoc = XDocument.Parse(File.ReadAllText(ViewPath));
        Assert.Equal("Назад к главному меню", Attribute(Named(setupDoc, "BackFromSetup"), "AutomationProperties.Name"));
        Assert.Equal("{Binding PrimaryActionLabel}", Attribute(Named(setupDoc, "StartMatchButton"), "AutomationProperties.Name"));

        // Результаты: удалены подсказки, повторявшие видимые имя победителя и имена игроков.
        var resultsPath = Path.Combine(Root, "src", "Kageyomi.App", "Views", "Screens", "ResultsView.axaml");
        var results = File.ReadAllText(resultsPath);
        Assert.DoesNotContain("ToolTip", results, StringComparison.Ordinal);
        Assert.Contains("Text=\"{Binding OutcomeHeadline}\"", results);
        Assert.Contains("Text=\"{Binding PlayerOneName}\"", results);
        Assert.Contains("Text=\"{Binding PlayerTwoName}\"", results);

        // Осмысленные подсказки сохранены: пояснения механик HUD, полные имена
        // у обрезанных подписей, названия пиктограмм, причины disabled, подсказки
        // управления и навигационные пояснения.
        var hud = File.ReadAllText(Path.Combine(Root, "src", "Kageyomi.App", "Views", "FighterHud.axaml"));
        Assert.Contains("ToolTip.Tip=\"{Binding Name}\"", hud);
        // HUD #40: подсказка здоровья теперь содержит текущий и прогнозируемый ресурс.
        var hudDoc = XDocument.Parse(hud);
        var healthMeter = Named(hudDoc, "HealthForecastMeter");
        var healthRow = healthMeter.Ancestors().First(e =>
            e.Elements().Any(child => child.Name.LocalName == "ToolTip.Tip"));
        var healthTip = healthRow.Elements().Single(e => e.Name.LocalName == "ToolTip.Tip");
        Assert.Contains(healthTip.Descendants(), e =>
            e.Name.LocalName == "TextBlock" &&
            Attribute(e, "Text") == "{ReflectionBinding #HealthForecastMeter.ForecastTooltip}");
        var battle = File.ReadAllText(Path.Combine(Root, "src", "Kageyomi.App", "Views", "BattleView.axaml"));
        Assert.Contains("AutomationProperties.HelpText=\"{Binding ConfirmationHelp}\"", battle);
        Assert.Contains("<Setter Property=\"ToolTip.Tip\" Value=\"{Binding Name}\" />", battle);
        var battleDoc = XDocument.Parse(battle);
        var confirmDecision = Named(battleDoc, "ConfirmDecision");
        Assert.Null(Attribute(confirmDecision, "ToolTip.Tip"));
        Assert.Null(Attribute(confirmDecision, "ToolTip.ShowOnDisabled"));
        var guide = File.ReadAllText(Path.Combine(Root, "src", "Kageyomi.App", "Views", "Screens", "HowToPlayView.axaml"));
        Assert.Contains("AutomationProperties.Name=\"Назад\"", guide);
        Assert.Contains("AutomationProperties.Name=\"{Binding Title}\"", guide);
        var lan = File.ReadAllText(Path.Combine(Root, "src", "Kageyomi.App", "Views", "Screens", "LanSetupView.axaml"));
        // LAN: удалённых причин disabled с технической заглушкой больше нет;
        // подсказка остаётся только у обрезанных метаданных адреса и длинной ошибки.
        Assert.DoesNotContain("ToolTip.ShowOnDisabled=\"True\"", lan);
        Assert.Contains("ToolTip.Tip=\"{Binding Descriptor}\"", lan);
        Assert.Contains("ToolTip.Tip=\"{Binding ErrorDetail}\"", lan);
    }

    // --- Текстуры: обрезка по видимым границам, оптимизация, кэш ---

    [Fact]
    public void Assets_AreCroppedToVisibleBrushBoundsAndOptimized()
    {
        using var background = SKBitmap.Decode(Path.Combine(AssetDir, "local_setup_background.jpg"));
        Assert.NotNull(background);
        Assert.Equal(1920, background.Width);
        Assert.Equal(1080, background.Height);
        Assert.Equal(255, background.GetPixel(0, 0).Alpha);

        // Кнопки показываются 360×88, поля — 430×80 design-px; текстуры обрезаны
        // по фактическим alpha-границам мазка (+2–3 px запаса на бахрому), поэтому
        // прямоугольник PNG почти совпадает с видимым мазком.
        var expected = new Dictionary<string, (int Width, int Height, int MinAlpha, int MaxAlpha)>
        {
            ["brush_button_back.png"] = (400, 98, 29_000, 32_000),
            ["brush_button_start.png"] = (400, 98, 29_000, 32_000),
            ["brush_input_player1.png"] = (516, 96, 36_000, 39_000),
            ["brush_input_player2.png"] = (516, 96, 36_000, 39_000)
        };

        var hashes = new HashSet<string>(StringComparer.Ordinal);
        long totalBytes = 0;
        foreach (var (file, spec) in expected)
        {
            var path = Path.Combine(AssetDir, file);
            totalBytes += new FileInfo(path).Length;
            using var bitmap = SKBitmap.Decode(path);
            Assert.NotNull(bitmap);
            Assert.Equal(spec.Width, bitmap.Width);
            Assert.Equal(spec.Height, bitmap.Height);
            Assert.Equal(0, bitmap.GetPixel(0, 0).Alpha);
            Assert.Equal(0, bitmap.GetPixel(bitmap.Width - 1, bitmap.Height - 1).Alpha);

            var minX = int.MaxValue;
            var minY = int.MaxValue;
            var maxX = -1;
            var maxY = -1;
            var alphaPixels = 0;
            for (var y = 0; y < bitmap.Height; y++)
            for (var x = 0; x < bitmap.Width; x++)
            {
                if (bitmap.GetPixel(x, y).Alpha <= 5) continue;
                alphaPixels++;
                minX = Math.Min(minX, x);
                maxX = Math.Max(maxX, x);
                minY = Math.Min(minY, y);
                maxY = Math.Max(maxY, y);
            }

            Assert.InRange(alphaPixels, spec.MinAlpha, spec.MaxAlpha);
            // Обрезка по видимым границам: прозрачных полей не больше 6 px с каждой стороны.
            Assert.True(minX <= 3 && minY <= 3, $"{file}: слишком большое прозрачное поле слева/сверху ({minX},{minY}).");
            Assert.True(bitmap.Width - 1 - maxX <= 3 && bitmap.Height - 1 - maxY <= 3,
                $"{file}: слишком большое прозрачное поле справа/снизу.");
            Assert.True((maxX - minX + 1) >= bitmap.Width - 5);
            Assert.True((maxY - minY + 1) >= bitmap.Height - 5);

            hashes.Add(Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(path))));
        }

        Assert.Equal(expected.Count, hashes.Count);
        totalBytes += new FileInfo(Path.Combine(AssetDir, "local_setup_background.jpg")).Length;
        Assert.InRange(totalBytes, 800_000, 900_000); // ≈825 КБ всего (было ≈1.87 МБ)
    }

    [Fact]
    public void Assets_AreDecodedOnceCachedAndReleasedOnWindowClose()
    {
        var assets = File.ReadAllText(AssetsCodePath);
        var window = File.ReadAllText(Path.Combine(Root, "src", "Kageyomi.App", "Views", "MainWindow.axaml.cs"));

        Assert.Contains("private static readonly object Gate = new();", assets);
        Assert.Contains("internal static int DecodeCount { get; private set; }", assets);
        Assert.Contains("lock (Gate)", assets);
        Assert.Contains("if (slot is null)", assets);
        Assert.Contains("AssetLoader.Open(new Uri(Root + file))", assets);
        Assert.Contains("slot = new Bitmap(stream);", assets);
        Assert.Contains("DecodeCount++;", assets);
        Assert.Contains("internal static void Dispose()", assets);
        Assert.Contains("_background?.Dispose();", assets);
        Assert.Contains("_selectionPlayerOne?.Dispose();", assets);
        Assert.Contains("_selectionPlayerTwo?.Dispose();", assets);
        Assert.Contains("DecodeCount = 0;", assets);
        Assert.Contains("MatchSetupAssets.Dispose();", window);
        Assert.Single(System.Text.RegularExpressions.Regex.Matches(assets, @"new Bitmap\(stream\)"));

        foreach (var property in new[] { "Background", "ButtonBack", "ButtonStart", "InputPlayerOne", "InputPlayerTwo", "SelectionPlayerOne", "SelectionPlayerTwo" })
            Assert.Contains($"public static Bitmap {property} => Get(", assets);

        // В приложении семь файлов: фон, четыре независимых мазка и две текстуры выделения.
        var files = Directory.GetFiles(AssetDir).Select(Path.GetFileName).OrderBy(n => n, StringComparer.Ordinal).ToArray();
        Assert.Equal(
            new[]
            {
                "brush_button_back.png",
                "brush_button_start.png",
                "brush_input_player1.png",
                "brush_input_player2.png",
                "local_setup_background.jpg",
                "selection_player1.png",
                "selection_player2.png"
            },
            files);
    }

    // --- Вспомогательные методы ---

    private static string FindRepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "KAGEYOMI.slnx")))
            dir = dir.Parent;
        return dir?.FullName ?? throw new DirectoryNotFoundException("Repository root not found.");
    }

    private static string? Attribute(XElement element, string name) => element.Attribute(name)?.Value;

    private static string? Attribute(XElement element, XName name) => element.Attribute(name)?.Value;

    private static string[] Classes(XElement element) =>
        (Attribute(element, "Classes") ?? string.Empty).Split(' ', StringSplitOptions.RemoveEmptyEntries);

    private static XElement Named(XDocument doc, string name) =>
        doc.Descendants().Single(e => Attribute(e, Xaml + "Name") == name);

    private static void AssertSelectionBrush(XDocument doc, string selector, string expectedSource, string expectedOpacity)
    {
        var style = doc.Descendants().Single(e =>
            e.Name.LocalName == "Style" && Attribute(e, "Selector") == selector);
        var setter = style.Elements().Single(e =>
            e.Name.LocalName == "Setter" && Attribute(e, "Property") == "SelectionBrush");
        var brush = setter.Elements().Single(e => e.Name.LocalName == "ImageBrush");
        Assert.Equal(expectedSource, Attribute(brush, "Source"));
        Assert.Equal("Fill", Attribute(brush, "Stretch"));
        Assert.Equal(expectedOpacity, Attribute(brush, "Opacity"));
    }

    private static Dictionary<string, string> StyleSetters(XDocument doc, string selector)
    {
        var style = doc.Descendants().Single(e =>
            e.Name.LocalName == "Style" && Attribute(e, "Selector") == selector);
        return style.Elements()
            .Where(e => e.Name.LocalName == "Setter" && e.Attribute("Value") is not null)
            .ToDictionary(e => (string)e.Attribute("Property")!, e => (string)e.Attribute("Value")!);
    }
}
