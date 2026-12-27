using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Kageyomi.App.Models;
using Kageyomi.App.ViewModels;
using Kageyomi.App.Views.Screens;
using Kageyomi.Core;
using SkiaSharp;
using Xunit;

namespace Kageyomi.App.Tests.Navigation;

/// <summary>
/// Ключевые контракты справки: наличие 6 разделов, точность чисел относительно DefaultActionCatalog
/// и переключение разделов в HowToPlayViewModel (без парсинга XAML и поиска подстрок).
/// </summary>
public sealed class HowToPlayTests
{
    private static readonly string[] ExpectedSections =
    [
        "Основы",
        "Движение",
        "Атака и защита",
        "Ресурсы и механики",
        "Прогноз и повтор",
        "Управление",
    ];

    [Fact]
    public void SectionsCoverAllSixTopicsWithContent()
    {
        var titles = HowToPlayContent.Sections.Select(s => s.Title).ToArray();
        Assert.Equal(ExpectedSections, titles);
        Assert.All(HowToPlayContent.Sections, section =>
        {
            Assert.False(string.IsNullOrWhiteSpace(section.Heading));
            Assert.NotEmpty(section.Blocks);
        });
    }

    [Fact]
    public void EveryCatalogActionMatchesExactCoreFrameAndDamageNumbers()
    {
        var catalog = new DefaultActionCatalog().GetAll().ToDictionary(a => a.Id, StringComparer.Ordinal);
        var guideActions = HowToPlayContent.Sections
            .SelectMany(s => s.Blocks)
            .OfType<GuideActionGroup>()
            .SelectMany(g => g.Items)
            .ToArray();

        foreach (var action in guideActions)
        {
            var id = action.IconKey.Replace('-', '_');
            if (!catalog.TryGetValue(id, out var definition))
                continue;

            Assert.Contains(definition.DisplayName, action.Name);
            Assert.Contains($"Подготовка: {definition.StartupFrames}", action.Meta);
            Assert.Contains($"Активная фаза: {definition.ActiveFrames}", action.Meta);
            Assert.Contains($"Восстановление: {definition.RecoveryFrames}", action.Meta);
            if (definition.Damage > 0)
                Assert.Contains($"Урон: {definition.Damage}", action.Meta);
            if (definition.ResourceCost.SuperCost > 0)
                Assert.Contains("Супер", action.Meta);
        }

        var describedIds = guideActions
            .Select(action => action.IconKey.Replace('-', '_'))
            .Where(catalog.ContainsKey)
            .ToHashSet(StringComparer.Ordinal);
        Assert.Equal(catalog.Keys.OrderBy(x => x), describedIds.OrderBy(x => x));
    }

    [Fact]
    public void ViewModelSwitchesSectionsAndResetsToFirst()
    {
        var vm = new HowToPlayViewModel();
        Assert.Equal(ExpectedSections[0], vm.SelectedSection.Title);

        vm.SelectSection(HowToPlayContent.Sections[3]);
        Assert.Equal(ExpectedSections[3], vm.SelectedSection.Title);

        vm.SelectSection(0);
        Assert.Equal(ExpectedSections[0], vm.SelectedSection.Title);
        Assert.False(vm.CanGoPrevious);
        vm.Next();
        Assert.Equal(ExpectedSections[1], vm.SelectedSection.Title);
    }

    [Theory]
    [InlineData(800, 600)]
    [InlineData(853, 480)]
    [InlineData(960, 540)]
    [InlineData(1024, 768)]
    [InlineData(1280, 720)]
    [InlineData(1920, 1080)]
    public void CycleStepTitlesFitOnSingleLineAcrossSupportedSizes(double width, double height)
    {
        var metrics = HowToPlayLayout.Compute(width, height);
        // Column width matches UniformGrid(Columns=4) minus scrollbar (16 px) and margin/padding (6 + 8 = 14 px).
        double availableTextWidth =
            (width - 2.0 * metrics.HorizontalMargin - metrics.SidebarWidth - metrics.GutterWidth - metrics.ContentPaddingRight - 16.0) / 4.0
            - 14.0;

        string fontPath = Path.Combine(FindRepoRoot(), "src", "Kageyomi.App", "Assets", "Fonts", "Caveat", "Caveat.ttf");
        using var typeface = SKTypeface.FromFile(fontPath);
        Assert.NotNull(typeface);
        using var font = new SKFont(typeface, (float)metrics.CycleTitleFont);

        var titles = HowToPlayContent.Sections
            .SelectMany(s => s.Blocks)
            .OfType<GuideCycleDiagram>()
            .SelectMany(d => d.Steps)
            .Select(s => s.Title)
            .ToArray();
        Assert.NotEmpty(titles);

        foreach (var title in titles)
        {
            float measured = font.MeasureText(title);
            Assert.True(
                measured <= availableTextWidth,
                $"'{title}' at {width}x{height} (font={metrics.CycleTitleFont:F2}px) measured {measured:F2}px > available {availableTextWidth:F2}px.");
        }
    }

    private static string FindRepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null)
        {
            if (File.Exists(Path.Combine(dir.FullName, "KAGEYOMI.slnx")))
                return dir.FullName;
            dir = dir.Parent;
        }
        throw new DirectoryNotFoundException("KAGEYOMI.slnx not found above test binary directory.");
    }
}
