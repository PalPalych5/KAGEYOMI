using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Xml.Linq;
using Kageyomi.App.Localization;
using Kageyomi.App.Models;
using Kageyomi.App.ViewModels;
using Kageyomi.App.Views.Screens;
using SkiaSharp;
using Xunit;

namespace Kageyomi.App.Tests;

/// <summary>
/// Презентационные гарантии экрана подготовки локального матча (Issue #44, второй проход):
/// свободная композиция на васи без карточек, две колонки с деликатным вертикальным мазком,
/// поля washi-input (Lora 23, полная ширина), сдержанные кнопки 46/27, одна подсказка и
/// зарезервированная строка ошибки. Поведение и тексты тренировочного режима сохраняются.
/// </summary>
public sealed class MatchSetupPresentationTests
{
    private static readonly XNamespace Xaml = "http://schemas.microsoft.com/winfx/2006/xaml";
    private static readonly string Root = FindRepoRoot();
    private static readonly string ViewPath = Path.Combine(Root, "src", "Kageyomi.App", "Views", "Screens", "MatchSetupView.axaml");
    private static readonly string CodePath = Path.Combine(Root, "src", "Kageyomi.App", "Views", "Screens", "MatchSetupView.axaml.cs");

    private static readonly string[] ExpectedSharedClasses =
    [
        "typo-eyebrow", "typo-page-title", "typo-reading", "typo-label", "typo-caption",
        "typo-action", "washi-input", "washi-underline", "washi-divider", "washi-btn",
        "washi-underline-btn", "highlighted"
    ];

    // --- Тексты и модель ---

    [Fact]
    public void LocalCopy_MatchesSecondPassBrief()
    {
        var vm = new MatchSetupViewModel();

        Assert.False(vm.IsTraining);
        Assert.Equal("ЛОКАЛЬНЫЙ МАТЧ", vm.Eyebrow);
        Assert.Equal("Подготовка к бою", vm.Title);
        Assert.Equal("Начать бой", vm.PrimaryActionLabel);
        Assert.Equal(
            "Два бойца за одним экраном. После выбора первого управление перейдёт второму.",
            vm.Subtitle);
        Assert.DoesNotContain(";", vm.Subtitle);
    }

    [Fact]
    public void TrainingCopyContract_IsPreservedForInfrastructureTests()
    {
        var vm = new MatchSetupViewModel(MatchMode.Training);

        Assert.True(vm.IsTraining);
        Assert.Equal("СВОБОДНАЯ ТРЕНИРОВКА", vm.Eyebrow);
        Assert.Equal("Тренировка", vm.Title);
        Assert.Equal("Начать тренировку", vm.PrimaryActionLabel);
        Assert.False(string.IsNullOrWhiteSpace(vm.ModeNote));
        Assert.StartsWith("Один человек управляет обоими бойцами.", vm.Subtitle);
        Assert.Equal("Игрок 1", vm.PlayerOneName);
        Assert.Equal("Игрок 2", vm.PlayerTwoName);
    }

    [Fact]
    public void ModeSwitch_UpdatesLocalizedCopyAndKeepsTrainingFallback()
    {
        var vm = new MatchSetupViewModel();
        var raised = new List<string?>();
        vm.PropertyChanged += (_, change) => raised.Add(change.PropertyName);

        vm.Mode = MatchMode.Training;

        Assert.True(vm.IsTraining);
        Assert.False(vm.IsLocal);
        Assert.Equal("Тренировка", vm.Title);
        Assert.Equal("Начать тренировку", vm.PrimaryActionLabel);
        Assert.Contains(nameof(MatchSetupViewModel.Title), raised);
        Assert.Contains(nameof(MatchSetupViewModel.PrimaryActionLabel), raised);
        Assert.Contains(nameof(MatchSetupViewModel.Subtitle), raised);
        Assert.Contains(nameof(MatchSetupViewModel.Eyebrow), raised);
        Assert.Contains(nameof(MatchSetupViewModel.ModeNote), raised);

        vm.Mode = MatchMode.Local;

        Assert.True(vm.IsLocal);
        Assert.Equal("Подготовка к бою", vm.Title);
        Assert.Equal("Начать бой", vm.PrimaryActionLabel);
        Assert.Equal(
            "Два бойца за одним экраном. После выбора первого управление перейдёт второму.",
            vm.Subtitle);
    }

