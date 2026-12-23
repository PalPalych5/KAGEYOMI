using System;
using System.IO;
using System.Linq;
using SkiaSharp;
using Xunit;
using Kageyomi.App.Localization;
using Kageyomi.App.Models;
using Kageyomi.App.ViewModels;
using Kageyomi.App.Views.Ui;

namespace Kageyomi.App.Tests;

public sealed class TypographyTests
{
    private const string RuUpper = "АБВГДЕЁЖЗИЙКЛМНОПРСТУФХЦЧШЩЪЫЬЭЮЯ";
    private const string RuLower = "абвгдеёжзийклмнопрстуфхцчшщъыьэюя";
    private const string Latin = "ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz";
    private const string Digits = "0123456789";
    private const string Punctuation = ".,!?;:()[]{}«»\"'–—…−-_/+%=@#&*\\/";

    private static string FindRepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "KAGEYOMI.slnx")))
            dir = dir.Parent;
        return dir?.FullName ?? throw new DirectoryNotFoundException("Repository root not found.");
    }

    [Fact]
    public void OfficialFontsAndLicensesExistAndOldFontsAndTextPngsAreRemoved()
    {
        var assets = Path.Combine(FindRepoRoot(), "src", "Kageyomi.App", "Assets");

        Assert.True(File.Exists(Path.Combine(assets, "Fonts", "Caveat", "Caveat.ttf")));
        Assert.True(File.Exists(Path.Combine(assets, "Fonts", "Caveat", "OFL.txt")));
        Assert.True(File.Exists(Path.Combine(assets, "Fonts", "Lora", "Lora-Regular.ttf")));
        Assert.True(File.Exists(Path.Combine(assets, "Fonts", "Lora", "Lora-Medium.ttf")));
        Assert.True(File.Exists(Path.Combine(assets, "Fonts", "Lora", "Lora-SemiBold.ttf")));
        Assert.True(File.Exists(Path.Combine(assets, "Fonts", "Lora", "Lora-Bold.ttf")));
        Assert.False(File.Exists(Path.Combine(assets, "Fonts", "Lora", "Lora.ttf")));
        Assert.True(File.Exists(Path.Combine(assets, "Fonts", "Lora", "OFL.txt")));
        Assert.True(File.Exists(Path.Combine(assets, "MainMenu", "Interface", "Logo", "kageyomi_logo.png")));
        Assert.False(File.Exists(Path.Combine(assets, "MainMenu", "Interface", "Logo", "yomi_lite_logo.png")));

        Assert.False(Directory.Exists(Path.Combine(assets, "Fonts", "ElMessiri")));
        Assert.False(Directory.Exists(Path.Combine(assets, "Fonts", "Exo2")));
        Assert.False(Directory.Exists(Path.Combine(assets, "Fonts", "Merienda")));
        Assert.False(Directory.Exists(Path.Combine(assets, "Fonts", "Pattaya")));
        Assert.False(Directory.Exists(Path.Combine(assets, "MainMenu", "Interface", "Labels")));
        Assert.False(Directory.Exists(Path.Combine(assets, "Ui", "Calligraphy")));

        string[] removed =
        [
            "ShadowInk/Hud/Washi/letter_p1.png",
            "ShadowInk/Hud/Washi/letter_p2.png",
            "ShadowInk/Hud/Washi/letter_active_p1.png",
            "ShadowInk/Hud/Washi/letter_active_p2.png",
            "Deck/attack.png",
            "Deck/choose.png",
            "Deck/confirm.png",
            "Deck/defense.png",
            "Deck/move.png",
            "Deck/super.png",
            "Deck/Ink/p1.png",
            "Deck/Ink/p2.png",
            "Deck/Ink/start.png"
        ];
        foreach (var rel in removed)
            Assert.False(File.Exists(Path.Combine(assets, rel)), $"Expected removed raster label: {rel}");
    }

    [Theory]
    [InlineData("Fonts/Caveat/Caveat.ttf")]
    [InlineData("Fonts/Lora/Lora-Regular.ttf")]
    [InlineData("Fonts/Lora/Lora-Medium.ttf")]
    [InlineData("Fonts/Lora/Lora-SemiBold.ttf")]
    [InlineData("Fonts/Lora/Lora-Bold.ttf")]
    public void FontsContainFullCyrillicLatinDigitsAndPunctuation(string relativePath)
    {
        var fullPath = Path.Combine(FindRepoRoot(), "src", "Kageyomi.App", "Assets", relativePath);
        using var typeface = SKTypeface.FromFile(fullPath);
        Assert.NotNull(typeface);

        var required = RuUpper + RuLower + Latin + Digits + Punctuation;
        foreach (var ch in required)
            Assert.True(typeface!.ContainsGlyph(ch), $"Font {relativePath} is missing glyph '{ch}' (U+{(int)ch:X4})");
    }

    [Fact]
    public void DisplayFontStylesIncludeOverhangPadding()
    {
        var root = FindRepoRoot();
        var typoXaml = File.ReadAllText(Path.Combine(root, "src", "Kageyomi.App", "Views", "Ui", "TypographyStyles.axaml"));
        Assert.Contains("Value=\"6,1,15,5\"", typoXaml);
        Assert.Contains("Value=\"10,2,14,5\"", typoXaml);
        Assert.Contains("Value=\"8,1,11,4\"", typoXaml);
        Assert.Contains("Value=\"4,1,9,4\"", typoXaml);
        Assert.DoesNotContain("LineHeight\" Value=\"64\"", typoXaml);

        var menuXaml = File.ReadAllText(Path.Combine(root, "src", "Kageyomi.App", "Views", "MainMenu", "MainMenuView.axaml"));
        Assert.Contains("Value=\"6,1,15,5\"", menuXaml);
        Assert.DoesNotContain("LineHeight\" Value=\"64\"", menuXaml);

        var battleXaml = File.ReadAllText(Path.Combine(root, "src", "Kageyomi.App", "Views", "BattleView.axaml"));
        Assert.Contains("Value=\"10,1,12,3\"", battleXaml);
        Assert.Contains("RowDefinitions=\"Auto,*,Auto\"", battleXaml);

        var shadowXaml = File.ReadAllText(Path.Combine(root, "src", "Kageyomi.App", "Views", "ShadowInk.axaml"));
        Assert.Contains("Value=\"6,1,6,4\"", shadowXaml);
        Assert.Contains("Value=\"6,1,10,4\"", shadowXaml);
    }

    [Theory]
    [InlineData(100, 100, "100/100")]
    [InlineData(99, 100, "99/100")]
    [InlineData(75, 100, "75/100")]
    [InlineData(10, 100, "10/100")]
    [InlineData(0, 100, "0/100")]
    public void HealthTextUsesCompactFormat(int hp, int maxHp, string expected)
    {
        var display = new FighterHudDisplay("Игрок 1", hp, maxHp, 0, 0, 0, 0);
        Assert.Equal(expected, display.HealthText);
    }

    [Fact]
    public void SpatialPickerRemovesRedundantNodeTooltipsAndKeepsAccessibility()
    {
        var code = File.ReadAllText(Path.Combine(FindRepoRoot(), "src", "Kageyomi.App", "Views", "BattleSpatialPicker.axaml.cs"));
        Assert.DoesNotContain("ToolTip.SetTip", code);
        Assert.DoesNotContain("ToolTip.SetIsOpen", code);
        Assert.Contains("AutomationProperties.SetName", code);
    }

    [Fact]
    public void CentralActionPanelOmitsRedundantParameterTextLabels()
    {
        var battleXaml = File.ReadAllText(Path.Combine(FindRepoRoot(), "src", "Kageyomi.App", "Views", "BattleView.axaml"));
        Assert.DoesNotContain("ParameterSummary", battleXaml);
        Assert.DoesNotContain("LeftDirection", battleXaml);
        Assert.DoesNotContain("RightDirection", battleXaml);
        Assert.Contains("x:Name=\"MovementAxis\"", battleXaml);
        Assert.Contains("AutomationProperties.Name=\"Влияние на отбрасывание\"", battleXaml);
    }

    [Fact]
    public void DeckActionWordTokensFitInsideTileWidthsWithoutMidWordBreaks()
    {
        var fontPath = Path.Combine(FindRepoRoot(), "src", "Kageyomi.App", "Assets", "Fonts", "Lora", "Lora-Medium.ttf");
        using var typeface = SKTypeface.FromFile(fontPath);
        Assert.NotNull(typeface);

        var options = BattleActionCatalog.CreateLocalGroups(prompt: null)
            .SelectMany(g => g.Options)
            .ToList();

        void CheckMode(string mode, Func<ActionOption, string> selector, float fontSize, float baseTileWidth, float superTileWidth, float expandedTileWidth)
        {
            using var font = new SKFont(typeface!, fontSize);
            foreach (var opt in options)
            {
                var tileWidth = opt.NeedsWideTile
                    ? superTileWidth
                    : (mode == "compact" && opt.ExpandCompactLabel ? expandedTileWidth : baseTileWidth);
                // Внутренняя ширина подписи: вычитаем BorderThickness (2 px) и Margin TextBlock (4 px, compact: 2 px).
                var horizontalMargin = mode == "compact" ? 2f : 4f;
                var maxTextWidth = tileWidth - 2f - horizontalMargin;
                var tokens = selector(opt).Split([' ', '\n'], StringSplitOptions.RemoveEmptyEntries);
                foreach (var token in tokens)
                {
                    var w = font.MeasureText(token);
                    Assert.True(w <= maxTextWidth,
                        $"[{mode}] Token '{token}' of '{opt.Key}' measures {w:F1}px > inner tile width {maxTextWidth:F1}px (fontSize={fontSize})");
                }
            }
        }

        // Полные названия должны оставаться во всплывающих подсказках, даже если плитка показывает сокращение.
        Assert.StartsWith("Ожидание", options.Single(o => o.Key == "wait").Tooltip);
        Assert.StartsWith("Уклонение", options.Single(o => o.Key == "dodge").Tooltip);

        // Реальные ширины плиток BattleView.UpdateLayoutForWidth:
        // wide (>=1360px -> actionWidth=1192): tile=66, super=98
        // medium (>=1216px -> actionWidth=1192): tile=67, super=87 (минимальная ширина medium с полными подписями)
        // narrow-medium (1080px -> actionWidth=1056): tile=58, super=78 (худший случай для 1080–1215px)
        // compact (800px -> actionWidth=776): tile=41, super=61, expanded=52 (на 1–2 px уже фактических)
        CheckMode("wide", o => o.DisplayName, fontSize: 11f, baseTileWidth: 66f, superTileWidth: 98f, expandedTileWidth: 66f);
        CheckMode("medium", o => o.MediumDisplayName, fontSize: 11f, baseTileWidth: 67f, superTileWidth: 87f, expandedTileWidth: 67f);
        CheckMode("narrow-medium", o => o.NarrowMediumDisplayName, fontSize: 11f, baseTileWidth: 58f, superTileWidth: 78f, expandedTileWidth: 58f);
        CheckMode("compact", o => o.ExpandCompactLabel ? o.DisplayName : o.CompactDisplayName,
            fontSize: 9.5f, baseTileWidth: 41f, superTileWidth: 61f, expandedTileWidth: 52f);
    }

    [Fact]
    public void BattleViewModelSupportsDynamicPlayerNamesAndFallbacks()
    {
        var vm = new BattleViewModel();
        Assert.Equal(BattleText.PlayerOne, vm.BlueFighter.Name);
        Assert.Equal(BattleText.PlayerTwo, vm.RedFighter.Name);

        vm.PlayerOneName = "Александр Македонский";
        vm.PlayerTwoName = "Samurai_07";
        Assert.Equal("Александр Македонский", vm.BlueFighter.Name);
        Assert.Equal("Samurai_07", vm.RedFighter.Name);
        Assert.Equal("Александр Македонский", vm.CurrentPlayer);

        vm.PlayerOneName = "   ";
        Assert.Equal(BattleText.PlayerOne, vm.BlueFighter.Name);
    }

    [Fact]
    public void WashiStrokeComputeWidthAdaptsProportionallyForShortAndLongLabels()
    {
        var shortWidth = WashiStroke.ComputeWidth(110.0, factor: 1.50, minHorizontalPadding: 96.0, maxHorizontalPadding: 212.0);
        var midWidth = WashiStroke.ComputeWidth(290.0, factor: 1.50, minHorizontalPadding: 96.0, maxHorizontalPadding: 212.0);
        var longWidth = WashiStroke.ComputeWidth(460.0, factor: 1.50, minHorizontalPadding: 96.0, maxHorizontalPadding: 212.0);

        Assert.Equal(206.0, shortWidth);
        Assert.Equal(435.0, midWidth);
        Assert.Equal(672.0, longWidth);
        Assert.True(longWidth > midWidth && midWidth > shortWidth);
    }

    [Fact]
    public void FighterHudDefinesSeparateNameAndHpColumnsWithTrimming()
    {
        var hudXaml = File.ReadAllText(Path.Combine(FindRepoRoot(), "src", "Kageyomi.App", "Views", "FighterHud.axaml"));
        Assert.Contains("ColumnDefinitions=\"*,Auto\"", hudXaml);
        Assert.Contains("Grid.Column=\"0\"", hudXaml);
        Assert.Contains("Grid.Column=\"1\"", hudXaml);
        Assert.Contains("FighterNameText", hudXaml);
        Assert.Contains("FighterHpText", hudXaml);
        Assert.Contains("Property=\"FontFeatures\" Value=\"tnum\"", hudXaml);
        Assert.DoesNotContain("letter_p1.png", hudXaml);
        Assert.DoesNotContain("letter_p2.png", hudXaml);

        var typoXaml = File.ReadAllText(Path.Combine(FindRepoRoot(), "src", "Kageyomi.App", "Views", "Ui", "TypographyStyles.axaml"));
        Assert.Contains("CharacterEllipsis", typoXaml);
        Assert.Contains("typo-player-name", typoXaml);
    }
}
