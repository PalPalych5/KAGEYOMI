using System;
using System.IO;
using System.Linq;
using System.Xml.Linq;
using Avalonia.Input;
using Kageyomi.App.Models;
using Kageyomi.App.ViewModels;
using Kageyomi.App.Views;
using Kageyomi.Core;
using SkiaSharp;
using Xunit;

namespace Kageyomi.App.Tests;

/// <summary>
/// Межэкранные инварианты второго прохода Issue #44: новые экраны используют
/// общую систему KAGEYOMI, а не параллельные карточки/типографику.
/// </summary>
public sealed class DesignSystemConsistencyTests
{
    private static readonly string Root = FindRepoRoot();
    private static readonly string Screens = Path.Combine(Root, "src", "Kageyomi.App", "Views", "Screens");

    private static readonly string[] ScreenFiles =
    [
        "MatchSetupView.axaml",
        "LanSetupView.axaml",
        "HowToPlayView.axaml",
        "ResultsView.axaml"
    ];

    [Fact]
    public void ParallelScreenStyleSystemIsRemoved()
    {
        Assert.False(File.Exists(Path.Combine(Root, "src", "Kageyomi.App", "Views", "Ui", "WashiScreenStyles.axaml")));

        var window = File.ReadAllText(Path.Combine(Root, "src", "Kageyomi.App", "Views", "MainWindow.axaml"));
        Assert.DoesNotContain("WashiScreenStyles", window, StringComparison.Ordinal);

        foreach (var file in ScreenFiles)
        {
            var xaml = File.ReadAllText(Path.Combine(Screens, file));
            Assert.DoesNotContain("screen-", xaml, StringComparison.Ordinal);
            Assert.DoesNotContain("WashiScreenStyles", xaml, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void LanUsesApprovedFullBleedLandscapeAndGuideKeepsItsLayout()
    {
        // Сетевые экраны перешли на тот же полноэкранный светлый пейзаж и кистевые
        // компоненты, что подготовка боя, результаты и руководство.
        var lan = File.ReadAllText(Path.Combine(Screens, "LanSetupView.axaml"));
        Assert.Contains("ResultsAssets.Background", lan);
        Assert.Contains("Stretch=\"UniformToFill\"", lan);
        Assert.Contains("Classes=\"lan-title\"", lan);
        Assert.Contains("Classes=\"brush-field\"", lan);
        Assert.Contains("MatchSetupAssets.ButtonBack", lan);
        Assert.Contains("MatchSetupAssets.ButtonStart", lan);
        Assert.Contains("MatchSetupAssets.InputPlayerOne", lan);
        Assert.Contains("MatchSetupAssets.InputPlayerTwo", lan);
        Assert.DoesNotContain("washi_sheet_confirm", lan, StringComparison.Ordinal);
        Assert.DoesNotContain("sumie_dark_backdrop", lan, StringComparison.Ordinal);
        Assert.DoesNotContain("Margin=\"54,40,54,32\"", lan, StringComparison.Ordinal);
        Assert.DoesNotContain("typo-eyebrow", lan, StringComparison.Ordinal);
        Assert.DoesNotContain("typo-action", lan, StringComparison.Ordinal);
        Assert.DoesNotContain("washi-underline-btn", lan, StringComparison.Ordinal);
        Assert.DoesNotContain("washi-btn", lan, StringComparison.Ordinal);
        Assert.DoesNotContain("washi-input", lan, StringComparison.Ordinal);

        // Руководство перешло на утверждённую полноэкранную светлую васи-композицию:
        // без тёмного фона, бумажной карточки, служебного eyebrow и кнопок-мазков.
        var guide = File.ReadAllText(Path.Combine(Screens, "HowToPlayView.axaml"));
        Assert.Contains("ResultsAssets.Background", guide);
        Assert.Contains("Stretch=\"UniformToFill\"", guide);
        Assert.Contains("Classes=\"guide-thin\"", guide);
        Assert.Contains("ScrollBar.guide-thin", guide);
        Assert.DoesNotContain("washi_sheet_confirm", guide, StringComparison.Ordinal);
        Assert.DoesNotContain("sumie_dark_backdrop", guide, StringComparison.Ordinal);
        Assert.DoesNotContain("Margin=\"54,40,54,32\"", guide, StringComparison.Ordinal);
        Assert.DoesNotContain("typo-eyebrow", guide, StringComparison.Ordinal);
        Assert.DoesNotContain("typo-action", guide, StringComparison.Ordinal);
        Assert.DoesNotContain("washi-underline-btn", guide, StringComparison.Ordinal);
        Assert.DoesNotContain("washi-btn", guide);
    }

    [Fact]
    public void LocalSetupUsesApprovedFullBleedPaintingAndBrushControls()
    {
        var xaml = File.ReadAllText(Path.Combine(Screens, "MatchSetupView.axaml"));

        // Единый статический фон с бойцами и четыре независимых мазка из набора Issue #44.
        Assert.Contains("MatchSetupAssets.Background", xaml);
        Assert.Contains("MatchSetupAssets.ButtonBack", xaml);
        Assert.Contains("MatchSetupAssets.ButtonStart", xaml);
        Assert.Contains("MatchSetupAssets.InputPlayerOne", xaml);
        Assert.Contains("MatchSetupAssets.InputPlayerTwo", xaml);
        Assert.DoesNotContain("sprite_sheet", xaml, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("washi_sheet_confirm", xaml, StringComparison.Ordinal);
        Assert.DoesNotContain("sumie_dark_backdrop", xaml, StringComparison.Ordinal);

        // Заголовок и тонкое кистевое подчёркивание остаются из общей типографики/материалов.
        Assert.Contains("typo-display", xaml);
        Assert.Contains("washi-underline", xaml);

        // Избыточные подписи и бумажная карточка убраны вместе со старым набором стилей.
        Assert.DoesNotContain("typo-eyebrow", xaml, StringComparison.Ordinal);
        Assert.DoesNotContain("washi-btn", xaml, StringComparison.Ordinal);
        Assert.DoesNotContain("washi-input", xaml, StringComparison.Ordinal);
        Assert.DoesNotContain("washi-underline-btn", xaml, StringComparison.Ordinal);
        Assert.DoesNotContain("Margin=\"54,40,54,32\"", xaml, StringComparison.Ordinal);
        Assert.DoesNotContain("Лазурь", xaml, StringComparison.Ordinal);
        Assert.DoesNotContain("Киноварь", xaml, StringComparison.Ordinal);
        Assert.DoesNotContain("Локальный матч", xaml, StringComparison.Ordinal);
    }

    [Fact]
    public void ResultsUsesApprovedLandscapeCompositionAndSharedBrushButtons()
    {
        var xaml = File.ReadAllText(Path.Combine(Screens, "ResultsView.axaml"));

        // Полноэкранный светлый пейзаж и сцена 1920×1080 вместо тёмной подложки и листа васи.
        Assert.Contains("ResultsAssets.Background", xaml);
        Assert.Contains("Stretch=\"UniformToFill\"", xaml);
        Assert.Contains("<Viewbox x:Name=\"StageViewbox\"", xaml);
        Assert.Contains("Width=\"1920\" Height=\"1080\"", xaml);
        Assert.DoesNotContain("washi_sheet_confirm", xaml, StringComparison.Ordinal);
        Assert.DoesNotContain("sumie_dark_backdrop", xaml, StringComparison.Ordinal);
        Assert.DoesNotContain("washi-divider", xaml, StringComparison.Ordinal);
        Assert.DoesNotContain("Margin=\"54,40,54,32\"", xaml, StringComparison.Ordinal);
        Assert.DoesNotContain("typo-eyebrow", xaml, StringComparison.Ordinal);
        Assert.DoesNotContain("typo-action", xaml, StringComparison.Ordinal);

        // Два действия в нижних углах используют тот же кистевой язык, что и подготовка боя.
        Assert.Contains("Classes=\"brush-button\"", xaml);
        Assert.Contains("MatchSetupAssets.ButtonBack", xaml);
        Assert.Contains("MatchSetupAssets.ButtonStart", xaml);
        Assert.Contains("Classes=\"typo-display brush-button-label\"", xaml);
        Assert.Contains("Classes=\"button-paper-wash\"", xaml);
        Assert.Contains("Button.brush-button:pointerover Image.brush-surface", xaml);
        Assert.Contains("Button.brush-button:focus-visible Image.brush-surface", xaml);
        Assert.Contains("Button.brush-button:pressed Image.brush-surface", xaml);
        Assert.DoesNotContain("washi-btn", xaml, StringComparison.Ordinal);
        Assert.DoesNotContain("washi-underline-btn", xaml, StringComparison.Ordinal);

        // Шесть нормализованных состояний бойцов на общей сцене.
        foreach (var asset in new[]
                 {
                     "AzureVictory", "AzureDefeat", "AzureDraw",
                     "VermilionVictory", "VermilionDefeat", "VermilionDraw"
                 })
        {
            Assert.Contains($"ResultsAssets.{asset}", xaml);
        }
    }

    [Fact]
    public void LanInputsUseApprovedBrushFieldStyleLikeLocalSetup()
    {
        foreach (var file in new[] { "LanSetupView.axaml" })
        {
            var document = XDocument.Parse(File.ReadAllText(Path.Combine(Screens, file)));
            var textBoxes = document.Descendants()
                .Where(element => element.Name.LocalName == "TextBox")
                .ToList();
            Assert.Equal(5, textBoxes.Count);

            foreach (var box in textBoxes)
            {
                var classes = (string?)box.Attribute("Classes") ?? string.Empty;
                Assert.Contains("brush-field-input", classes.Split(' ', StringSplitOptions.RemoveEmptyEntries));
                Assert.DoesNotContain("washi-input", classes, StringComparison.Ordinal);
            }
        }

        var xaml = File.ReadAllText(Path.Combine(Screens, "LanSetupView.axaml"));
        var inputStart = xaml.IndexOf("TextBox.brush-field-input\"", StringComparison.Ordinal);
        Assert.True(inputStart >= 0);
        var inputEnd = xaml.IndexOf("</Style>", inputStart, StringComparison.Ordinal);
        var inputStyle = xaml[inputStart..inputEnd];
        Assert.Contains("{DynamicResource DisplayFont}", inputStyle);
        Assert.Contains("Value=\"42\"", inputStyle);
        Assert.Contains("Property=\"FontWeight\" Value=\"Bold\"", inputStyle);
        Assert.DoesNotContain("UiFont", inputStyle);

        // Нативные состояния Fluent перекрыты: ни рамок, ни прямоугольных заливок.
        Assert.Contains("TextBox.brush-field-input:pointerover /template/ Border#PART_BorderElement", xaml);
        Assert.Contains("TextBox.brush-field-input:focus /template/ Border#PART_BorderElement", xaml);
        Assert.Contains("<Setter Property=\"Background\" Value=\"Transparent\" />", inputStyle);
    }

    [Fact]
    public void SetupBrushInputsUseConsistentCaveatBoldLikeOtherPlayerNames()
    {
        var document = XDocument.Parse(File.ReadAllText(Path.Combine(Screens, "MatchSetupView.axaml")));
        var textBoxes = document.Descendants()
            .Where(element => element.Name.LocalName == "TextBox")
            .ToList();
        Assert.Equal(2, textBoxes.Count);

        foreach (var box in textBoxes)
        {
            var classes = (string?)box.Attribute("Classes") ?? string.Empty;
            Assert.Contains("brush-field-input", classes.Split(' ', StringSplitOptions.RemoveEmptyEntries));
        }

        var xaml = File.ReadAllText(Path.Combine(Screens, "MatchSetupView.axaml"));
        var inputStart = xaml.IndexOf("TextBox.brush-field-input\"", StringComparison.Ordinal);
        Assert.True(inputStart >= 0);
        var inputEnd = xaml.IndexOf("</Style>", inputStart, StringComparison.Ordinal);
        var inputStyle = xaml[inputStart..inputEnd];
        Assert.Contains("{DynamicResource DisplayFont}", inputStyle);
        Assert.Contains("Value=\"42\"", inputStyle);
        Assert.Contains("Property=\"FontWeight\" Value=\"Bold\"", inputStyle);
        Assert.DoesNotContain("UiFont", inputStyle);
    }

    [Fact]
    public void ResultsUsesExistingInkHealthIndicatorsWithoutCardsOrGiantStroke()
    {
        var xaml = File.ReadAllText(Path.Combine(Screens, "ResultsView.axaml"));

        Assert.Contains("views:InkMeter", xaml);
        Assert.Contains("Gauge=\"Health\"", xaml);
        Assert.Contains("Red=\"True\"", xaml);
        Assert.Contains("Red=\"False\"", xaml);

        // Карточки, чипы и прежний гигантский мазок не возвращаются.
        Assert.DoesNotContain("hover_stroke", xaml, StringComparison.Ordinal);
        Assert.DoesNotContain("result-card", xaml, StringComparison.Ordinal);
        Assert.DoesNotContain("result-stats-card", xaml, StringComparison.Ordinal);
        Assert.DoesNotContain("result-winner-chip", xaml, StringComparison.Ordinal);
        Assert.DoesNotContain("screen-inset", xaml, StringComparison.Ordinal);
        Assert.DoesNotContain("result-inset", xaml, StringComparison.Ordinal);

        // Исход — крупная каллиграфия концепта (Caveat 158), а не прежние 68.
        var outcomeStart = xaml.IndexOf("TextBlock.result-title\"", StringComparison.Ordinal);
        Assert.True(outcomeStart >= 0);
        var outcomeEnd = xaml.IndexOf("</Style>", outcomeStart, StringComparison.Ordinal);
        var outcomeStyle = xaml[outcomeStart..outcomeEnd];
        Assert.Contains("{DynamicResource DisplayFont}", outcomeStyle);
        Assert.Contains("Value=\"158\"", outcomeStyle);
        Assert.DoesNotContain("Value=\"68\"", outcomeStyle);
        Assert.DoesNotContain("Value=\"80\"", outcomeStyle);
        Assert.DoesNotContain("Value=\"90\"", outcomeStyle);
    }

    [Fact]
    public void BattleViewHistoryAndActionDeckUseApprovedStructure()
    {
        var xaml = File.ReadAllText(Path.Combine(Root, "src", "Kageyomi.App", "Views", "BattleView.axaml"));
        var shadowInk = File.ReadAllText(Path.Combine(Root, "src", "Kageyomi.App", "Views", "ShadowInk.axaml"));
        var historyLine = File.ReadAllText(Path.Combine(Root, "src", "Kageyomi.App", "Views", "Ui", "BattleHistoryLine.cs"));
        var historyModel = File.ReadAllText(Path.Combine(Root, "src", "Kageyomi.App", "Models", "BattleHistory.cs"));
        var xamlName = XNamespace.Get("http://schemas.microsoft.com/winfx/2006/xaml") + "Name";

        Assert.DoesNotContain("combat-event-caption", xaml);
        Assert.DoesNotContain("CurrentEventText", xaml);
        Assert.DoesNotContain("washi_sheet_confirm.png", xaml);
        Assert.DoesNotContain("battle-history-title", xaml);
        Assert.DoesNotContain("battle-history-divider", xaml);
        Assert.DoesNotContain("DecisionReasonText", xaml);
        Assert.DoesNotContain("DeckPromptText", xaml);

        var doc = XDocument.Parse(xaml);
        var historyPanel = doc.Descendants().Single(element => element.Attribute(xamlName)?.Value == "BattleHistoryPanel");
        Assert.Null(historyPanel.Attribute("IsVisible"));
        Assert.Equal("DecisionTopRow", historyPanel.Parent?.Attribute(xamlName)?.Value);
        var actionLayout = historyPanel.Ancestors().Single(element => element.Attribute(xamlName)?.Value == "ActionLayout");
        Assert.Equal("{Binding CanEdit}", actionLayout.Attribute("IsVisible")?.Value);
        var historyContent = doc.Descendants().Single(element => element.Attribute(xamlName)?.Value == "BattleHistoryContent");
        Assert.Null(historyContent.Attribute("IsVisible"));
        Assert.Equal("Grid", historyContent.Name.LocalName);
        var historyRows = historyContent.Elements()
            .Single(element => element.Name.LocalName == "Grid.RowDefinitions")
            .Elements()
            .Select(element => element.Attribute("Height")?.Value)
            .ToArray();
        Assert.Equal(new[] { "28", "2", "*" }, historyRows);
        Assert.Contains("x:Name=\"BattleHistoryEmptyText\"", xaml);
        Assert.Contains("Text=\"Пока нет событий\"", xaml);
        Assert.Contains("IsVisible=\"{Binding !HasBattleHistory}\"", xaml);
        Assert.Contains("x:Name=\"BattleHistoryEntries\"", xaml);
        Assert.Equal("Center", doc.Descendants().Single(element =>
            element.Attribute(xamlName)?.Value == "BattleHistoryEntries").Attribute("VerticalAlignment")?.Value);

        var historyStyle = doc.Descendants().Single(element =>
            element.Name.LocalName == "Style" && element.Attribute("Selector")?.Value == "Border.battle-history");
        Assert.Contains(historyStyle.Elements(), element =>
            element.Attribute("Property")?.Value == "Background" && element.Attribute("Value")?.Value == "Transparent");
        var surfaceStyle = doc.Descendants().Single(element =>
            element.Name.LocalName == "Style" && element.Attribute("Selector")?.Value == "Border.battle-history-surface");
        Assert.Contains(surfaceStyle.Descendants(), element =>
            element.Name.LocalName == "ImageBrush" &&
            element.Attribute("Source")?.Value == "/Assets/Deck/normal.png" &&
            element.Attribute("Stretch")?.Value == "UniformToFill");
        Assert.Contains("Border.battle-history.compact-history.stacked", xaml);
        Assert.Contains("Classes.Set(\"stacked\", deckLayout.StackContexts)", File.ReadAllText(Path.Combine(Root, "src", "Kageyomi.App", "Views", "BattleView.axaml.cs")));

        // Карточка решения, параметры, DI и зеркалирование компаса по фактическому развороту.
        Assert.Contains("Text=\"{Binding DecisionCardTitle}\"", xaml);
        Assert.Contains("Text=\"{Binding DecisionCardExplanation}\"", xaml);
        Assert.Contains("Text=\"{Binding DecisionCardCost}\"", xaml);
        Assert.Contains("x:Name=\"DirectionAxis\"", xaml);
        Assert.Contains("MarkerKey", xaml);
        Assert.Contains("DistanceIcons", xaml);
        Assert.Contains("Classes.reverse=\"{Binding PointsLeft}\"", xaml);
        Assert.Contains("IsMirrored=\"{Binding IsFacingLeft}\"", xaml);
        Assert.DoesNotContain("IsMirrored=\"{Binding IsSecondPlayer}\"", xaml);

        // Строка хроники: однострочная и компактная варианты, без технических терминов в тексте.
        Assert.Contains("DefaultEntryLimit = 3", historyModel);
        Assert.Contains("\\u00b7", historyModel);
        Assert.Contains("\\u2212", historyModel);
        Assert.DoesNotContain("HP", historyModel);
        Assert.Contains("ColumnDefinitions = new ColumnDefinitions(\"*,34\")", historyLine);
        Assert.Contains("RowDefinitions = new RowDefinitions(\"18,2\")", historyLine);
        Assert.Contains("new BattleHistoryLine(compactHistory)", File.ReadAllText(Path.Combine(Root, "src", "Kageyomi.App", "Views", "BattleView.axaml.cs")));
        Assert.Contains("TextWrapping = TextWrapping.NoWrap", historyLine);
        Assert.Contains("TextWrapping = TextWrapping.Wrap", historyLine);
        Assert.Contains("TextTrimming = TextTrimming.CharacterEllipsis", historyLine);
        Assert.Contains("ToolTip.SetTip(_actor", historyLine);
        Assert.DoesNotContain("SeparatorBrush", historyLine);
        Assert.Contains("<Style Selector=\"Panel.caption-brush.caption-reaction\">", shadowInk);
        Assert.Contains("<Style Selector=\"Panel.caption-brush.caption-recovery\">", shadowInk);
    }
    [Fact]
    public void BattleDeckHistoryIsCenteredWithChoicesAndKeepsActionTrayPosition()
    {
        foreach (var width in new[] { 1260.0, 1280.0, 1366.0, 1440.0, 1536.0, 1600.0, 1920.0 })
        {
            var layout = BattleDeckLayout.Compute(width, hasHistory: true);

            Assert.True(layout.ShowHistory, $"Width {width}: battle history is hidden.");
            Assert.InRange(layout.HistoryWidth, BattleDeckLayout.HistoryMinWidth, BattleDeckLayout.HistoryMaxWidth);
            Assert.Equal(
                layout.ChoicesWidth + BattleDeckLayout.HistoryGap + layout.HistoryWidth,
                layout.TopRowWidth,
                3);
            Assert.Equal(layout.TopRowWidth, layout.ActionLayoutWidth, 3);
            Assert.Equal(width / 2.0, layout.TopRowLeft + layout.TopRowWidth / 2.0, 3);
            Assert.Equal(layout.TopRowLeft, layout.HistoryLeft, 3);
            Assert.Equal(
                layout.HistoryLeft + layout.HistoryWidth + layout.HistoryGap,
                layout.ChoicesLeft,
                3);
            Assert.True(
                layout.ChoicesLeft + layout.ChoicesWidth <= width - 12 + 0.001,
                $"Width {width}: top row exceeds deck inset.");
            Assert.Equal((width - layout.ActionWidth) / 2.0, layout.ActionTrayLeft, 3);
            Assert.Equal(BattleDeckLayout.MaxActionWidth, layout.ActionWidth, 3);
            Assert.False(layout.HistoryCompact);
            Assert.False(layout.StackContexts);
            Assert.Equal(128, layout.TopRowHeight, 3);
        }

        var at1280 = BattleDeckLayout.Compute(1280, hasHistory: true);
        Assert.True(at1280.ShowHistory);
        Assert.Equal(260, at1280.HistoryWidth, 3);
        Assert.Equal(12, at1280.HistoryLeft, 3);
        Assert.Equal(288, at1280.ChoicesLeft, 3);
        Assert.Equal(44, at1280.ActionTrayLeft, 3);

        var at1366 = BattleDeckLayout.Compute(1366, hasHistory: true);
        Assert.Equal(292, at1366.HistoryWidth, 3);
        Assert.Equal(292, BattleDeckLayout.HistoryMaxWidth);

        foreach (var width in new[] { 1440.0, 1536.0, 1920.0 })
            Assert.Equal(BattleDeckLayout.HistoryMaxWidth, BattleDeckLayout.Compute(width, hasHistory: true).HistoryWidth);

        var withoutHistory = BattleDeckLayout.Compute(1280, hasHistory: false);
        Assert.False(withoutHistory.ShowHistory);
        Assert.Equal(260, withoutHistory.HistoryWidth, 3);
        Assert.Equal(1256, withoutHistory.TopRowWidth, 3);
        Assert.Equal(288, withoutHistory.ChoicesLeft, 3);
        Assert.Equal(1256, withoutHistory.ActionLayoutWidth, 3);
        Assert.Equal(44, withoutHistory.ActionTrayLeft, 3);

        // Пространство под хронику резервируется и без событий: появление записи не сдвигает ряд.
        for (int width = 800; width <= 1920; width++)
        {
            var empty = BattleDeckLayout.Compute(width, hasHistory: false);
            var filled = BattleDeckLayout.Compute(width, hasHistory: true);

            Assert.False(empty.ShowHistory);
            Assert.True(filled.ShowHistory, $"Width {width}: history must be available when events exist.");
            Assert.Equal(empty.HistoryWidth, filled.HistoryWidth, 3);
            Assert.Equal(empty.HistoryGap, filled.HistoryGap, 3);
            Assert.Equal(empty.TopRowWidth, filled.TopRowWidth, 3);
            Assert.Equal(empty.ActionLayoutWidth, filled.ActionLayoutWidth, 3);
            Assert.Equal(empty.HistoryLeft, filled.HistoryLeft, 3);
            Assert.Equal(empty.ChoicesLeft, filled.ChoicesLeft, 3);
            Assert.Equal(empty.ActionTrayLeft, filled.ActionTrayLeft, 3);
            Assert.Equal(empty.TopRowHeight, filled.TopRowHeight, 3);
            Assert.Equal(empty.HistoryCompact, filled.HistoryCompact);
            Assert.Equal(empty.StackContexts, filled.StackContexts);

            Assert.True(filled.HistoryWidth >= BattleDeckLayout.HistoryCompactMinWidth,
                $"Width {width}: history is too narrow for the compact variant.");
            Assert.True(filled.ChoicesWidth >= 640 - 0.001,
                $"Width {width}: choices row is too narrow for the card and controls.");
            Assert.Equal(
                filled.ChoicesWidth + filled.HistoryGap + filled.HistoryWidth,
                filled.TopRowWidth,
                3);
            Assert.Equal(filled.TopRowWidth, filled.ActionLayoutWidth, 3);
            Assert.True(filled.TopRowWidth <= width - BattleDeckLayout.ActionHorizontalInset + 0.001,
                $"Width {width}: top row exceeds available width.");
            Assert.Equal(width / 2.0, filled.TopRowLeft + filled.TopRowWidth / 2.0, 3);
            Assert.Equal(filled.TopRowLeft, filled.HistoryLeft, 3);
            Assert.Equal(
                filled.HistoryLeft + filled.HistoryWidth + filled.HistoryGap,
                filled.ChoicesLeft,
                3);
            Assert.Equal((width - filled.ActionWidth) / 2.0, filled.ActionTrayLeft, 3);
            Assert.Equal(filled.HistoryWidth < BattleDeckLayout.HistoryMinWidth, filled.HistoryCompact);
            Assert.Equal(width < BattleDeckLayout.StackContextsBelowWidth, filled.StackContexts);
            Assert.Equal(width < BattleDeckLayout.StackContextsBelowWidth ? 156 : 128, filled.TopRowHeight, 3);
        }

        var compact = BattleDeckLayout.Compute(1024, hasHistory: true);
        Assert.True(compact.ShowHistory);
        Assert.True(compact.HistoryCompact);
        Assert.False(compact.StackContexts);
        Assert.Equal(164, compact.HistoryWidth, 3);
        Assert.Equal(820, compact.ChoicesWidth, 3);
        Assert.Equal(1000, compact.TopRowWidth, 3);
        Assert.Equal(192, compact.ChoicesLeft, 3);
        Assert.Equal(1000, compact.ActionLayoutWidth, 3);
        Assert.Equal(12, compact.ActionTrayLeft, 3);
        Assert.Equal(128, compact.TopRowHeight, 3);

        var narrow = BattleDeckLayout.Compute(800, hasHistory: true);
        Assert.True(narrow.ShowHistory);
        Assert.True(narrow.HistoryCompact);
        Assert.True(narrow.StackContexts);
        Assert.Equal(128, narrow.HistoryWidth, 3);
        Assert.Equal(BattleDeckLayout.HistoryCompactGap, narrow.HistoryGap, 3);
        Assert.Equal(640, narrow.ChoicesWidth, 3);
        Assert.Equal(776, narrow.TopRowWidth, 3);
        Assert.Equal(12, narrow.HistoryLeft, 3);
        Assert.Equal(148, narrow.ChoicesLeft, 3);
        Assert.Equal(156, narrow.TopRowHeight, 3);

        var stackedSide = BattleDeckLayout.Compute(BattleDeckLayout.StackContextsBelowWidth - 1, hasHistory: true);
        Assert.True(stackedSide.StackContexts);
        Assert.Equal(BattleDeckLayout.HistoryCompactGap, stackedSide.HistoryGap, 3);
        var sideBySide = BattleDeckLayout.Compute(BattleDeckLayout.StackContextsBelowWidth, hasHistory: true);
        Assert.False(sideBySide.StackContexts);
        Assert.Equal(BattleDeckLayout.HistoryGap, sideBySide.HistoryGap, 3);
        Assert.Equal(128, sideBySide.TopRowHeight, 3);
        Assert.Equal(BattleDeckLayout.HistoryCompactMinWidth, sideBySide.HistoryWidth, 3);

        var compactBoundary = BattleDeckLayout.Compute(1259, hasHistory: true);
        Assert.True(compactBoundary.ShowHistory);
        Assert.True(compactBoundary.HistoryCompact);
        Assert.Equal(239, compactBoundary.HistoryWidth, 3);
        var standardBoundary = BattleDeckLayout.Compute(1260, hasHistory: true);
        Assert.True(standardBoundary.ShowHistory);
        Assert.False(standardBoundary.HistoryCompact);
        Assert.Equal(BattleDeckLayout.HistoryMinWidth, standardBoundary.HistoryWidth, 3);
    }

    [Fact]
    public void BattleContextUxKeepsHistoryVisibleAndUsesUnifiedCancelCheck()
    {
        var xaml = File.ReadAllText(Path.Combine(Root, "src", "Kageyomi.App", "Views", "BattleView.axaml"));
        var shadowInk = File.ReadAllText(Path.Combine(Root, "src", "Kageyomi.App", "Views", "ShadowInk.axaml"));
        var resources = File.ReadAllText(Path.Combine(Root, "src", "Kageyomi.App", "Views", "BattleResources.axaml"));
        var xamlName = XNamespace.Get("http://schemas.microsoft.com/winfx/2006/xaml") + "Name";
        var doc = XDocument.Parse(xaml);

        // Хроника всегда видима: меняется только содержимое и компактный/узкий режим.
        var historyPanel = doc.Descendants().Single(element => element.Attribute(xamlName)?.Value == "BattleHistoryPanel");
        Assert.Null(historyPanel.Attribute("IsVisible"));
        var historyContent = historyPanel.Elements().Single();
        Assert.Equal("BattleHistoryContent", historyContent.Attribute(xamlName)?.Value);
        Assert.Null(historyContent.Attribute("IsVisible"));
        var historyRows = historyContent.Elements()
            .Single(element => element.Name.LocalName == "Grid.RowDefinitions")
            .Elements()
            .Select(element => element.Attribute("Height")?.Value)
            .ToArray();
        Assert.Equal(new[] { "28", "2", "*" }, historyRows);
        Assert.Contains("x:Name=\"BattleHistoryEmptyText\"", xaml);
        Assert.Contains("Text=\"Пока нет событий\"", xaml);
        Assert.Contains("IsVisible=\"{Binding !HasBattleHistory}\"", xaml);
        Assert.DoesNotContain("IsVisible=\"{Binding HasBattleHistory}\"", xaml);

        // Группы контекстных действий: реакция (Всплеск, Оставить приём) и восстановление.
        var reactionGroup = doc.Descendants().Single(element => element.Attribute(xamlName)?.Value == "ReactionGroup");
        var reactionButtons = reactionGroup.Descendants().Where(element => element.Name.LocalName == "RadioButton").ToList();
        Assert.Equal(2, reactionButtons.Count);
        Assert.Contains(reactionButtons, button => button.Attribute("CommandParameter")?.Value == "{Binding Burst}");
        Assert.Contains(reactionButtons, button => button.Attribute("CommandParameter")?.Value == "{Binding Hold}");
        foreach (var binding in new[] { "Burst.IsAvailable", "Hold.IsAvailable" })
            Assert.Contains($"IsEnabled=\"{{Binding {binding}}}\"", xaml);
        var recoveryGroup = doc.Descendants().Single(element => element.Attribute(xamlName)?.Value == "RecoveryGroup");
        Assert.Equal(2, recoveryGroup.Descendants().Count(element => element.Name.LocalName == "RadioButton"));
        foreach (var binding in new[] { "Getup.IsAvailable", "TechRoll.IsAvailable" })
            Assert.Contains($"IsEnabled=\"{{Binding {binding}}}\"", xaml);
        Assert.Contains("Text=\"{Binding Hold.Name}\"", xaml);

        // Карточка решения и единый переключатель отметки отмены внизу карточки.
        Assert.Contains("Text=\"{Binding DecisionCardTitle}\"", xaml);
        Assert.Contains("Text=\"{Binding DecisionCardExplanation}\"", xaml);
        Assert.Contains("Text=\"{Binding DecisionCardCost}\"", xaml);
        Assert.Contains("ShowParameterResourceCost", xaml);
        Assert.DoesNotContain("DecisionReasonText", xaml);
        Assert.DoesNotContain("Текущий приём", xaml);
        var selectedCard = doc.Descendants().Single(element => element.Attribute(xamlName)?.Value == "SelectedCard");
        Assert.Equal("Auto,*,Auto", selectedCard.Attribute("RowDefinitions")?.Value);
        Assert.Equal(1, selectedCard.Descendants().Count(element => element.Name.LocalName == "ToggleButton"));
        var armCancelToggle = selectedCard.Descendants().Single(element => element.Attribute(xamlName)?.Value == "ArmCancelToggle");
        Assert.Equal("2", armCancelToggle.Attribute("Grid.Row")?.Value);
        Assert.Equal("{Binding CanArmCancel}", armCancelToggle.Attribute("IsVisible")?.Value);
        Assert.Equal("{Binding ArmCancel, Mode=TwoWay}", armCancelToggle.Attribute("IsChecked")?.Value);
        Assert.Equal("{Binding IsSecondPlayer}", armCancelToggle.Attribute("Classes.player-two")?.Value);
        Assert.Equal("Отмена приёма", armCancelToggle.Attribute("Content")?.Value);
        Assert.Equal("Отмена приёма", armCancelToggle.Attribute("AutomationProperties.Name")?.Value);
        Assert.Equal("{StaticResource BattleCancelCheck}", armCancelToggle.Attribute("Theme")?.Value);
        Assert.Equal("{Binding CancelMarkHelp}", armCancelToggle.Attribute("ToolTip.Tip")?.Value);
        Assert.DoesNotContain("HeaderArmCancelToggle", xaml);
        Assert.DoesNotContain("BodyArmCancelToggle", xaml);
        Assert.DoesNotContain("BattleSwitch", resources);
        Assert.DoesNotContain("BattleCancelFlag", resources);
        Assert.DoesNotContain("switch.png", resources);

        // Отбрасывание занимает отдельную колонку и включается только в окне выбора DI.
        Assert.Contains("Classes=\"di-section\" Classes.available=\"{Binding IsDiAvailable}\"", xaml);
        Assert.Contains("IsEnabled=\"{Binding IsDiAvailable}\"", xaml);
        Assert.Contains("AutomationProperties.Name=\"Влияние на отбрасывание\"", xaml);
        Assert.Contains("views|BattleSpatialPicker:disabled", shadowInk);
        Assert.Contains("Grid.di-section.available TextBlock.di-title", shadowInk);
        Assert.Contains("<Style Selector=\"StackPanel.context-groups.stacked\">", shadowInk);

        // Удалённые после UX-итераций стили не возвращаются.
        Assert.DoesNotContain("caption-action", shadowInk);
        Assert.DoesNotContain("deck-choose", shadowInk);
        Assert.DoesNotContain("deck-choose", xaml);
    }
    [Fact]
    public void BattleCancelIndicatorAlignsVisibleChargeSquaresAcrossHudAssets()
    {
        var resourcesPath = Path.Combine(Root, "src", "Kageyomi.App", "Views", "BattleResources.axaml");
        var resources = File.ReadAllText(resourcesPath);
        var themeStart = resources.IndexOf("<ControlTheme x:Key=\"BattleCancelCheck\"", StringComparison.Ordinal);
        Assert.True(themeStart >= 0);
        var theme = resources[themeStart..resources.IndexOf("</ControlTheme>", themeStart, StringComparison.Ordinal)];

        // Состояния не меняют геометрию: нет масштабирования, сдвигов контейнера или pressed-подложки.
        Assert.DoesNotContain("<Style Selector=\"^:pressed\">", theme);
        Assert.DoesNotContain("ScaleTransform", theme);
        Assert.DoesNotContain("<Setter Property=\"RenderTransform\"", theme);
        Assert.DoesNotContain("<Setter Property=\"Margin\"", theme);

        var themeDoc = XDocument.Parse(resources);
        var themeElement = themeDoc.Descendants().Single(element =>
            element.Name.LocalName == "ControlTheme" &&
            element.Attribute(XNamespace.Get("http://schemas.microsoft.com/winfx/2006/xaml") + "Key")?.Value == "BattleCancelCheck");
        foreach (var stateStyle in themeElement.Descendants().Where(element => element.Name.LocalName == "Style"))
        {
            var properties = stateStyle.Elements()
                .Where(element => element.Name.LocalName == "Setter")
                .Select(element => element.Attribute("Property")?.Value)
                .ToArray();
            Assert.All(properties, property =>
                Assert.True(property is "Foreground" or "Opacity",
                    $"Состояние {stateStyle.Attribute("Selector")?.Value} не должно менять геометрию: {property}"));
        }
        var transforms = themeElement.Descendants()
            .Where(element => element.Name.LocalName == "Image" && element.Attribute("Name")?.Value is not null)
            .ToDictionary(
                image => image.Attribute("Name")!.Value,
                image => double.TryParse(
                    image.Descendants().FirstOrDefault(element => element.Name.LocalName == "TranslateTransform")
                        ?.Attribute("X")?.Value,
                    System.Globalization.NumberStyles.Float,
                    System.Globalization.CultureInfo.InvariantCulture,
                    out double x) ? x : 0);
        Assert.Equal(new[] { "CancelBlue", "CancelEmpty", "CancelRed" }, transforms.Keys.OrderBy(key => key).ToArray());

        var centers = new List<double>();
        foreach (var (state, asset) in new[]
                 {
                     ("CancelEmpty", "cancel_ink_empty"),
                     ("CancelBlue", "cancel_ink_blue"),
                     ("CancelRed", "cancel_ink_red")
                 })
        {
            using var bitmap = SKBitmap.Decode(Path.Combine(Root, "src", "Kageyomi.App", "Assets", "ShadowInk", "Hud", "Washi", asset + ".png"));
            Assert.NotNull(bitmap);
            int minX = bitmap.Width, maxX = -1;
            for (int y = 0; y < bitmap.Height; y++)
            {
                for (int x = 0; x < bitmap.Width; x++)
                {
                    if (bitmap.GetPixel(x, y).Alpha < 16) continue;
                    minX = Math.Min(minX, x);
                    maxX = Math.Max(maxX, x);
                }
            }
            Assert.True(maxX >= minX, $"{asset}: прозрачный ассет");
            double scale = 16.0 / bitmap.Width;
            double visibleCenter = ((minX + maxX + 1) / 2.0) * scale + transforms[state];
            centers.Add(visibleCenter);
            Assert.Equal(12.0, (maxX - minX + 1) * scale, 2);
        }

        Assert.All(centers, center => Assert.Equal(centers[0], center, 2));
    }

    [Fact]
    public void BattleHistoryFittingCountsOnlyCompletelyVisibleEntries()
    {
        Assert.Equal(2, BattleHistoryFitting.CountFitting([20, 18, 25], 50));
        Assert.Equal(1, BattleHistoryFitting.CountFitting([20, 18, 25], 37.9));
        Assert.Equal(2, BattleHistoryFitting.CountFitting([20, 18, 25], 38));
        Assert.Equal(0, BattleHistoryFitting.CountFitting([60, 10], 50));
        Assert.Equal(3, BattleHistoryFitting.CountFitting([20, 18, 25], 63));
        Assert.Equal(0, BattleHistoryFitting.CountFitting([20], 0));

        // Равномерные промежутки сверху, между записями и снизу занимают всю доступную высоту.
        Assert.Equal(0.0, BattleHistoryFitting.ComputeEvenSpacing([20, 20], 2, 40), 6);
        Assert.Equal(10.0, BattleHistoryFitting.ComputeEvenSpacing([20, 20], 2, 70), 6);
        Assert.Equal(11.0, BattleHistoryFitting.ComputeEvenSpacing([20], 1, 42), 6);
        Assert.Equal(11.0, BattleHistoryFitting.ComputeEvenSpacing([20, 25], 1, 42), 6);
        Assert.Equal(0.0, BattleHistoryFitting.ComputeEvenSpacing([], 0, 42), 6);
        Assert.Equal(0.0, BattleHistoryFitting.ComputeEvenSpacing([20], 1, 0), 6);
    }

    [Fact]
    public void BattleActionFocusRingIsKeyboardOnlyAndConfirmHasNoTooltip()
    {
        var resources = File.ReadAllText(Path.Combine(Root, "src", "Kageyomi.App", "Views", "BattleResources.axaml"));
        var xaml = File.ReadAllText(Path.Combine(Root, "src", "Kageyomi.App", "Views", "BattleView.axaml"));

        Assert.Contains("<Setter Property=\"FocusAdorner\" Value=\"{x:Null}\" />", resources);
        Assert.Contains("<Style Selector=\"^:focus-visible\">", resources);
        Assert.Contains("<Setter Property=\"BorderBrush\" Value=\"#FFF6DF\" />", resources);

        var doc = XDocument.Parse(xaml);
        var confirm = doc.Descendants().Single(element =>
            element.Attribute(XNamespace.Get("http://schemas.microsoft.com/winfx/2006/xaml") + "Name")?.Value ==
            "ConfirmDecision");
        Assert.Null(confirm.Attribute("ToolTip.Tip"));
        Assert.Null(confirm.Attribute("ToolTip.ShowOnDisabled"));
        Assert.Equal("{Binding ConfirmationHelp}", confirm.Attribute("AutomationProperties.HelpText")?.Value);

        Assert.Equal(NavigationMethod.Pointer, BattleView.TransitionFocusNavigation(pointerInitiated: true));
        Assert.Equal(NavigationMethod.Tab, BattleView.TransitionFocusNavigation(pointerInitiated: false));
    }

    [Fact]
    public void JumpLayoutMirrorsWithFacingInsteadOfPlayerSlot()
    {
        foreach (var option in BattleParameters.Jump)
        {
            var direction = BattleParameters.GetJumpDirection(option);
            foreach (var mirrored in new[] { false, true })
            {
                double offset = BattleSpatialPicker.GetJumpNodeOffsetX(option, mirrored);
                if (direction == MoveDirection.Neutral)
                {
                    Assert.Equal(0, offset);
                    continue;
                }

                int screenSign = direction == MoveDirection.Forward
                    ? (mirrored ? -1 : 1)
                    : (mirrored ? 1 : -1);
                Assert.Equal(screenSign, Math.Sign(offset));
            }
        }
    }

    [Fact]
    public void FighterHudKeepsCompactThreeRowLayoutWithoutStandaloneStatusLine()
    {
        var hud = File.ReadAllText(Path.Combine(Root, "src", "Kageyomi.App", "Views", "FighterHud.axaml"));
        Assert.Contains("RowDefinitions=\"Auto,Auto,Auto\"", hud);
        Assert.DoesNotContain("fighter-status", hud);
    }

    [Fact]
    public void FighterHudRootExposesStatusTooltipToPointerAndAccessibility()
    {
        var hud = XDocument.Parse(File.ReadAllText(Path.Combine(Root, "src", "Kageyomi.App", "Views", "FighterHud.axaml")));
        var root = hud.Root!.Elements().Single(element =>
            element.Name.LocalName == "Grid" &&
            element.Attribute("RowDefinitions")?.Value == "Auto,Auto,Auto");

        Assert.Equal("{Binding StatusTooltip}", root.Attribute("ToolTip.Tip")?.Value);
        Assert.Equal("{Binding StatusTooltip}", root.Attribute("AutomationProperties.HelpText")?.Value);
    }

    [Fact]
    public void TrainingIsAbsentFromUserMenuButHudNamesRemainAdaptive()
    {
        var menu = File.ReadAllText(Path.Combine(Root, "src", "Kageyomi.App", "Views", "MainMenu", "MainMenuView.axaml"));
        Assert.DoesNotContain("TrainingButton", menu);
        Assert.DoesNotContain("Тренировка", menu);

        var hud = File.ReadAllText(Path.Combine(Root, "src", "Kageyomi.App", "Views", "FighterHud.axaml"));
        Assert.Contains("HasLongName", hud);
        Assert.Contains("fighter-name.long-name", hud);

        var battleView = File.ReadAllText(Path.Combine(Root, "src", "Kageyomi.App", "Views", "BattleView.axaml"));
        Assert.Contains("ActiveRibbonText", battleView);
        Assert.Contains("HasLongActivePlayerName", battleView);
        Assert.Contains("active-ribbon-text.long-name", battleView);

        var battle = File.ReadAllText(Path.Combine(Root, "src", "Kageyomi.App", "ViewModels", "BattleViewModel.cs"));
        Assert.Contains("BattleHudState.FromSnapshot(_snapshot, _playerOneName, _playerTwoName)", battle);
    }

    private static string FindRepoRoot()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null)
        {
            if (File.Exists(Path.Combine(directory.FullName, "KAGEYOMI.slnx")))
                return directory.FullName;
            directory = directory.Parent;
        }

        throw new InvalidOperationException("Не найден корень репозитория KAGEYOMI.");
    }
}