    [Fact]
    public void PlayerLabels_CombineNumberAndColourForBothColumns()
    {
        var vm = new MatchSetupViewModel();

        Assert.Equal("ИГРОК 1 · ЛАЗУРЬ", vm.PlayerOneLabel);
        Assert.Equal("ИГРОК 2 · КИНОВАРЬ", vm.PlayerTwoLabel);
        Assert.Equal("#539EC9", vm.PlayerOneColorHex);
        Assert.Equal("#CD4634", vm.PlayerTwoColorHex);

        // Цветовые метки сторон остаются в модели для совместимости, даже если не выводятся отдельной строкой.
        Assert.Equal("Лазурь", vm.PlayerOneColorName);
        Assert.Equal("Киноварь", vm.PlayerTwoColorName);
        Assert.False(string.IsNullOrWhiteSpace(vm.ColorsNote));
    }

    [Fact]
    public void NameHint_MentionsMaxLengthAndBothActualDefaultNames()
    {
        var vm = new MatchSetupViewModel();
        var config = vm.BuildConfiguration();

        Assert.Equal(20, MatchSetupViewModel.MaxNameLength);
        Assert.Contains("До 20 символов", vm.NameHint);
        Assert.Contains("пустое имя", vm.NameHint);
        Assert.Contains($"«{BattleText.PlayerOne}»", vm.NameHint);
        Assert.Contains($"«{BattleText.PlayerTwo}»", vm.NameHint);
        Assert.Equal(BattleText.PlayerOne, config.PlayerOneName);
        Assert.Equal(BattleText.PlayerTwo, config.PlayerTwoName);
    }

    [Fact]
    public void Validation_RejectsOverlongNamesAndRecoversWithoutLosingOtherField()
    {
        var vm = new MatchSetupViewModel();
        var raised = new List<string?>();
        vm.PropertyChanged += (_, change) => raised.Add(change.PropertyName);

        vm.PlayerOneName = new string('я', MatchSetupViewModel.MaxNameLength + 1);

        Assert.False(vm.CanStart);
        Assert.True(vm.HasValidationError);
        Assert.Equal("Имя первого бойца длиннее 20 символов.", vm.ValidationMessage);
        Assert.Contains(nameof(MatchSetupViewModel.ValidationMessage), raised);
        Assert.Contains(nameof(MatchSetupViewModel.HasValidationError), raised);
        Assert.Contains(nameof(MatchSetupViewModel.CanStart), raised);

        // Ровно 20 символов (включая пробелы по краям, которые обрезаются) — допустимо.
        vm.PlayerOneName = "  " + new string('я', MatchSetupViewModel.MaxNameLength) + "  ";
        Assert.True(vm.CanStart);
        Assert.False(vm.HasValidationError);
        Assert.Null(vm.ValidationMessage);

        vm.PlayerOneName = "Ая";
        vm.PlayerTwoName = new string('р', MatchSetupViewModel.MaxNameLength + 1);

        Assert.False(vm.CanStart);
        Assert.Equal("Имя второго бойца длиннее 20 символов.", vm.ValidationMessage);

        vm.PlayerTwoName = new string('р', MatchSetupViewModel.MaxNameLength);
        Assert.True(vm.CanStart);
        Assert.Null(vm.ValidationMessage);
    }

    // --- Композиция листа ---

    [Fact]
    public void View_DoesNotReintroduceLegacyScreenClassesOrDuplicateNotes()
    {
        var xaml = File.ReadAllText(ViewPath);
        var doc = XDocument.Parse(xaml);

        var classTokens = doc.Descendants()
            .SelectMany(e => Classes(e))
            .Distinct()
            .ToArray();

        Assert.DoesNotContain(classTokens, token => token.StartsWith("screen-", StringComparison.Ordinal));
        Assert.DoesNotContain("screen-", xaml, StringComparison.Ordinal);
        Assert.DoesNotContain("WashiScreenStyles", xaml, StringComparison.Ordinal);
        Assert.DoesNotContain("ModeNote", xaml, StringComparison.Ordinal);
        Assert.DoesNotContain("ColorsNote", xaml, StringComparison.Ordinal);
        Assert.DoesNotContain("Цветовая метка", xaml, StringComparison.Ordinal);

        // Используются только общие классы типографики и васи из брифа.
        foreach (var expected in ExpectedSharedClasses)
            Assert.Contains(expected, classTokens);
    }

