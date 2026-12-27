using System;
using System.Collections.Generic;
using System.Linq;
using Kageyomi.App.Models;
using Kageyomi.App.ViewModels;
using Kageyomi.Core;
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
}
