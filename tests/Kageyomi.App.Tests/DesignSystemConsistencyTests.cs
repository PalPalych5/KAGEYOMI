using System;
using System.IO;
using System.Linq;
using System.Xml.Linq;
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
    public void LanSetupKeepsPaperCompositionWhileGuideUsesApprovedFullBleedLayout()
    {
        // LAN остаётся на бумажной системе второго прохода.
        var lan = File.ReadAllText(Path.Combine(Screens, "LanSetupView.axaml"));
        Assert.Contains("Margin=\"54,40,54,32\"", lan);
        Assert.Contains("typo-eyebrow", lan);
        Assert.Contains("typo-page-title", lan);
        Assert.Contains("typo-action", lan);
        Assert.Contains("washi-underline-btn", lan);
        Assert.Contains("washi-btn highlighted", lan);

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
    public void LanInputsUseSharedLoraWashiInput()
    {
        foreach (var file in new[] { "LanSetupView.axaml" })
        {
            var document = XDocument.Parse(File.ReadAllText(Path.Combine(Screens, file)));
            var textBoxes = document.Descendants()
                .Where(element => element.Name.LocalName == "TextBox")
                .ToList();
            Assert.NotEmpty(textBoxes);

            foreach (var box in textBoxes)
            {
                var classes = (string?)box.Attribute("Classes") ?? string.Empty;
                Assert.Contains("washi-input", classes.Split(' ', StringSplitOptions.RemoveEmptyEntries));
                var fontFamily = (string?)box.Attribute("FontFamily") ?? string.Empty;
                Assert.DoesNotContain("DisplayFont", fontFamily, StringComparison.Ordinal);
                var fontSize = (string?)box.Attribute("FontSize");
                if (fontSize is not null)
                    Assert.True(double.Parse(fontSize, System.Globalization.CultureInfo.InvariantCulture) <= 23);
            }
        }

        var ui = File.ReadAllText(Path.Combine(Root, "src", "Kageyomi.App", "Views", "Ui", "WashiUiStyles.axaml"));
        var inputStart = ui.IndexOf("TextBox.washi-input\"", StringComparison.Ordinal);
        Assert.True(inputStart >= 0);
        var inputEnd = ui.IndexOf("</Style>", inputStart, StringComparison.Ordinal);
        var inputStyle = ui[inputStart..inputEnd];
        Assert.Contains("{DynamicResource UiFont}", inputStyle);
        Assert.Contains("Value=\"23\"", inputStyle);
        Assert.DoesNotContain("DisplayFont", inputStyle);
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