    [Fact]
    public void View_LocalStylesOnlyCoverScreenSpecificDotAndBrush()
    {
        var doc = XDocument.Parse(File.ReadAllText(ViewPath));
        var selectors = doc.Descendants()
            .Where(e => e.Name.LocalName == "Style" && e.Attribute("Selector") is not null)
            .Select(e => (string)e.Attribute("Selector")!)
            .ToArray();

        Assert.Equal(new[] { "Border.setup-brush", "Border.setup-dot" }, selectors.OrderBy(s => s, StringComparer.Ordinal).ToArray());
        Assert.DoesNotContain(doc.Descendants(), e => e.Name.LocalName == "StyleInclude");

        // Никаких локальных переопределений типографики, полей и кнопок — только общие стили.
        var xaml = File.ReadAllText(ViewPath);
        Assert.DoesNotContain("DisplayFont", xaml, StringComparison.Ordinal);
        Assert.DoesNotContain("Caveat", xaml, StringComparison.Ordinal);
        Assert.DoesNotContain("typo-button", xaml, StringComparison.Ordinal);
        Assert.DoesNotContain("FontFamily", xaml, StringComparison.Ordinal);
        Assert.DoesNotContain("FontSize=\"30\"", xaml, StringComparison.Ordinal);
        Assert.DoesNotContain("FontSize=\"32\"", xaml, StringComparison.Ordinal);
    }

    [Fact]
    public void View_KeepsBriefContentFields()
    {
        var doc = XDocument.Parse(File.ReadAllText(ViewPath));
        var sheet = doc.Descendants().Single(e => e.Name.LocalName == "Grid" && Attribute(e, "Width") == "900" && Attribute(e, "Height") == "600");

        var content = sheet.Elements().Single(e => e.Name.LocalName == "Grid" && e.Attribute("RowDefinitions") is not null);

        Assert.Equal("Auto,*,Auto,Auto", Attribute(content, "RowDefinitions"));
        Assert.Equal("54,40,54,32", Attribute(content, "Margin"));
    }

    [Fact]
    public void View_HeaderIsCenteredAndUsesSharedTypeScale()
    {
        var doc = XDocument.Parse(File.ReadAllText(ViewPath));

        var eyebrow = Named(doc, "SetupEyebrow");
        var title = Named(doc, "SetupTitle");
        var subtitle = Named(doc, "SetupSubtitle");

        Assert.Equal(new[] { "typo-eyebrow" }, Classes(eyebrow));
        Assert.Equal("{Binding Eyebrow}", Attribute(eyebrow, "Text"));
        Assert.Equal("Center", Attribute(eyebrow, "HorizontalAlignment"));

        Assert.Equal(new[] { "typo-page-title" }, Classes(title));
        Assert.Equal("{Binding Title}", Attribute(title, "Text"));
        Assert.Equal("1", Attribute(title, "AutomationProperties.HeadingLevel"));
        Assert.Equal("Center", Attribute(title, "HorizontalAlignment"));

        Assert.Equal(new[] { "typo-reading" }, Classes(subtitle));
        Assert.Equal("{Binding Subtitle}", Attribute(subtitle, "Text"));
        Assert.Equal("15", Attribute(subtitle, "FontSize"));
        Assert.Equal("Center", Attribute(subtitle, "TextAlignment"));
        Assert.True(double.Parse(Attribute(subtitle, "MaxWidth")!, CultureInfo.InvariantCulture) <= 720);

        var header = title.Parent!;
        Assert.Equal("StackPanel", header.Name.LocalName);
        Assert.Equal("Center", Attribute(header, "HorizontalAlignment"));
        Assert.Equal(
            new string?[] { "SetupEyebrow", "SetupTitle", null, "SetupSubtitle" },
            header.Elements().Select(e => NamedName(e)).ToArray());

        var underline = header.Elements().Single(e => e.Name.LocalName == "Border");
        Assert.Equal(new[] { "washi-underline" }, Classes(underline));
        Assert.Equal("220", Attribute(underline, "Width"));
        Assert.Equal("Center", Attribute(underline, "HorizontalAlignment"));

        // Заголовок расположен в первой строке сетки контента.
        Assert.Equal("0", Attribute(header, "Grid.Row") ?? "0");
    }

