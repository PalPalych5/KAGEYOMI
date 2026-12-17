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
    public void PaperScreensShareContentMarginsEyebrowAndActionScale()
    {
        // LAN, руководство и результаты остаются на бумажной системе второго прохода.
        // Подготовка локального матча — утверждённый полноэкранный концепт на живописи.
        foreach (var file in new[] { "LanSetupView.axaml", "HowToPlayView.axaml", "ResultsView.axaml" })
        {
            var xaml = File.ReadAllText(Path.Combine(Screens, file));
            Assert.Contains("Margin=\"54,40,54,32\"", xaml);
            Assert.Contains("typo-eyebrow", xaml);
            Assert.Contains("typo-action", xaml);
            Assert.Contains("washi-underline-btn", xaml);
        }

        foreach (var file in new[] { "LanSetupView.axaml", "HowToPlayView.axaml" })
        {
            var xaml = File.ReadAllText(Path.Combine(Screens, file));
            Assert.Contains("typo-page-title", xaml);
        }

        foreach (var file in new[] { "LanSetupView.axaml", "ResultsView.axaml" })
        {
            var xaml = File.ReadAllText(Path.Combine(Screens, file));
            Assert.Contains("washi-btn highlighted", xaml);
        }

        // Руководство не имеет отдельного «главного» мазка: навигация единообразна.
        var guide = File.ReadAllText(Path.Combine(Screens, "HowToPlayView.axaml"));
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
    public void SetupBrushInputsUseReadableLoraInsteadOfCalligraphy()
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
            Assert.DoesNotContain("DisplayFont", (string?)box.Attribute("FontFamily") ?? string.Empty, StringComparison.Ordinal);
        }

        var xaml = File.ReadAllText(Path.Combine(Screens, "MatchSetupView.axaml"));
        var inputStart = xaml.IndexOf("TextBox.brush-field-input\"", StringComparison.Ordinal);
        Assert.True(inputStart >= 0);
        var inputEnd = xaml.IndexOf("</Style>", inputStart, StringComparison.Ordinal);
        var inputStyle = xaml[inputStart..inputEnd];
        Assert.Contains("{DynamicResource UiFont}", inputStyle);
        Assert.Contains("Value=\"32\"", inputStyle);
        Assert.DoesNotContain("DisplayFont", inputStyle);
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
        Assert.DoesNotContain("result-stats", xaml, StringComparison.Ordinal);
        Assert.DoesNotContain("result-winner-chip", xaml, StringComparison.Ordinal);
        Assert.DoesNotContain("screen-inset", xaml, StringComparison.Ordinal);
        Assert.DoesNotContain("result-inset", xaml, StringComparison.Ordinal);

        // Исход остаётся выразительным, но сдержанным: 64–68, без 80–90.
        var outcomeStart = xaml.IndexOf("TextBlock.result-outcome\"", StringComparison.Ordinal);
        Assert.True(outcomeStart >= 0);
        var outcomeEnd = xaml.IndexOf("</Style>", outcomeStart, StringComparison.Ordinal);
        var outcomeStyle = xaml[outcomeStart..outcomeEnd];
        Assert.Contains("Value=\"68\"", outcomeStyle);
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
