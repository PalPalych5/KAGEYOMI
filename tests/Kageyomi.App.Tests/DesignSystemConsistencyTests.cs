using System;
using System.IO;
using System.Linq;
using System.Xml.Linq;
using Avalonia.Input;
using Kageyomi.App.Models;
using Kageyomi.App.ViewModels;
using Kageyomi.App.Views;
using Kageyomi.Core;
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
    public void BattleViewUsesBrushChevronsAndDeckAlignedBattleHistoryWithoutArenaCaption()
    {
        var xaml = File.ReadAllText(Path.Combine(Root, "src", "Kageyomi.App", "Views", "BattleView.axaml"));
        var code = File.ReadAllText(Path.Combine(Root, "src", "Kageyomi.App", "Views", "BattleView.axaml.cs"));
        var resources = File.ReadAllText(Path.Combine(Root, "src", "Kageyomi.App", "Views", "BattleResources.axaml"));
        var shadowInk = File.ReadAllText(Path.Combine(Root, "src", "Kageyomi.App", "Views", "ShadowInk.axaml"));
        var historyLine = File.ReadAllText(Path.Combine(Root, "src", "Kageyomi.App", "Views", "Ui", "BattleHistoryLine.cs"));
        var historyModel = File.ReadAllText(Path.Combine(Root, "src", "Kageyomi.App", "Models", "BattleHistory.cs"));
        var xamlName = XNamespace.Get("http://schemas.microsoft.com/winfx/2006/xaml") + "Name";

        Assert.DoesNotContain("combat-event-caption", xaml);
        Assert.DoesNotContain("CurrentEventText", xaml);
        Assert.DoesNotContain("washi_sheet_confirm.png", xaml);
        Assert.DoesNotContain("battle-history-title", xaml);
        Assert.DoesNotContain("battle-history-divider", xaml);
        Assert.Contains("x:Name=\"BattleHistoryPanel\"", xaml);
        Assert.Contains("x:Name=\"BattleHistoryEntries\"", xaml);
        Assert.Contains("x:Name=\"DecisionTopRow\"", xaml);
        Assert.Contains("Classes=\"battle-history\"", xaml);
        Assert.Contains("Classes=\"battle-history-surface\"", xaml);
        Assert.Contains("Classes=\"category-title caption-brush battle-history-heading\"", xaml);
        Assert.Contains("Classes=\"category-paper\"", xaml);
        Assert.Contains("Classes=\"category-lettering caption-lettering\"", xaml);
        Assert.Contains("Text=\"Хроника боя\"", xaml);
        Assert.Contains("Source=\"/Assets/Deck/normal.png\"", xaml);
        Assert.Contains("IsVisible=\"{Binding HasDecisionReason}\"", xaml);
        Assert.Contains("x:Name=\"DirectionAxis\"", xaml);
        Assert.Contains("MarkerKey", xaml);
        Assert.Contains("DistanceIcons", xaml);
        Assert.Contains("Classes.reverse=\"{Binding PointsLeft}\"", xaml);
        Assert.Contains("IsMirrored=\"{Binding IsFacingLeft}\"", xaml);
        Assert.DoesNotContain("IsMirrored=\"{Binding IsSecondPlayer}\"", xaml);
        Assert.DoesNotContain("Text=\"{Binding Name}\" TextAlignment=\"Center\"", xaml);

        var doc = XDocument.Parse(xaml);
        var historyPanel = doc.Descendants().Single(element => element.Attribute(xamlName)?.Value == "BattleHistoryPanel");
        Assert.Equal("DecisionTopRow", historyPanel.Parent?.Attribute(xamlName)?.Value);
        var actionLayout = historyPanel.Ancestors().Single(element => element.Attribute(xamlName)?.Value == "ActionLayout");
        Assert.Equal("{Binding CanEdit}", actionLayout.Attribute("IsVisible")?.Value);
        var historyStyle = doc.Descendants().Single(element =>
            element.Name.LocalName == "Style" && element.Attribute("Selector")?.Value == "Border.battle-history");
        Assert.Contains(historyStyle.Elements(), element =>
            element.Name.LocalName == "Setter" &&
            element.Attribute("Property")?.Value == "Background" &&
            element.Attribute("Value")?.Value == "Transparent");
        Assert.Contains(historyStyle.Elements(), element =>
            element.Name.LocalName == "Setter" &&
            element.Attribute("Property")?.Value == "IsHitTestVisible" &&
            element.Attribute("Value")?.Value == "True");
        Assert.DoesNotContain(historyStyle.Descendants(), element => element.Name.LocalName == "ImageBrush");
        var surfaceStyle = doc.Descendants().Single(element =>
            element.Name.LocalName == "Style" && element.Attribute("Selector")?.Value == "Border.battle-history-surface");
        Assert.Contains(surfaceStyle.Descendants(), element =>
            element.Name.LocalName == "ImageBrush" &&
            element.Attribute("Source")?.Value == "/Assets/Deck/normal.png" &&
            element.Attribute("Stretch")?.Value == "UniformToFill");
        Assert.Contains(surfaceStyle.Elements(), element =>
            element.Name.LocalName == "Setter" &&
            element.Attribute("Property")?.Value == "Margin" &&
            element.Attribute("Value")?.Value == "0,30,0,12");
        Assert.Contains(surfaceStyle.Elements(), element =>
            element.Name.LocalName == "Setter" &&
            element.Attribute("Property")?.Value == "Padding" &&
            element.Attribute("Value")?.Value == "10,6,10,6");
        Assert.DoesNotContain(surfaceStyle.Descendants(), element =>
            element.Name.LocalName == "Setter" &&
            element.Attribute("Property")?.Value is "ClipToBounds" or "MaxHeight" or "TextTrimming");
        var historyHeading = doc.Descendants().Single(element =>
            ((string?)element.Attribute("Classes"))?.Contains("battle-history-heading", StringComparison.Ordinal) == true);
        Assert.Contains("category-title", historyHeading.Attribute("Classes")!.Value);
        Assert.Contains("caption-brush", historyHeading.Attribute("Classes")!.Value);
        var historyHeadingStyle = doc.Descendants().Single(element =>
            element.Name.LocalName == "Style" && element.Attribute("Selector")?.Value == "Panel.battle-history-heading");
        Assert.Contains(historyHeadingStyle.Elements(), element =>
            element.Name.LocalName == "Setter" &&
            element.Attribute("Property")?.Value == "Height" &&
            element.Attribute("Value")?.Value == "28");
        Assert.Contains(historyHeadingStyle.Elements(), element =>
            element.Name.LocalName == "Setter" &&
            element.Attribute("Property")?.Value == "Width" &&
            element.Attribute("Value")?.Value == "116");
        Assert.Contains(historyHeadingStyle.Elements(), element =>
            element.Name.LocalName == "Setter" &&
            element.Attribute("Property")?.Value == "VerticalAlignment" &&
            element.Attribute("Value")?.Value == "Top");
        Assert.True(
            xaml.IndexOf("<Style Selector=\"Panel.battle-history-heading\">", StringComparison.Ordinal) >
            xaml.IndexOf("<StyleInclude Source=\"ShadowInk.axaml\" />", StringComparison.Ordinal));

        // Записи остаются Lora, заголовок — Caveat; цвета игроков и урон — светлая палитра на тёмной карточке.
        Assert.Contains("FontFamily=\"{DynamicResource UiFont}\"", xaml);
        Assert.Contains("line.ApplyFontFamily(FontFamily)", code);
        Assert.Contains("avares://KAGEYOMI/Assets/Fonts/Lora#Lora", resources);
        Assert.Contains("<Style Selector=\"TextBlock.category-lettering\">", shadowInk);
        Assert.Contains("<Setter Property=\"FontFamily\" Value=\"{DynamicResource DisplayFont}\" />", shadowInk);
        Assert.Contains("new SolidColorBrush(Color.Parse(\"#539EC9\"))", historyLine);
        Assert.Contains("new SolidColorBrush(Color.Parse(\"#FF8875\"))", historyLine);
        Assert.Contains("new SolidColorBrush(Color.Parse(\"#D9A34E\"))", historyLine);
        Assert.Contains("_damage.FontWeight = FontWeight.SemiBold", historyLine);

        // Однострочные структурированные записи: до трёх событий, без переносов и обрезки по высоте.
        Assert.Contains("DefaultEntryLimit = 3", historyModel);
        Assert.Contains("ActorLabel =>", historyModel);
        Assert.Contains("ConsequenceLabel =>", historyModel);
        Assert.Contains("DamageText =>", historyModel);
        Assert.Contains("\\u00b7", historyModel);
        Assert.Contains("\\u2212", historyModel);
        Assert.DoesNotContain("HP", historyModel);
        Assert.Contains("ColumnDefinitions = new ColumnDefinitions(\"*,34\")", historyLine);
        Assert.Contains("RowDefinitions = new RowDefinitions(\"18,2\")", historyLine);
        Assert.Contains("class InlineGroup : Panel", historyLine);
        Assert.Contains("Height = 20", historyLine);
        Assert.Contains("FontSize = 13.5", historyLine);
        Assert.Contains("LineHeight = 18", historyLine);
        Assert.Contains("TextWrapping = TextWrapping.NoWrap", historyLine);
        Assert.Contains("TextTrimming = TextTrimming.CharacterEllipsis", historyLine);
        Assert.Contains("_damage.TextAlignment = TextAlignment.Right", historyLine);
        Assert.Contains("_actorColon = CreateCell()", historyLine);
        Assert.Contains("_actorColon.Text = \":\"", historyLine);
        Assert.Contains("_actor.Text = entry.ActorName", historyLine);
        Assert.Contains("_actorColon.Arrange(new Rect(actorWidth, 0, colonWidth, finalSize.Height))", historyLine);
        Assert.Contains("_consequence.Text = entry.ConsequenceLabel", historyLine);
        Assert.Contains("_damage.Text = entry.DamageText", historyLine);
        Assert.Contains("Focusable = false", historyLine);
        Assert.Contains("ToolTip.SetTip(_actor", historyLine);
        Assert.Contains("_actorNaturalWidth > actorWidth + 0.5", historyLine);
        Assert.Contains("ShowSeparator", historyLine);
        Assert.Contains("private readonly Image _separator", historyLine);
        Assert.Contains("/Assets/Deck/horizontal.png", historyLine);
        Assert.Contains("Height = 1.5", historyLine);
        Assert.Contains("UseLayoutRounding = false", historyLine);
        Assert.Contains("Opacity = 0.30", historyLine);
        Assert.Contains("Opacity = entry.IsLatest ? 1.0 : 0.86", historyLine);
        Assert.DoesNotContain("SeparatorBrush", historyLine);
        Assert.DoesNotContain("TextWrapping = TextWrapping.Wrap", historyLine);
        Assert.Contains("private void ClearHistoryEntries()", code);
        Assert.Contains("ClearHistoryEntries();", code);
        Assert.Contains("BattleHistoryViewport.Bounds.Height", code);
        Assert.Contains("x:Name=\"BattleHistoryViewport\"", xaml);
        var historyEntries = doc.Descendants().Single(element => element.Attribute(xamlName)?.Value == "BattleHistoryEntries");
        Assert.Equal("Center", historyEntries.Attribute("VerticalAlignment")?.Value);
        Assert.Equal("BattleHistoryViewport", historyEntries.Parent?.Attribute(xamlName)?.Value);

        Assert.Contains("BattleDeckLayout.Compute(width, _observedBattle?.HasBattleHistory == true)", code);
        Assert.Contains("BattleHistoryPanel.Width = historyWidth", code);
        Assert.Contains("BattleHistoryFitting.CountFitting", code);
        Assert.Contains("line.Measure(new Size(availableWidth, double.PositiveInfinity))", code);
        Assert.Contains("BattleHistoryEntries.Children.Add(lines[i])", code);
    }

    [Fact]
    public void BattleDeckHistoryIsCenteredWithChoicesAndKeepsActionTrayPosition()
    {
        foreach (var width in new[] { 1280.0, 1366.0, 1440.0, 1536.0, 1600.0, 1920.0 })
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
        Assert.Equal(0, withoutHistory.HistoryWidth);
        Assert.Equal(980, withoutHistory.TopRowWidth, 3);
        Assert.Equal(150, withoutHistory.ChoicesLeft, 3);
        Assert.Equal(1192, withoutHistory.ActionLayoutWidth, 3);
        Assert.Equal(44, withoutHistory.ActionTrayLeft, 3);

        var compact = BattleDeckLayout.Compute(1024, hasHistory: true);
        Assert.False(compact.ShowHistory);
        Assert.Equal(820, compact.TopRowWidth, 3);
        Assert.Equal(102, compact.ChoicesLeft, 3);
        Assert.Equal(1000, compact.ActionLayoutWidth, 3);
        Assert.Equal(12, compact.ActionTrayLeft, 3);

        Assert.False(BattleDeckLayout.Compute(1000, hasHistory: true).ShowHistory);
        Assert.False(BattleDeckLayout.Compute(1259, hasHistory: true).ShowHistory);
        Assert.True(BattleDeckLayout.Compute(1260, hasHistory: true).ShowHistory);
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
    }

    [Fact]
    public void BattleActionFocusRingIsKeyboardOnlyAndConfirmHasNoTooltip()
    {
        var resources = File.ReadAllText(Path.Combine(Root, "src", "Kageyomi.App", "Views", "BattleResources.axaml"));
        var xaml = File.ReadAllText(Path.Combine(Root, "src", "Kageyomi.App", "Views", "BattleView.axaml"));
        var code = File.ReadAllText(Path.Combine(Root, "src", "Kageyomi.App", "Views", "BattleView.axaml.cs"));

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
        Assert.DoesNotContain("ToolTip.ShowOnDisabled", xaml, StringComparison.Ordinal);

        Assert.Equal(NavigationMethod.Pointer, BattleView.TransitionFocusNavigation(pointerInitiated: true));
        Assert.Equal(NavigationMethod.Tab, BattleView.TransitionFocusNavigation(pointerInitiated: false));
        Assert.Contains("TransitionFocusNavigation(pointerInitiated)", code);
        Assert.Contains("args.NavigationMethod is NavigationMethod.Tab or NavigationMethod.Directional", code);
        Assert.Contains("_suppressActionTooltip = true;", code);
        Assert.Contains("OnBattlePointerPressed", code);
        Assert.Contains("ClearKeyboardFocusOnPointerClick", code);
        Assert.Contains("Focus(NavigationMethod.Pointer);", code);
        Assert.Contains("CloseTooltips();", code);
        Assert.Contains("nameof(BattleViewModel.InspectedAction)", code);
        Assert.Contains("nameof(BattleViewModel.IsHandoff)", code);
        Assert.Contains("nameof(BattleViewModel.IsConfirmed)", code);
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
        Assert.Contains("AutomationProperties.HelpText=\"{Binding StatusTooltip}\"", hud);
        Assert.DoesNotContain("fighter-status", hud);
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