    [Fact]
    public void View_ColumnsAreFreeTwoEqualColumnsSeparatedByVerticalInkBrush()
    {
        var doc = XDocument.Parse(File.ReadAllText(ViewPath));

        var columns = doc.Descendants().Single(e =>
            e.Name.LocalName == "Grid" && Attribute(e, "ColumnDefinitions") == "*,Auto,*");

        var children = columns.Elements().ToArray();
        Assert.Equal(3, children.Length);

        var left = children[0];
        var brush = children[1];
        var right = children[2];

        Assert.Equal("StackPanel", left.Name.LocalName);
        Assert.Equal("2", Attribute(right, "Grid.Column"));
        Assert.Equal(new[] { "StackPanel", "TextBox" }, left.Elements().Select(e => e.Name.LocalName).ToArray());
        Assert.Equal(new[] { "StackPanel", "TextBox" }, right.Elements().Select(e => e.Name.LocalName).ToArray());

        // Колонки симметричны: одинаковая структура, ширина задаётся звёздами, отдельных Width нет.
        Assert.Equal("Center", Attribute(left, "VerticalAlignment"));
        Assert.Equal("Center", Attribute(right, "VerticalAlignment"));
        Assert.Null(left.Attribute("Width"));
        Assert.Null(right.Attribute("Width"));

        Assert.Equal("Border", brush.Name.LocalName);
        Assert.Equal("1", Attribute(brush, "Grid.Column"));
        Assert.Contains("setup-brush", Classes(brush));

        // Мазок: 10×150, Opacity 0.28–0.40, тушевая заливка и альфа vertical.png как маска
        // (сам PNG светлый и на бумаге без маски не читался бы).
        var brushStyle = doc.Descendants().Single(e => e.Name.LocalName == "Style" && Attribute(e, "Selector") == "Border.setup-brush");
        var setters = brushStyle.Elements().Where(e => e.Name.LocalName == "Setter")
            .ToDictionary(e => (string)e.Attribute("Property")!, e => e);

        Assert.Equal("10", AttributeValue(setters["Width"]));
        Assert.Equal("150", AttributeValue(setters["Height"]));
        var opacity = double.Parse(AttributeValue(setters["Opacity"])!, CultureInfo.InvariantCulture);
        Assert.InRange(opacity, 0.28, 0.40);
        Assert.Equal("{DynamicResource WashiInk}", AttributeValue(setters["Background"]));
        Assert.Equal("False", AttributeValue(setters["IsHitTestVisible"]));

        var maskBrush = setters["OpacityMask"].Descendants().Single(e => e.Name.LocalName == "ImageBrush");
        Assert.Equal("/Assets/Deck/vertical.png", (string?)maskBrush.Attribute("Source"));
        Assert.Equal("Fill", (string?)maskBrush.Attribute("Stretch"));
    }

    [Fact]
    public void View_ColumnLabelsCarryColourDotAndNoCardsAroundFields()
    {
        var doc = XDocument.Parse(File.ReadAllText(ViewPath));
        var columns = doc.Descendants().Single(e =>
            e.Name.LocalName == "Grid" && Attribute(e, "ColumnDefinitions") == "*,Auto,*");
        var children = columns.Elements().ToArray();

        CheckColumn(children[0], "PlayerOneLabel", "PlayerOneColorHex");
        CheckColumn(children[2], "PlayerTwoLabel", "PlayerTwoColorHex");

        static void CheckColumn(XElement column, string labelBinding, string colourBinding)
        {
            var labelRow = column.Elements().First();
            Assert.Equal("StackPanel", labelRow.Name.LocalName);
            Assert.Equal("Horizontal", Attribute(labelRow, "Orientation"));

            var dot = labelRow.Elements().First();
            Assert.Equal("Border", dot.Name.LocalName);
            Assert.Contains("setup-dot", Classes(dot));
            Assert.Equal($"{{Binding {colourBinding}}}", Attribute(dot, "Background"));

            var label = labelRow.Elements().Last();
            Assert.Equal("TextBlock", label.Name.LocalName);
            Assert.Contains("typo-eyebrow", Classes(label));
            Assert.Equal($"{{Binding {labelBinding}}}", Attribute(label, "Text"));
            Assert.Equal("{DynamicResource WashiInkSecondary}", Attribute(label, "Foreground"));

            // Никаких карточек/подложек: колонка состоит только из строки подписи и поля.
            Assert.Equal(2, column.Elements().Count());
            Assert.DoesNotContain(column.Descendants(), e => e.Name.LocalName == "Border" && Classes(e).Any(c => c.StartsWith("screen-", StringComparison.Ordinal)));
        }
    }

    [Fact]
    public void View_NameFieldsUseWashiInputFullWidthLoraAndPreserveAccessibility()
    {
        var doc = XDocument.Parse(File.ReadAllText(ViewPath));
        var fields = doc.Descendants().Where(e => e.Name.LocalName == "TextBox").ToArray();

        Assert.Equal(2, fields.Length);
        CheckField(fields[0], "PlayerOneInput", "PlayerOneName", "Игрок 1", "Имя первого бойца");
        CheckField(fields[1], "PlayerTwoInput", "PlayerTwoName", "Игрок 2", "Имя второго бойца");

        static void CheckField(XElement field, string name, string bindingName, string placeholder, string automationName)
        {
            Assert.Equal(name, Attribute(field, Xaml + "Name"));
            Assert.Contains("washi-input", Classes(field));
            Assert.Equal("20", Attribute(field, "MaxLength"));
            Assert.Equal(placeholder, Attribute(field, "PlaceholderText"));
            Assert.Equal(automationName, Attribute(field, "AutomationProperties.Name"));
            Assert.Equal($"{{Binding {bindingName}, Mode=TwoWay, UpdateSourceTrigger=PropertyChanged}}", Attribute(field, "Text"));

            // Шрифт (Lora 23), высота и линия приходят из общего TextBox.washi-input, не задаются локально.
            Assert.Null(field.Attribute("FontFamily"));
            Assert.Null(field.Attribute("FontSize"));
            Assert.Null(field.Attribute("Width"));
            Assert.Null(field.Attribute("HorizontalAlignment"));
        }
    }

    [Fact]
    public void View_ReservesSingleMessageRowForHintOrValidationError()
    {
        var doc = XDocument.Parse(File.ReadAllText(ViewPath));

        var hint = Named(doc, "NameHintText");
        var error = Named(doc, "ValidationMessageText");

        Assert.Contains("typo-caption", Classes(hint));
        Assert.Equal("{Binding NameHint}", Attribute(hint, "Text"));
        Assert.Equal("{Binding !HasValidationError}", Attribute(hint, "IsVisible"));
        Assert.Equal("{DynamicResource WashiInkMuted}", Attribute(hint, "Foreground"));
        Assert.Equal("Center", Attribute(hint, "TextAlignment"));

        Assert.Contains("typo-label", Classes(error));
        Assert.Equal("13", Attribute(error, "FontSize"));
        Assert.Equal("{Binding ValidationMessage}", Attribute(error, "Text"));
        Assert.Equal("{Binding HasValidationError}", Attribute(error, "IsVisible"));
        Assert.Equal("{DynamicResource WashiVermilion}", Attribute(error, "Foreground"));
        Assert.Equal("Center", Attribute(error, "TextAlignment"));

        // Обе строки лежат в одной ячейке фиксированной высоты: подсказка сменяется ошибкой без сдвига.
        var messageGrid = hint.Parent!;
        Assert.Same(error.Parent, messageGrid);
        Assert.Equal("Grid", messageGrid.Name.LocalName);
        Assert.Equal("22", Attribute(messageGrid, "Height"));
        Assert.Equal(2, messageGrid.Elements().Count());

        // Строка ошибки/подсказки одна; в колонках нет собственных сообщений и переключаемой видимости.
        Assert.Single(doc.Descendants(), e => Attribute(e, "Text") == "{Binding ValidationMessage}");
        Assert.Single(doc.Descendants(), e => Attribute(e, "Text") == "{Binding NameHint}");
        Assert.Single(doc.Descendants(), e => Attribute(e, "IsVisible") == "{Binding HasValidationError}");

        var columns = doc.Descendants().Single(e =>
            e.Name.LocalName == "Grid" && Attribute(e, "ColumnDefinitions") == "*,Auto,*");
        var columnChildren = columns.Elements().Where(e => e.Name.LocalName == "StackPanel");
        Assert.All(columnChildren, column => Assert.DoesNotContain(column.Descendants(), e => e.Attribute("IsVisible") is not null));

        // Подсказка/ошибка отделены от колонок тонким кистевым разделителем.
        var messageBlock = messageGrid.Parent!;
        Assert.Equal("StackPanel", messageBlock.Name.LocalName);
        var divider = messageBlock.Elements().First();
        Assert.Equal("Border", divider.Name.LocalName);
        Assert.Contains("washi-divider", Classes(divider));
    }

    [Fact]
    public void View_ActionRowKeepsBackAndPrimaryActionWithRestrainedTypography()
    {
        var doc = XDocument.Parse(File.ReadAllText(ViewPath));

        var back = Named(doc, "BackFromSetup");
        var start = Named(doc, "StartMatchButton");

        Assert.Equal(new[] { "washi-underline-btn" }, Classes(back));
        Assert.Equal("OnBack", Attribute(back, "Click"));
        Assert.Equal("Left", Attribute(back, "HorizontalAlignment"));
        Assert.Equal("Назад к главному меню", Attribute(back, "AutomationProperties.Name"));
        Assert.Equal("Назад", Attribute(back.Elements().Single(), "Text"));
        Assert.Equal(new[] { "typo-action" }, Classes(back.Elements().Single()));

        Assert.Equal(new[] { "washi-btn", "highlighted" }, Classes(start));
        Assert.Equal("OnStart", Attribute(start, "Click"));
        Assert.Equal("Right", Attribute(start, "HorizontalAlignment"));
        Assert.Equal("2", Attribute(start, "Grid.Column"));
        Assert.Equal("{Binding CanStart}", Attribute(start, "IsEnabled"));
        Assert.Equal("{Binding PrimaryActionLabel}", Attribute(start, "AutomationProperties.Name"));
        Assert.Equal("{Binding PrimaryActionLabel}", Attribute(start, "ToolTip.Tip"));

        // WashiStroke.AttachToButton работает только с TextBlock в качестве прямого Content кнопки.
        var label = Assert.IsType<XElement>(start.Elements().Single());
        Assert.Equal("TextBlock", label.Name.LocalName);
        Assert.Equal(new[] { "typo-action" }, Classes(label));
        Assert.Equal("{Binding PrimaryActionLabel}", Attribute(label, "Text"));

        // Сдержанные габариты: без старых Height=56/MinWidth=236 и подписей 30–32.
        Assert.Null(start.Attribute("Height"));
        Assert.Null(back.Attribute("Height"));
        var startMinWidth = double.Parse(Attribute(start, "MinWidth")!, CultureInfo.InvariantCulture);
        Assert.InRange(startMinWidth, 190, 240);

        var actions = start.Parent!;
        Assert.Equal(back.Parent, actions);
        Assert.Equal("Grid", actions.Name.LocalName);
        Assert.Equal("Auto,*,Auto", Attribute(actions, "ColumnDefinitions"));

        // Нижний ряд поднят внутренним отступом над рваной кромкой листа: у правого края
        // она выше, и мазок главного действия не должен с ней сливаться.
        var margin = ParseNumbers(Attribute(actions, "Margin")!);
        Assert.Equal(4, margin.Length);
        Assert.True(margin[3] >= 16, $"Ожидался нижний внутренний отступ ряда действий ≥ 16, получено {margin[3]}.");
    }

    // --- Код-behind: фокус, клавиатура и мазок ---

    [Fact]
    public void View_KeepsControlNamesFocusAndKeyboardContract()
    {
        var code = File.ReadAllText(CodePath);
        var doc = XDocument.Parse(File.ReadAllText(ViewPath));

        Assert.NotNull(Named(doc, "PlayerOneInput"));
        Assert.NotNull(Named(doc, "PlayerTwoInput"));
        Assert.NotNull(Named(doc, "StartMatchButton"));
        Assert.NotNull(Named(doc, "BackFromSetup"));

        Assert.Contains("public event EventHandler<RoutedEventArgs>? StartRequested;", code);
        Assert.Contains("public event EventHandler<RoutedEventArgs>? BackRequested;", code);
        Assert.Contains("public void FocusInitial()", code);
        Assert.Contains("PlayerOneInput.Focus(NavigationMethod.Tab)", code);
        Assert.Contains("PlayerOneInput.SelectAll()", code);
        Assert.Contains("DispatcherPriority.Loaded", code);

        Assert.Contains("e.Key == Key.Escape", code);
        Assert.Contains("BackRequested?.Invoke(this, new RoutedEventArgs())", code);
        Assert.Contains("e.Key == Key.Enter", code);
        Assert.Contains("DataContext is MatchSetupViewModel { CanStart: true }", code);
        Assert.Contains("StartRequested?.Invoke(this, new RoutedEventArgs())", code);
        Assert.Contains("private void OnStart(", code);
        Assert.Contains("private void OnBack(", code);
        Assert.Contains("private void RequestStart()", code);
    }

    [Fact]
    public void CodeBehind_AttachesRestrained46StrokeToPrimaryAction()
    {
        var code = File.ReadAllText(CodePath);
        var call = AttachCall(code);

        Assert.Contains("WashiStroke.AttachToButton(", call);
        Assert.Contains("StartMatchButton", call);
        Assert.Contains("height: PrimaryStrokeHeight", call);
        Assert.Contains("widthFactor: PrimaryStrokeWidthFactor", call);
        Assert.Contains("minHorizontalPadding: PrimaryStrokeMinHorizontalPadding", call);
        Assert.Contains("maxHorizontalPadding: PrimaryStrokeMaxHorizontalPadding", call);
        Assert.Contains("rightShiftFraction: PrimaryStrokeRightShiftFraction", call);
        Assert.Contains("verticalOffset: PrimaryStrokeVerticalOffset", call);

        Assert.Equal(46.0, MatchSetupView.PrimaryStrokeHeight);
        Assert.Equal(1.34, MatchSetupView.PrimaryStrokeWidthFactor);
        Assert.Equal(38.0, MatchSetupView.PrimaryStrokeMinHorizontalPadding);
        Assert.Equal(88.0, MatchSetupView.PrimaryStrokeMaxHorizontalPadding);
        Assert.Equal(0.035, MatchSetupView.PrimaryStrokeRightShiftFraction);
        Assert.Equal(3.0, MatchSetupView.PrimaryStrokeVerticalOffset);

        // Мазок только у главного действия: «Назад» остаётся тонким подчёркиванием.
        var attachStart = code.IndexOf("WashiStroke.AttachToButton(", StringComparison.Ordinal);
        var attachEnd = code.IndexOf(");", attachStart, StringComparison.Ordinal);
        Assert.DoesNotContain("BackFromSetup", code[attachStart..attachEnd]);
    }

    // --- Общие токены, на которые опирается экран ---

    [Fact]
    public void SharedTokens_ProvideLoraInputAndRestrainedTypeScale()
    {
        var typography = XDocument.Parse(File.ReadAllText(Path.Combine(Root, "src", "Kageyomi.App", "Views", "Ui", "TypographyStyles.axaml")));
        var washi = XDocument.Parse(File.ReadAllText(Path.Combine(Root, "src", "Kageyomi.App", "Views", "Ui", "WashiUiStyles.axaml")));

        var eyebrow = SharedSetters(typography, "TextBlock.typo-eyebrow");
        Assert.Equal("{DynamicResource UiFont}", SetterValue(eyebrow, "FontFamily"));
        Assert.Equal(12.5, double.Parse(SetterValue(eyebrow, "FontSize"), CultureInfo.InvariantCulture));

        var pageTitle = SharedSetters(typography, "TextBlock.typo-page-title");
        Assert.Equal("{DynamicResource DisplayFont}", SetterValue(pageTitle, "FontFamily"));
        Assert.Equal(42, double.Parse(SetterValue(pageTitle, "FontSize"), CultureInfo.InvariantCulture));

        var action = SharedSetters(typography, "TextBlock.typo-action");
        Assert.Equal("{DynamicResource DisplayFont}", SetterValue(action, "FontFamily"));
        Assert.Equal(27, double.Parse(SetterValue(action, "FontSize"), CultureInfo.InvariantCulture));

        Assert.Equal("{DynamicResource UiFont}", SetterValue(SharedSetters(typography, "TextBlock.typo-reading"), "FontFamily"));
        Assert.Equal("{DynamicResource UiFont}", SetterValue(SharedSetters(typography, "TextBlock.typo-label"), "FontFamily"));
        Assert.Equal("{DynamicResource UiFont}", SetterValue(SharedSetters(typography, "TextBlock.typo-caption"), "FontFamily"));

        var underline = SharedSetters(washi, "Border.washi-underline");
        Assert.Equal(3, double.Parse(SetterValue(underline, "Height"), CultureInfo.InvariantCulture));
        var divider = SharedSetters(washi, "Border.washi-divider");
        Assert.Equal(2, double.Parse(SetterValue(divider, "Height"), CultureInfo.InvariantCulture));

        // Поля ввода — Lora 23 Medium, без каллиграфии; высота ≥ 46 и только нижняя линия.
        var input = SharedSetters(washi, "TextBox.washi-input");
        Assert.Equal("{DynamicResource UiFont}", SetterValue(input, "FontFamily"));
        Assert.Equal(23, double.Parse(SetterValue(input, "FontSize"), CultureInfo.InvariantCulture));
        Assert.Equal("Medium", SetterValue(input, "FontWeight"));
        Assert.True(double.Parse(SetterValue(input, "MinHeight"), CultureInfo.InvariantCulture) >= 46);
        Assert.Equal("0,0,0,2", SetterValue(input, "BorderThickness"));
        Assert.Equal("Transparent", SetterValue(input, "Background"));
        Assert.Equal("{DynamicResource WashiVermilion}", SetterValue(SharedSetters(washi, "TextBox.washi-input:focus /template/ Border#PART_BorderElement"), "BorderBrush"));

        // Старый washi-input из WashiScreenStyles (Caveat 30) не должен перекрывать общий стиль.
        var legacyPath = Path.Combine(Root, "src", "Kageyomi.App", "Views", "Ui", "WashiScreenStyles.axaml");
        if (File.Exists(legacyPath))
            Assert.DoesNotContain("TextBox.washi-input", File.ReadAllText(legacyPath), StringComparison.Ordinal);
    }

    [Fact]
    public void MaxLengthNames_FitInsideColumnAtLoraMedium23()
    {
        using var typeface = SKTypeface.FromFile(Path.Combine(Root, "src", "Kageyomi.App", "Assets", "Fonts", "Lora", "Lora-Medium.ttf"));
        Assert.NotNull(typeface);
        using var font = new SKFont(typeface!, 23f);

        // Сетка контента 792 = 357 + (10 + 34 + 34) + 357; внутри поля остаётся 357 − (2 + 4) = 351.
        var innerWidth = (792.0 - (10.0 + 34.0 * 2.0)) / 2.0 - (2.0 + 4.0);

        string[] names =
        [
            "Александр Македонски", // 20 символов
            "Красный Самурай 2026", // 20 символов
            "Константин Великий",   // 18 символов
            "Александр Македонск",  // 19 символов (capture long-names)
            "Красный Самурай 01"    // 18 символов (capture long-names)
        ];

        foreach (var name in names)
        {
            Assert.True(name.Length <= MatchSetupViewModel.MaxNameLength, $"'{name}' длиннее лимита.");
            var width = font.MeasureText(name);
            Assert.True(width <= innerWidth, $"'{name}' ({width:F1} px) не помещается в поле {innerWidth:F1} px.");
        }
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

    private static string? AttributeValue(XElement setter) => setter.Attribute("Value")?.Value;

    private static string[] Classes(XElement element) =>
        (Attribute(element, "Classes") ?? string.Empty).Split(' ', StringSplitOptions.RemoveEmptyEntries);

    private static XElement Named(XDocument doc, string name) =>
        doc.Descendants().Single(e => Attribute(e, Xaml + "Name") == name);

    private static string? NamedName(XElement element) => Attribute(element, Xaml + "Name");

    private static double[] ParseNumbers(string value) =>
        value.Split(',', StringSplitOptions.RemoveEmptyEntries)
            .Select(part => double.Parse(part.Trim(), CultureInfo.InvariantCulture))
            .ToArray();

    private static string AttachCall(string code)
    {
        var start = code.IndexOf("WashiStroke.AttachToButton(", StringComparison.Ordinal);
        Assert.True(start >= 0, "Вызов WashiStroke.AttachToButton не найден.");
        var end = code.IndexOf(");", start, StringComparison.Ordinal);
        Assert.True(end > start, "Не удалось выделить вызов WashiStroke.AttachToButton.");
        return code[start..(end + 2)];
    }

    private static Dictionary<string, string> SharedSetters(XDocument doc, string selector)
    {
        var style = doc.Descendants().Single(e =>
            e.Name.LocalName == "Style" && Attribute(e, "Selector") == selector);
        return style.Elements()
            .Where(e => e.Name.LocalName == "Setter" && e.Attribute("Value") is not null)
            .ToDictionary(e => (string)e.Attribute("Property")!, e => (string)e.Attribute("Value")!);
    }

    private static string SetterValue(Dictionary<string, string> setters, string property) =>
        setters.TryGetValue(property, out var value)
            ? value
            : throw new Xunit.Sdk.XunitException($"Сеттер '{property}' не найден в общем стиле.");
}
