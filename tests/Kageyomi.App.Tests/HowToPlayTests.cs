using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using Kageyomi.App.Models;
using Kageyomi.App.ViewModels;
using Kageyomi.App.Views;
using Kageyomi.App.Views.Screens;
using Kageyomi.Core;
using Xunit;

namespace Kageyomi.App.Tests;

/// <summary>
/// Проверки экрана «Как играть»: содержание сверено с каталогом и фактическими
/// возможностями движка, ViewModel — с навигацией, разметка — с утверждённой
/// полноэкранной композицией на светлой бумаге васи.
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

    private static string Root = FindRepoRoot();

    private static string ViewPath => Path.Combine(Root, "src", "Kageyomi.App", "Views", "Screens", "HowToPlayView.axaml");
    private static string CodePath => Path.Combine(Root, "src", "Kageyomi.App", "Views", "Screens", "HowToPlayView.axaml.cs");
    private static string LayoutPath => Path.Combine(Root, "src", "Kageyomi.App", "Views", "Screens", "HowToPlayLayout.cs");

    private static string SectionText(string title)
    {
        var section = HowToPlayContent.Sections.Single(s => s.Title == title);
        return string.Join("\n", new[] { section.Heading, section.Lead }
            .Concat(BlockTexts(section.Blocks)));
    }

    private static IEnumerable<string> BlockTexts(IEnumerable<GuideBlock> blocks)
    {
        foreach (var block in blocks)
        {
            switch (block)
            {
                case GuideParagraph paragraph:
                    yield return paragraph.Text;
                    break;
                case GuideSubheading subheading:
                    yield return subheading.Text;
                    break;
                case GuideBulletList list:
                    foreach (var item in list.Items)
                        yield return item.FullText;
                    break;
                case GuideActionGroup group:
                    foreach (var item in group.Items)
                    {
                        yield return item.Name;
                        yield return item.Summary;
                        yield return item.Meta;
                    }
                    break;
                case GuideCycleDiagram cycle:
                    yield return cycle.Caption;
                    foreach (var step in cycle.Steps)
                    {
                        yield return step.Number;
                        yield return step.Title;
                        yield return step.Text;
                    }
                    break;
                case GuidePhaseDiagram phases:
                    yield return phases.Caption;
                    yield return phases.SupportLine;
                    yield return phases.Hint;
                    foreach (var phase in phases.Phases)
                    {
                        yield return phase.Name;
                        yield return phase.EnglishName;
                        yield return phase.Text;
                    }
                    break;
                case GuideResourceBoard board:
                    yield return board.Caption;
                    yield return board.Footnote;
                    foreach (var item in board.Items)
                    {
                        yield return item.Title;
                        yield return item.Reading;
                        yield return item.Text;
                    }
                    break;
                case GuideForecastExample forecast:
                    yield return forecast.Caption;
                    yield return forecast.Footnote;
                    foreach (var field in forecast.Fields)
                    {
                        yield return field.Label;
                        yield return field.Value;
                    }
                    break;
                case GuideReplayStrip replay:
                    yield return replay.Caption;
                    yield return replay.Text;
                    foreach (var mark in replay.Marks)
                        yield return mark;
                    break;
                case GuideControlsTable controls:
                    foreach (var group in controls.Groups)
                    {
                        yield return group.Title;
                        foreach (var row in group.Rows)
                        {
                            yield return row.Input;
                            yield return row.Action;
                        }
                    }
                    break;
                default:
                    throw new InvalidOperationException($"Неизвестный блок руководства: {block.GetType().Name}");
            }
        }
    }

    private static string AllText()
    {
        var lines = new List<string>();
        foreach (var section in HowToPlayContent.Sections)
        {
            lines.Add(section.Heading);
            lines.Add(section.Lead);
            lines.AddRange(BlockTexts(section.Blocks));
        }
        return string.Join("\n", lines);
    }

    private static T BlockOf<T>(string sectionTitle) where T : GuideBlock =>
        HowToPlayContent.Sections.Single(s => s.Title == sectionTitle).Blocks.OfType<T>().Single();

    private static IEnumerable<GuideAction> AllActions() =>
        HowToPlayContent.Sections
            .SelectMany(section => section.Blocks.OfType<GuideActionGroup>())
            .SelectMany(group => group.Items);

    private static string FindRepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "KAGEYOMI.slnx")))
            dir = dir.Parent;
        return dir?.FullName ?? throw new DirectoryNotFoundException("Repository root not found.");
    }

    private static string Attribute(XElement element, string name) =>
        element.Attribute(name)?.Value ?? throw new InvalidOperationException($"Нет атрибута {name} у {element.Name}.");

    private static string? ElementName(XElement element) =>
        element.Attributes().FirstOrDefault(attribute => attribute.Name.LocalName == "Name")?.Value;

    private static IEnumerable<XElement> Elements(XDocument document, string localName) =>
        document.Descendants().Where(element => element.Name.LocalName == localName);

    private static string StyleSetter(XDocument document, string selector, string property)
    {
        var style = Elements(document, "Style")
            .Single(e => Attribute(e, "Selector") == selector);
        var setter = style.Elements().Single(e => e.Name.LocalName == "Setter" &&
                                                 Attribute(e, "Property") == property);
        return Attribute(setter, "Value");
    }

    // --- Содержание: структура и терминология ---

    [Fact]
    public void ContentHasSixRequiredSectionsInExactOrder()
    {
        var sections = HowToPlayContent.Sections;
        Assert.Equal(ExpectedSections, sections.Select(section => section.Title).ToArray());
        Assert.Equal(6, sections.Count);
        Assert.Equal("Как играть", HowToPlayContent.ScreenTitle);
    }

    [Fact]
    public void SectionKeysHeadingsAndAutomationIdsAreStableWithoutVisibleNumbers()
    {
        var sections = HowToPlayContent.Sections;
        for (var index = 0; index < sections.Count; index++)
        {
            var number = (index + 1).ToString("00");
            var section = sections[index];
            Assert.Equal(number, section.Number);
            Assert.Equal(section.Title, section.Heading);
            Assert.Equal($"HowToPlaySection{number}", section.AutomationId);
            Assert.NotEmpty(section.Lead);
            Assert.NotEmpty(section.Blocks);
        }
        Assert.Equal(sections.Count, sections.Select(s => s.AutomationId).Distinct().Count());
        Assert.Null(typeof(HowToPlaySection).GetProperty("NumberLabel", BindingFlags.Public | BindingFlags.Instance));
        Assert.DoesNotContain("1.", AllText(), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("ход")]
    [InlineData("кадр")]
    [InlineData("1/60")]
    [InlineData("Startup")]
    [InlineData("Active")]
    [InlineData("Recovery")]
    [InlineData("Hitbox")]
    [InlineData("Hurtbox")]
    [InlineData("Hitstun")]
    [InlineData("Blockstun")]
    [InlineData("Knockdown")]
    [InlineData("Parry")]
    [InlineData("Clash")]
    [InlineData("Trade")]
    [InlineData("Влияние на отбрасывание")]
    [InlineData("Burst")]
    [InlineData("Всплеск")]
    [InlineData("Free Cancel")]
    [InlineData("Air Options")]
    [InlineData("Super")]
    [InlineData("комбо")]
    [InlineData("proration")]
    [InlineData("кадровое преимущество")]
    [InlineData("прогноз")]
    [InlineData("повтор")]
    [InlineData("180 кадров")]
    [InlineData("0,5×")]
    public void GuideMentionsEveryRequiredTerm(string term)
    {
        Assert.Contains(term, AllText(), StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void LeadsAndTextUseReadableTypographyWithoutArrowGlyphs()
    {
        var text = AllText();
        foreach (var arrow in new[] { '←', '→', '↑', '↓' })
            Assert.DoesNotContain(arrow, text);

        foreach (var section in HowToPlayContent.Sections)
        {
            Assert.DoesNotContain("  ", section.Lead);
            Assert.EndsWith(".", section.Lead.TrimEnd(), StringComparison.Ordinal);
            Assert.DoesNotContain("  ", SectionText(section.Title));
            Assert.False(string.IsNullOrWhiteSpace(section.Heading));
        }
    }

    [Fact]
    public void FinalCopyContainsNoLegacyUiOrDevelopmentStageWording()
    {
        var text = AllText();
        foreach (var forbidden in new[]
                 {
                     "СПРАВОЧНИК БОЙЦА", "ОГЛАВЛЕНИЕ", "Раздел 1 из", "Раздел 2 из",
                     "Предыдущий раздел", "Следующий раздел", "PreviousSectionButton", "NextSectionButton",
                     "ProgressLabel", "SimulationEngine", "FramePlaybackController", "BattleViewModel",
                     "InkMeter", "DefaultActionCatalog", "HowToPlayViewModel", "PredictionPanelViewModel",
                     "Что работает в текущей сборке", "Доступность в бою", "Что подключено сейчас",
                     "текущей сборке", "ещё не подключены", "пока не подключены", "не подключены",
                     "будущая интеграция", "будет подключено", "временно скрыт", "временно недоступно",
                     "в этой сборке", "на стадии разработки", "каталог действий", "движок", "контроллер",
                     "подсистем", "клонирует", "снимк", "сессию", "контекстное окно", "внутренн",
                 })
        {
            Assert.DoesNotContain(forbidden, text, StringComparison.OrdinalIgnoreCase);
        }
    }

    [Fact]
    public void FinalCopyDescribesTheCompletedGameAndItsRealLimits()
    {
        var text = AllText();
        Assert.Contains("побеждает", text, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("ничья", text, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("тренировке", text, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("сетевом матче", text, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("Повтор доступен после завершения локального или сетевого матча", text);
        Assert.Contains("0,5×, 1× или 2×", text);
        Assert.Contains("Экспорт в видеофайл и сохранение повтора на диск не предусмотрены", text);

        // Игровые ограничения — часть правил, а не пометки о разработке.
        Assert.Contains("На земле недоступна", text);
        Assert.Contains("двойного прыжка нет", text, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("не останавливают захват", text);
        Assert.Contains("Верхние удары нижний блок не останавливает", text);
    }

    [Fact]
    public void BalanceNumbersInGuideProseFollowCore()
    {
        var catalog = new DefaultActionCatalog();
        int seconds = SimulationConstants.DefaultMatchTimeLimitFrames / SimulationConstants.FramesPerSecond;
        Assert.Contains($"На матч отведено {seconds} секунд", SectionText("Основы"));

        var attack = SectionText("Атака и защита");
        Assert.Contains($"наносит {catalog.GetById("energy_wave")!.Damage} урона", attack);
        Assert.Contains($"Действует {catalog.GetById("air_block")!.ActiveFrames} активных кадров", attack);
    }

    // --- Движение: все действия и параметры каталога ---

    [Fact]
    public void MovementSectionListsAllFiveActionsWithActualFramesAndIconKeys()
    {
        var group = HowToPlayContent.Sections.Single(s => s.Title == "Движение")
            .Blocks.OfType<GuideActionGroup>().Single();
        var catalog = new DefaultActionCatalog();

        Assert.Equal(new[] { "step", "dash", "jump", "air-dash", "wait" },
            group.Items.Select(item => item.IconKey).ToArray());
        Assert.Equal(new[] { "Шаг", "Рывок", "Прыжок", "Воздушный рывок", "Ожидание" },
            group.Items.Select(item => item.Name).ToArray());

        foreach (var item in group.Items)
        {
            var definition = catalog.GetById(item.IconKey.Replace('-', '_'));
            Assert.NotNull(definition);
            Assert.Contains($"Подготовка: {definition!.StartupFrames}", item.Meta);
            Assert.Contains($"Активная фаза: {definition.ActiveFrames}", item.Meta);
            Assert.Contains($"Восстановление: {definition.RecoveryFrames}", item.Meta);
            if (definition.Id == "air_dash")
            {
                Assert.Contains("Воздух", item.Meta);
                Assert.Contains("1 воздушную возможность", item.Meta);
            }
            else
            {
                Assert.Contains("Земля", item.Meta);
            }
            if (definition.Id == "wait")
                Assert.Contains("воздух", item.Meta, StringComparison.OrdinalIgnoreCase);
            if (definition.Id == "air_dash")
                Assert.DoesNotContain("Земля", item.Meta);
        }

        var text = SectionText("Движение");
        foreach (var fragment in new[]
                 {
                     "вперёд", "назад", "малая", "средняя", "большая", "высокой",
                     "двойного прыжка нет", "столкновение тел", "границы арены", "поворачивается",
                     "Доступны малая и большая дистанция",
                     "После рывка бойцу требуется восстановление",
                     "в воздухе ожидание не останавливает движение",
                     "гравитация продолжает действовать",
                 })
        {
            Assert.Contains(fragment, text, StringComparison.OrdinalIgnoreCase);
        }
        foreach (var outdated in new[]
                 {
                     "два темпа", "дольше восстанавливается", "Боец не смещается",
                     "сохраняет позицию и ресурсы", "интенсивность", "расстояние",
                 })
        {
            Assert.DoesNotContain(outdated, text, StringComparison.OrdinalIgnoreCase);
        }
    }

    // --- Атака и защита: фазы, приёмы, защита и особые исходы ---

    [Fact]
    public void AttackSectionExplainsStartupActiveRecoveryWithHitAndHurtBoxes()
    {
        var diagram = BlockOf<GuidePhaseDiagram>("Атака и защита");
        Assert.Equal(new[] { "Подготовка", "Активная фаза", "Восстановление" },
            diagram.Phases.Select(p => p.Name).ToArray());
        Assert.Equal(new[] { "Startup", "Active", "Recovery" },
            diagram.Phases.Select(p => p.EnglishName).ToArray());
        Assert.Equal(GuideAccent.Azure, diagram.Phases[0].Accent);
        Assert.Equal(GuideAccent.Vermilion, diagram.Phases[1].Accent);
        Assert.Equal(GuideAccent.Ink, diagram.Phases[2].Accent);
        Assert.Contains("Hitbox", diagram.Hint);
        Assert.Contains("Hurtbox", diagram.Hint);
        Assert.Contains("Длина отрезков", diagram.Hint, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("уязвим", diagram.Phases[0].Text, StringComparison.OrdinalIgnoreCase);
        Assert.Equal("Recovery", diagram.Phases[2].EnglishName);
        Assert.Contains("завершает приём", diagram.Phases[2].Text);
    }

    [Fact]
    public void EveryCatalogActionIsExplainedWithExactCatalogNumbers()
    {
        var catalog = new DefaultActionCatalog().GetAll().ToDictionary(a => a.Id, StringComparer.Ordinal);
        var guideActions = AllActions().ToArray();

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

        // В руководстве представлены все боевые действия каталога и ни одного выдуманного.
        var describedIds = guideActions
            .Select(action => action.IconKey.Replace('-', '_'))
            .Where(catalog.ContainsKey)
            .ToHashSet(StringComparer.Ordinal);
        Assert.Equal(catalog.Keys.OrderBy(x => x), describedIds.OrderBy(x => x));

        Assert.Equal(11, guideActions.Count(action =>
            HowToPlayContent.Sections.Single(s => s.Title == "Атака и защита").Blocks
                .OfType<GuideActionGroup>().Any(g => g.Items.Contains(action))));
    }

    [Fact]
    public void AttackAndDefenseSectionCoversSpecificHeightsBlocksAndCounters()
    {
        var text = SectionText("Атака и защита");
        foreach (var fragment in new[]
                 {
                     "Быстрый удар", "Сильный удар", "Подсечка", "Апперкот", "Воздушный удар", "Захват",
                     "Энергетическая волна", "Верхний блок", "Нижний блок", "Воздушный блок", "Уклонение",
                     "Высота: верхняя", "Высота: средняя", "Высота: низкая", "Тип: захват",
                     "100% Супер", "создание снаряда",
                     "верхних и подходящих средних", "нижних и подходящих средних", "обходящий обычный блок",
                     "окно парирования: 2 кадра", "Hitstun", "Blockstun", "Knockdown", "Parry", "Clash", "Trade",
                     "Hit Cancel", "Комбо и Hit Cancel", "восстановление",
                     "поставить блок", "уклониться", "перепрыгнуть", "подходящим блоком",
                     "не гарантирует преимущество", "контактных атак",
                 })
        {
            Assert.Contains(fragment, text, StringComparison.OrdinalIgnoreCase);
        }
        Assert.DoesNotContain("Proration", text, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("снижение урона", text, StringComparison.OrdinalIgnoreCase);

        var defenseGroup = HowToPlayContent.Sections.Single(s => s.Title == "Атака и защита")
            .Blocks.OfType<GuideActionGroup>().Last();
        Assert.Equal(new[] { "high-block", "low-block", "air-block", "dodge" },
            defenseGroup.Items.Select(item => item.IconKey).ToArray());
    }

    [Fact]
    public void CatalogGameplayLimitsArePresentInGuide()
    {
        var text = AllText();
        foreach (var fragment in new[]
                 {
                     "двойного прыжка нет", "столкновение тел", "Blockstun", "Hitstun",
                     "Влияние на отбрасывание", "восьми направлений", "Burst", "Всплеск", "Free Cancel",
                     "Отмена приёма", "Оставить приём", "Продолжить", "Getup", "Tech Roll", "Super",
                     "заряда", "60 кадров", "пауза",
                 })
        {
            Assert.Contains(fragment, text, StringComparison.OrdinalIgnoreCase);
        }
    }

    // --- Ресурсы, механики и HUD ---

    [Fact]
    public void ResourceBoardReusesRealHudGaugesWithStartingMaximums()
    {
        var board = BlockOf<GuideResourceBoard>("Ресурсы и механики");
        Assert.Equal(4, board.Items.Count);
        Assert.Equal(new[] { InkGauge.Super, InkGauge.Burst, InkGauge.Cancel, InkGauge.Air },
            board.Items.Select(item => item.Gauge).ToArray());
        Assert.Equal(new[] { 100.0, 100.0, 2.0, 1.0 }, board.Items.Select(item => item.Maximum).ToArray());
        Assert.Equal(new[] { 65.0, 100.0, 2.0, 1.0 }, board.Items.Select(item => item.Value).ToArray());
        Assert.Equal(SimulationConstants.MaxSuperMeter, board.Items[0].Maximum);
        Assert.Equal(SimulationConstants.MaxBurstMeter, board.Items[1].Maximum);
        Assert.Equal(SimulationConstants.DefaultMaxFreeCancelCharges, board.Items[2].Maximum);
        Assert.Equal(SimulationConstants.DefaultMaxAirOptions, board.Items[3].Maximum);
        Assert.Contains(board.Items, item => item.Red);
        Assert.Contains(board.Items, item => !item.Red);
        Assert.Contains("пример заполнения", board.Footnote, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("стартовые значения", board.Footnote, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void GuideUsesApprovedRussianTerminologyWithEnglishTermsAtFirstMention()
    {
        var text = AllText();
        foreach (var term in new[]
                 {
                     "Здоровье (HP)", "Активная фаза", "Оглушение от удара (Hitstun)",
                     "Оглушение при блокировании (Blockstun)", "Падение (Knockdown)",
                     "Парирование (Parry)", "Столкновение атак (Clash)", "Обмен ударами (Trade)",
                     "Кадровое преимущество (Frame Advantage)", "Снижение урона в комбо (Proration)",
                     "Всплеск (Burst)", "Супер (Super)", "Отмена приёма (Free Cancel)",
                     "Влияние на отбрасывание", "Воздух (Air Options)",
                 })
        {
            Assert.Contains(term, text, StringComparison.OrdinalIgnoreCase);
        }

        // Названия механик и боевого интерфейса согласованы; устаревшие DI/«коррекция» не используются.
        Assert.DoesNotContain("DI", text, StringComparison.Ordinal);
        Assert.DoesNotContain("коррекц", text, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("Отменить приём", text, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("Продолжить (Hold)", text, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("Оставить приём (Hold)", text, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("Отмена приёма (Free Cancel)", text, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("Отметка «Отмена приёма» и выбор «Оставить приём» заряд не тратят", text);

        var phases = BlockOf<GuidePhaseDiagram>("Атака и защита").Phases;
        Assert.Equal(new[] { "Подготовка", "Активная фаза", "Восстановление" },
            phases.Select(phase => phase.Name).ToArray());
        Assert.Equal(new[] { "Startup", "Active", "Recovery" },
            phases.Select(phase => phase.EnglishName).ToArray());

        // В пользовательском тексте не остаётся внутреннего жаргона разработчиков.
        foreach (var unwanted in new[]
                 {
                     "решение уходит в сессию", "движок отыгрывает", "окно решений",
                     "относительно текущего лица", "переждать тайминг", "воздушную траекторию",
                     "не закрывает универсально", "клик по плитке", "клонирует текущее состояние",
                 })
        {
            Assert.DoesNotContain(unwanted, text, StringComparison.OrdinalIgnoreCase);
        }
    }

    [Fact]
    public void MechanicsWordingMatchesApprovedRulesAndBattleInterfaceTerms()
    {
        var all = AllText();
        var movement = SectionText("Движение");
        var attack = SectionText("Атака и защита");
        var resources = SectionText("Ресурсы и механики");

        // Ничья при обнулении здоровья обоих бойцов, а не при любом одновременном уроне.
        Assert.Contains("Если здоровье обоих бойцов одновременно падает до нуля, объявляется ничья", all);
        Assert.DoesNotContain("Если оба бойца теряют здоровье одновременно", all);

        // Названия параметров движения совпадают с боевым интерфейсом: направление и дистанция.
        Assert.Contains("Для «Шага» и «Рывка» задаются направление и дистанция", all);
        Assert.Contains("Доступны малая и большая дистанция", movement);
        Assert.Contains("У шага и рывка настраиваются направление и дистанция", movement);
        Assert.Contains("Большая дистанция шага увеличивает его скорость и пройденный путь", movement);
        Assert.Contains("После рывка бойцу требуется восстановление", movement);
        Assert.DoesNotContain("интенсивн", all, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("два темпа", movement, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("дольше восстанавливается", movement, StringComparison.OrdinalIgnoreCase);

        // Ожидание в воздухе не замораживает бойца и не отменяет гравитацию.
        Assert.Contains("На земле боец остаётся на месте; в воздухе ожидание не останавливает движение — гравитация продолжает действовать", movement);
        Assert.DoesNotContain("Боец не смещается", movement, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("сохраняет позицию и ресурсы", movement, StringComparison.OrdinalIgnoreCase);

        // Парирование относится к первым двум кадрам действия блока, когда в них попадает атака.
        Assert.Contains("Если подходящая атака попадает в первые 2 кадра действия блока, срабатывает парирование (Parry)", attack);
        Assert.Contains("Если блок соответствует высоте атаки и попадание приходится на первые 2 кадра действия блока, срабатывает парирование (Parry)", attack);
        Assert.DoesNotContain("поставлен в первые 2 кадра", attack, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("В первые 2 кадра блок может парировать", attack, StringComparison.OrdinalIgnoreCase);

        // Направление переката — вероятное, а не гарантированно известное сопернику.
        Assert.Contains("Соперник может предугадать направление переката, но оно не является заведомо известным", resources);
        Assert.DoesNotContain("Направление переката предсказуемо", resources, StringComparison.OrdinalIgnoreCase);

        // Влияние на отбрасывание меняет дистанцию и скорость сближения с полом, не отменяя само отбрасывание;
        // воздушная возможность едина в терминах.
        Assert.Contains("позволяет изменить дистанцию, ускорить или замедлить приземление", resources);
        Assert.Contains("не отменяет само отбрасывание, урон или оглушение от удара", resources);
        Assert.DoesNotContain("раньше и позже достичь земли", resources, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("этот запас не тратят", resources, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("Воздушные атаки эту возможность не расходуют", resources);

        // Снижение урона описывается один раз — в разделе ресурсов и механик.
        Assert.Contains("Комбо и Hit Cancel", attack);
        Assert.DoesNotContain("Proration", attack, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("Снижение урона в комбо (Proration)", resources);
        Assert.Contains("Каждое следующее попадание в серии наносит меньше урона", resources);
        Assert.DoesNotContain("Комбо и снижение урона", resources, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void TypographyHierarchyKeepsMetadataDiagramsAndTablesReadable()
    {
        foreach (var (width, height) in new[] { (1920, 1080), (1280, 720), (1024, 768), (800, 600) })
        {
            var m = HowToPlayLayout.Compute(width, height);
            Assert.True(m.MetaFont >= 14.5, $"{width}: характеристики слишком мелкие");
            Assert.True(m.ActionNameFont >= 17.5);
            Assert.True(m.ActionNameFont > m.BodyFont);
            Assert.True(m.DiagramLabelFont >= 15.5);
            Assert.True(m.DiagramDescFont >= 15.0);
            Assert.True(m.ResourceTitleFont >= 17.0);
            Assert.True(m.ControlKeyFont >= 16.0);
            Assert.True(m.CaptionFont >= 14.5);
            Assert.True(m.SmallFont >= 14.0);
            Assert.True(m.IconSize >= 34);
            Assert.True(m.ActionGap >= 10);
        }

        var wide = HowToPlayLayout.Compute(1920, 1080);
        Assert.InRange(wide.MetaFont, 17.0, 18.0);
        Assert.InRange(wide.ActionNameFont, 23.0, 25.0);
        Assert.InRange(wide.DiagramLabelFont, 17.5, 19.0);
        Assert.InRange(wide.DiagramDescFont, 17.0, 18.0);
        Assert.InRange(wide.ResourceTitleFont, 20.5, 22.0);
        Assert.InRange(wide.CaptionFont, 17.0, 18.0);
        Assert.InRange(wide.IconSize, 48, 50);
        Assert.True(wide.TocSpacing >= 16);
        Assert.True(HowToPlayLayout.Compute(1280, 720).TocSpacing >= 10.5);
        Assert.True(HowToPlayLayout.Compute(800, 600).TocSpacing >= 8);
    }

    [Fact]
    public void ResourceSectionCoversDiBurstCancelAirComboProrationAndFrameAdvantage()
    {
        var text = SectionText("Ресурсы и механики");
        foreach (var fragment in new[]
                 {
                     "Супер", "Всплеск (Burst)", "Отмена приёма (Free Cancel)", "Воздух (Air Options)",
                     "0–100%", "0–2 заряда", "0–1", "старт: 100%", "старт: 0%",
                     "Отмена приёма (Free Cancel)", "Оставить приём (Hold)", "Подъём (Getup)",
                     "Перекат (Tech Roll)", "Влияние на отбрасывание", "из восьми направлений",
                     "Hitstun", "после падения", "Снижение урона в комбо (Proration)", "Кадровое преимущество (Frame Advantage)",
                     "Ресурсы независимы", "Восстанавливается со временем",
                 })
        {
            Assert.Contains(fragment, text, StringComparison.OrdinalIgnoreCase);
        }

        var group = HowToPlayContent.Sections.Single(s => s.Title == "Ресурсы и механики")
            .Blocks.OfType<GuideActionGroup>().Single();
        Assert.Equal(new[] { "free-cancel", "hold", "getup", "tech-roll" },
            group.Items.Select(item => item.IconKey).ToArray());
    }

    // --- Прогноз и повтор: возможности завершённой игры ---

    [Fact]
    public void PredictionAndReplayDescribePlayerFacingFeaturesAndLimits()
    {
        Assert.Equal(180, SimulationConstants.DefaultPredictionFrameLimit);
        Assert.Equal(60, SimulationConstants.FramesPerSecond);

        var text = SectionText("Прогноз и повтор");
        foreach (var fragment in new[]
                 {
                     "предполагаемое действие соперника", "это гипотеза", "не раскрывает фактическое решение",
                     "не перебирает все варианты будущих ходов", "устаревает", "180 кадров", "3 секунд",
                     "Позиции, траектории и полупрозрачные силуэты бойцов",
                     "попадания, блоки, парирования, столкновения атак",
                     "изменения здоровья (HP)", "«Всплеск»", "воздушных возможностей",
                     "кадровое преимущество", "совпадает с последующими событиями кадр в кадр",
                     "Повтор доступен после завершения локального или сетевого матча",
                     "от первого кадра до последнего", "не останавливается на время выбора действий",
                     "не пересчитывает столкновения", "60 игровых кадров в секунду",
                     "поставить воспроизведение на паузу", "перемотать", "перезапустить",
                     "0,5×, 1× или 2×", "выйти из повтора",
                     "Экспорт в видеофайл и сохранение повтора на диск не предусмотрены",
                 })
        {
            Assert.Contains(fragment, text, StringComparison.OrdinalIgnoreCase);
        }

        var forecast = BlockOf<GuideForecastExample>("Прогноз и повтор");
        Assert.Equal(new[]
        {
            "Действия", "Ход боя", "Ресурсы", "Момент решения", "Горизонт"
        }, forecast.Fields.Select(field => field.Label).ToArray());

        var strip = BlockOf<GuideReplayStrip>("Прогноз и повтор");
        Assert.Contains("Кадр 0", strip.Marks);
        Assert.Contains("Кадр 60", strip.Marks);
    }

    // --- Управление: только фактические клавиши и жесты ---

    [Fact]
    public void ControlsTableCoversBattleCameraMenuAndOtherScreensWithoutGuideSection()
    {
        var table = BlockOf<GuideControlsTable>("Управление");
        Assert.Equal(3, table.Groups.Count);
        Assert.Equal(new[] { "Бой", "Камера", "Меню и другие экраны" },
            table.Groups.Select(group => group.Title).ToArray());
        var rows = table.Groups.SelectMany(group => group.Rows).ToArray();
        var inputs = rows.Select(row => row.Input).ToArray();
        var actions = rows.Select(row => row.Action).ToArray();
        var combined = string.Join("\n", actions);

        foreach (var expectedInput in new[]
                 {
                     "Выбор действия", "Настройка действия", "«Подтвердить» / Пробел", "Esc", "B",
                     "Tab / Shift+Tab", "Перетаскивание арены", "Колесо мыши", "Двойной щелчок / Home",
                     "Мышь", "Стрелки вверх / вниз", "Enter / Пробел", "«Начать выбор»",
                     "«Смотреть повтор»", "Кнопки повтора", "«Реванш» / «В главное меню»",
                 })
        {
            Assert.Contains(expectedInput, inputs);
        }

        foreach (var fragment in new[]
                 {
                     "фокус находится на игровом поле", "срабатывает при отпускании", "открыть паузу",
                     "«Всплеск»", "направление влияния на отбрасывание", "Перемещать камеру",
                     "Приближать и отдалять", "правом верхнем углу", "На экране передачи управления",
                     "Открыть повтор завершённого матча", "Пауза, перемотка, перезапуск и выбор скорости",
                 })
        {
            Assert.Contains(fragment, combined, StringComparison.OrdinalIgnoreCase);
        }

        // Фактическое управление подтверждено кодом представлений, а не выдумано.
        var battleCode = File.ReadAllText(Path.Combine(Root, "src", "Kageyomi.App", "Views", "BattleView.axaml.cs"));
        Assert.Contains("Key.B", battleCode);
        Assert.Contains("Key.Home", battleCode);
        Assert.Contains("Key.Space", battleCode);
        Assert.Contains("Key.Escape", battleCode);
        // Отдельного раздела об управлении самим справочником в таблице нет.
        Assert.DoesNotContain("Как играть", table.Groups.Select(group => group.Title));
        Assert.DoesNotContain(rows, row => row.Input.Contains("Назад", StringComparison.OrdinalIgnoreCase));
    }

    // --- ViewModel: прежний контракт навигации без счётчика и кнопок ---

    [Fact]
    public void ViewModelStartsAtFirstSectionAndValidatesInitialIndex()
    {
        var defaultModel = new HowToPlayViewModel();
        Assert.Equal(0, defaultModel.SelectedIndex);
        Assert.Equal(HowToPlayContent.Sections.Count, defaultModel.Sections.Count);
        Assert.Equal(HowToPlayContent.Sections.Count, defaultModel.SectionCount);
        Assert.Equal("Основы", defaultModel.SelectedSectionHeading);

        Assert.Throws<ArgumentOutOfRangeException>(() => new HowToPlayViewModel(-1));
        Assert.Throws<ArgumentOutOfRangeException>(() => new HowToPlayViewModel(HowToPlayContent.Sections.Count));
    }

    [Fact]
    public void SelectingSectionUpdatesIndexSectionHeadingAndBoundaries()
    {
        var model = new HowToPlayViewModel();
        Assert.True(model.CanGoNext);
        Assert.False(model.CanGoPrevious);

        model.SelectSection(2);
        Assert.Equal(2, model.SelectedIndex);
        Assert.Equal("Атака и защита", model.SelectedSection.Title);
        Assert.Equal("Атака и защита", model.SelectedSectionHeading);
        Assert.True(model.CanGoPrevious);
        Assert.True(model.CanGoNext);

        model.Next();
        Assert.Equal(3, model.SelectedIndex);
        model.Previous();
        Assert.Equal(2, model.SelectedIndex);
    }

    [Fact]
    public void SelectionRaisesOnlyTheActualPropertiesWithoutLegacyCounter()
    {
        var model = new HowToPlayViewModel();
        var changed = new List<string?>();
        ((INotifyPropertyChanged)model).PropertyChanged += (_, args) => changed.Add(args.PropertyName);

        model.SelectSection(3);
        Assert.Contains(nameof(HowToPlayViewModel.SelectedIndex), changed);
        Assert.Contains(nameof(HowToPlayViewModel.SelectedSection), changed);
        Assert.Contains(nameof(HowToPlayViewModel.SelectedSectionHeading), changed);
        Assert.Contains(nameof(HowToPlayViewModel.CanGoPrevious), changed);
        Assert.Contains(nameof(HowToPlayViewModel.CanGoNext), changed);
        Assert.Equal(5, changed.Count);
        changed.Clear();

        model.SelectSection(3);
        Assert.Empty(changed);

        model.SelectSection(model.SectionCount - 1);
        changed.Clear();
        model.Next();
        Assert.Empty(changed);

        model.SelectSection(0);
        changed.Clear();
        model.Previous();
        Assert.Empty(changed);

        Assert.Null(typeof(HowToPlayViewModel).GetProperty("ProgressLabel", BindingFlags.Public | BindingFlags.Instance));
    }

    [Fact]
    public void SelectSectionByReferenceOrValueRejectsForeignAndNull()
    {
        var model = new HowToPlayViewModel();
        model.SelectSection(HowToPlayContent.Sections[4]);
        Assert.Equal(4, model.SelectedIndex);

        // Record равен по значению, но должен находиться в списке разделов.
        var copy = HowToPlayContent.Sections[1] with { };
        model.SelectSection(copy);
        Assert.Equal(1, model.SelectedIndex);

        Assert.Throws<ArgumentNullException>(() => model.SelectSection((HowToPlaySection)null!));
        var foreign = new HowToPlaySection("99", "Чужой раздел", "Не из руководства.", []);
        Assert.Throws<ArgumentException>(() => model.SelectSection(foreign));
    }

    // --- Адаптивная компоновка: контрольные размеры и отсутствие потолка/вырезов ---

    [Theory]
    [InlineData(1920, 1080)]
    [InlineData(1280, 720)]
    [InlineData(1024, 768)]
    [InlineData(800, 600)]
    public void LayoutKeepsComfortableReadingAreaAndSafeMarginsAtEveryControlSize(double width, double height)
    {
        var m = HowToPlayLayout.Compute(width, height);
        var contentWidth = width - 2 * m.HorizontalMargin - m.SidebarWidth - m.GutterWidth;
        var innerHeight = height - m.TopMargin - m.BottomMargin;

        Assert.True(m.HorizontalMargin >= 30 && m.TopMargin >= 34 && m.BottomMargin >= 20);
        Assert.True(m.SidebarWidth >= HowToPlayLayout.MinSidebarWidth);
        Assert.True(m.GutterWidth >= 26);
        Assert.True(contentWidth >= 480, $"Слишком узкая область чтения: {contentWidth:0.#}");
        Assert.True(m.BodyFont >= HowToPlayLayout.MinBodyFont);
        Assert.True(m.BodyLineHeight >= m.BodyFont * 1.4);
        Assert.True(m.TitleFont >= 40);
        Assert.True(m.TocTitleFont >= 22);
        Assert.True(m.BackWidth <= m.SidebarWidth + 0.01);
        Assert.True(m.BackHeight <= m.BackWidth);
        Assert.True(m.BackFont >= 25);
        Assert.True(m.BackBrushWidth < m.BackWidth);
        Assert.True(m.BackBrushHeight < m.BackHeight);
        Assert.True(m.DividerTop > 0 && m.DividerBottom > 0);
        Assert.True(innerHeight - m.ContentTopInset > 400);
        Assert.True(m.IconSize >= 34);
    }

    [Fact]
    public void WideLayoutUsesApprovedConceptScaleAndSidebar()
    {
        var m = HowToPlayLayout.Compute(1920, 1080);
        Assert.InRange(m.SidebarWidth, 420, 430);
        Assert.InRange(m.TitleFont, 84, 86);
        Assert.InRange(m.TocTitleFont, 40, 42);
        Assert.InRange(m.SectionTitleFont, 58, 60);
        Assert.InRange(m.BodyFont, 21, 22);
        Assert.InRange(m.BackWidth, 210, 225);
        Assert.InRange(m.BackHeight, 70, 80);
        Assert.InRange(m.BackFont, 45, 47);
        Assert.InRange(m.BackBrushWidth, 198, 205);
        Assert.InRange(m.BackBrushHeight, 68, 72);
        Assert.True(m.BackFont / 56.0 is >= 0.80 and <= 0.85);
        Assert.True(m.IconSize >= 48);
    }

    [Fact]
    public void LayoutShrinksTypographyMonotonicallyAndBackStaysInsideSidebar()
    {
        var wide = HowToPlayLayout.Compute(1920, 1080);
        var medium = HowToPlayLayout.Compute(1280, 720);
        var compact = HowToPlayLayout.Compute(1024, 768);
        var small = HowToPlayLayout.Compute(800, 600);

        Assert.True(wide.TitleFont > medium.TitleFont);
        Assert.True(medium.TitleFont >= compact.TitleFont);
        Assert.True(compact.TitleFont >= small.TitleFont);
        Assert.True(wide.SectionTitleFont > medium.SectionTitleFont);
        Assert.True(medium.SectionTitleFont > compact.SectionTitleFont);
        Assert.True(compact.SectionTitleFont >= small.SectionTitleFont);
        Assert.True(wide.BodyFont > medium.BodyFont);
        Assert.True(medium.BodyFont >= compact.BodyFont);
        Assert.True(compact.BodyFont >= small.BodyFont);
        Assert.Equal(HowToPlayLayout.MinBodyFont, small.BodyFont);

        foreach (var m in new[] { wide, medium, compact, small })
        {
            Assert.True(m.BackWidth <= m.SidebarWidth);
            Assert.True(m.BackWidth < 1920);
            // Высота оглавления и кнопки «Назад» умещается в левой колонке при 600 px.
            var tocHeight = 6 * (m.TocTitleFont * 1.06 + 2 * m.TocItemPaddingVertical + 5) + 5 * m.TocSpacing;
            var sidebarUsed = m.TitleLineHeight + m.TocTopGap + tocHeight + 8 + m.BackHeight;
            var sidebarAvailable = 600 - m.TopMargin - m.BottomMargin;
            if (m == small)
                Assert.True(sidebarUsed < sidebarAvailable, $"{sidebarUsed:0.#} !< {sidebarAvailable:0.#}");
        }
    }

    [Fact]
    public void BackButtonBrushAndWashFollowTheReducedLabel()
    {
        foreach (var (width, height) in new[] { (1920, 1080), (1280, 720), (1024, 768), (800, 600) })
        {
            var m = HowToPlayLayout.Compute(width, height);
            Assert.True(m.BackBrushWidth >= m.BackFont * 4.2, $"{width}: мазок слишком мал для подписи");
            Assert.True(m.BackBrushWidth <= m.BackFont * 4.45, $"{width}: мазок непропорционально широк");
            Assert.True(m.BackBrushHeight >= m.BackFont * 1.42, $"{width}: мазок ниже подписи");
            Assert.True(m.BackBrushHeight <= m.BackFont * 1.58, $"{width}: мазок непропорционально высок");
            Assert.True(m.BackWidth - m.BackBrushWidth <= 18);
            Assert.True(m.BackHeight - m.BackBrushHeight <= 8);
            Assert.True(m.BackFont <= 46.5);
        }
    }

    [Fact]
    public void LayoutSourceContainsNoHardCodedSingleResolution()
    {
        var source = File.ReadAllText(LayoutPath);
        Assert.Contains("public static HowToPlayLayoutMetrics Compute(double width, double height)", source);
        Assert.Contains("Math.Clamp", source);
        Assert.Contains("Math.Min(sidebarWidth", source);
        Assert.Contains("IconSize", source);
    }

    // --- Разметка: композиция, переиспользование и запрещённые элементы ---

    [Fact]
    public void ViewUsesApprovedFullBleedWashiCompositionInsteadOfDarkPaperCard()
    {
        var xaml = File.ReadAllText(ViewPath);
        var document = XDocument.Parse(xaml);

        Assert.Contains("ResultsAssets.Background", xaml);
        Assert.Contains("Stretch=\"UniformToFill\"", xaml);
        Assert.Contains("Source=\"{x:Static screens:MatchSetupAssets.ButtonBack}\"", xaml);
        Assert.DoesNotContain("sumie_dark_backdrop", xaml, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("washi_sheet_confirm", xaml, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("washi-btn", xaml, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("washi-underline-btn", xaml, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("Background=\"#18110D\"", xaml, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("<Viewbox", xaml, StringComparison.OrdinalIgnoreCase);

        // Фон и кнопка — единственные растровые источники; схемы/индикаторы программные.
        var imageSources = Elements(document, "Image")
            .Select(image => Attribute(image, "Source"))
            .ToArray();
        Assert.Equal(new[]
        {
            "{x:Static screens:ResultsAssets.Background}",
            "{x:Static screens:MatchSetupAssets.ButtonBack}",
        }, imageSources);

        // Постоянный вертикальный разделитель между колонками.
        var divider = Elements(document, "Border").Single(b => ElementName(b) == "GuideDivider");
        Assert.Equal("1", Attribute(divider, "Width"));
        Assert.Contains("GuideRule", Attribute(divider, "Background"));
    }

    [Fact]
    public void ViewRemovesLegacyCaptionProgressCountAndPrevNextButtons()
    {
        var xaml = File.ReadAllText(ViewPath);
        var document = XDocument.Parse(xaml);
        foreach (var forbidden in new[]
                 {
                     "Text=\"Оглавление\"", "Text=\"ОГЛАВЛЕНИЕ\"", "Text=\"Справочник бойца\"",
                     "PreviousSectionButton", "NextSectionButton", "BackFromHowToPlay",
                     "ProgressLabel", "Предыдущий раздел", "Следующий раздел",
                     "Text=\"Предыдущий\"", "Text=\"Следующий\"", "typo-eyebrow",
                     "NumberLabel", "section-number", "GuideTocNumber",
                 })
        {
            Assert.DoesNotContain(forbidden, xaml, StringComparison.OrdinalIgnoreCase);
        }

        var code = File.ReadAllText(CodePath);
        foreach (var forbidden in new[]
                 {
                     "PreviousSectionButton", "NextSectionButton", "BackFromHowToPlay",
                     "ProgressLabel", "Предыдущий раздел", "Следующий раздел",
                 })
        {
            Assert.DoesNotContain(forbidden, code, StringComparison.OrdinalIgnoreCase);
        }

        var named = document.Descendants()
            .Select(ElementName)
            .Where(name => name is not null)
            .ToHashSet(StringComparer.Ordinal);
        foreach (var required in new[]
                 {
                     "GuideLayout", "GuideTitle", "SectionList", "BackButton", "GuideDivider", "TopicScroll",
                 })
        {
            Assert.Contains(required, named);
        }
        Assert.DoesNotContain("PreviousSectionButton", named);
        Assert.DoesNotContain("NextSectionButton", named);
    }

    [Fact]
    public void BackButtonMatchesResultsBrushLanguageAndHasNoDarkRestBrush()
    {
        var document = XDocument.Parse(File.ReadAllText(ViewPath));
        var button = Elements(document, "Button").Single(b => ElementName(b) == "BackButton");
        Assert.Equal("brush-button", Attribute(button, "Classes"));
        Assert.Equal("Назад", Attribute(button, "AutomationProperties.Name"));
        Assert.Equal("OnBack", Attribute(button, "Click"));

        var buttonText = button.ToString(SaveOptions.DisableFormatting);
        Assert.Contains("Classes=\"button-paper-wash\"", buttonText);
        Assert.Contains("MatchSetupAssets.ButtonBack", buttonText);
        Assert.Contains("Classes=\"typo-display brush-button-label\"", buttonText);
        Assert.Contains("Text=\"Назад\"", buttonText);
        Assert.Contains("RadialGradientBrush", buttonText);
        Assert.Equal("False", Attribute(button, "ClipToBounds"));
        Assert.InRange(double.Parse(Attribute(button, "Width"), System.Globalization.CultureInfo.InvariantCulture), 210, 225);
        Assert.InRange(double.Parse(Attribute(button, "Height"), System.Globalization.CultureInfo.InvariantCulture), 70, 80);
        var surface = Elements(document, "Grid").Single(g => ElementName(g) == "BackButtonSurface");
        Assert.Equal("False", Attribute(surface, "ClipToBounds"));
        Assert.InRange(double.Parse(Attribute(surface, "Width"), System.Globalization.CultureInfo.InvariantCulture), 198, 205);
        Assert.InRange(double.Parse(Attribute(surface, "Height"), System.Globalization.CultureInfo.InvariantCulture), 68, 72);
        var label = Elements(document, "TextBlock").Single(e => ElementName(e) == "BackLabel");
        Assert.Equal("False", Attribute(label, "ClipToBounds"));
        Assert.Contains("BackLabel.RenderTransform", File.ReadAllText(CodePath));
        Assert.Contains("Math.Round(m.BackFont * 0.086, 1)", File.ReadAllText(CodePath));
        var wash = Elements(document, "Ellipse").Single(e => ElementName(e) == "BackWash");
        Assert.InRange(double.Parse(Attribute(wash, "Width"), System.Globalization.CultureInfo.InvariantCulture), 180, 195);
        Assert.InRange(double.Parse(Attribute(wash, "Height"), System.Globalization.CultureInfo.InvariantCulture), 58, 65);

        Assert.Equal("0", StyleSetter(document, "Button.brush-button Image.brush-surface", "Opacity"));
        Assert.Equal("1", StyleSetter(document, "Button.brush-button:pointerover Image.brush-surface", "Opacity"));
        Assert.Equal("1", StyleSetter(document, "Button.brush-button:focus-visible Image.brush-surface", "Opacity"));
        Assert.Equal("0.90", StyleSetter(document, "Button.brush-button:pressed Image.brush-surface", "Opacity"));
        Assert.Equal("#18110D", StyleSetter(document, "Button.brush-button", "Foreground"));
        Assert.Equal("#18110D", StyleSetter(document, "TextBlock.brush-button-label", "Foreground"));
        Assert.Equal("#F3E2C2", StyleSetter(document, "Button.brush-button:pointerover TextBlock.brush-button-label", "Foreground"));
        Assert.Equal("#F3E2C2", StyleSetter(document, "Button.brush-button:focus-visible TextBlock.brush-button-label", "Foreground"));
        Assert.Equal("#DCC39A", StyleSetter(document, "Button.brush-button:pressed TextBlock.brush-button-label", "Foreground"));
        Assert.Equal("1", StyleSetter(document, "Ellipse.button-paper-wash", "Opacity"));
        foreach (var state in new[] { "", ":pointerover", ":pressed", ":focus", ":focus-visible", ":disabled" })
        {
            var selector = $"Button.brush-button{state} /template/ ContentPresenter#PART_ContentPresenter";
            Assert.Equal("Transparent", StyleSetter(document, selector, "Background"));
            Assert.Equal("Transparent", StyleSetter(document, selector, "BorderBrush"));
        }
        Assert.Equal("46", StyleSetter(document, "TextBlock.brush-button-label", "FontSize"));
        Assert.Contains("DisplayFont", StyleSetter(document, "TextBlock.brush-button-label", "FontFamily"));
        Assert.DoesNotContain("washi-btn", buttonText, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void TocHasSixButtonsWithBlackActiveBrushAndCaveatTitles()
    {
        var document = XDocument.Parse(File.ReadAllText(ViewPath));
        var itemTemplate = Elements(document, "ItemsControl")
            .Single(i => ElementName(i) == "SectionList")
            .Descendants().Single(e => e.Name.LocalName == "DataTemplate");
        var button = itemTemplate.Descendants().Single(e => e.Name.LocalName == "Button");
        Assert.Equal("section-item", Attribute(button, "Classes"));
        Assert.Equal("OnSectionClick", Attribute(button, "Click"));
        var buttonText = button.ToString(SaveOptions.DisableFormatting);
        Assert.Contains("Title", buttonText);
        Assert.DoesNotContain("NumberLabel", buttonText);
        Assert.DoesNotContain("Number", buttonText);
        var itemControlTemplate = Elements(document, "Style")
            .Single(e => Attribute(e, "Selector") == "Button.section-item")
            .Descendants().Single(e => e.Name.LocalName == "ControlTemplate");
        var presenter = itemControlTemplate.Descendants().Single(e => e.Name.LocalName == "ContentPresenter");
        Assert.Equal("PART_ContentPresenter", Attribute(presenter, "Name"));
        Assert.Equal("Transparent", Attribute(presenter, "Background"));
        Assert.Equal("Transparent", Attribute(presenter, "BorderBrush"));
        Assert.Equal("0", Attribute(presenter, "BorderThickness"));

        var xaml = File.ReadAllText(ViewPath);
        var numberOfTocButtons = Regex.Matches(xaml, "Classes=\"section-item\"").Count;
        Assert.Equal(1, numberOfTocButtons); // один шаблон, шесть пунктов из Sections

        Assert.Contains("Classes=\"section-underline\"", xaml);
        Assert.Contains("/Assets/Deck/horizontal.png", xaml);
        Assert.Contains("GuideTocUnderlineHeight", xaml);
        Assert.Contains("GuideTocUnderlineMargin", xaml);
        Assert.DoesNotContain("TextDecorations", xaml);
        Assert.Contains("TextBlock.section-title", xaml);
        Assert.Contains("DisplayFont", StyleSetter(
            XDocument.Parse(xaml), "TextBlock.section-title", "FontFamily"));
        Assert.Equal("{DynamicResource WashiInk}", StyleSetter(
            XDocument.Parse(xaml), "Border.section-underline", "Background"));
        Assert.Equal("0", StyleSetter(
            XDocument.Parse(xaml), "Border.section-underline", "Opacity"));
        Assert.Equal("0.92", StyleSetter(
            XDocument.Parse(xaml), "Border.section-underline.active, Button.section-item.active Border.section-underline", "Opacity"));
        Assert.Equal("0.55", StyleSetter(
            XDocument.Parse(xaml), "Button.section-item:focus-visible Border.section-underline", "Opacity"));
        Assert.Equal("1", StyleSetter(
            XDocument.Parse(xaml), "Button.section-item.active:focus-visible Border.section-underline", "Opacity"));

        // Fluent больше не подкрашивает ContentPresenter пункта оглавления ни в одном состоянии.
        foreach (var state in new[] { "", ":pointerover", ":pressed", ":focus", ":focus-visible", ":disabled" })
        {
            var selector = $"Button.section-item{state} /template/ ContentPresenter#PART_ContentPresenter";
            Assert.Equal("Transparent", StyleSetter(document, selector, "Background"));
            Assert.Equal("Transparent", StyleSetter(document, selector, "BorderBrush"));
        }
    }

    [Fact]
    public void ViewUsesCaveatAndLoraWithRealHudMetersAndActionIcons()
    {
        var xaml = File.ReadAllText(ViewPath);
        var document = XDocument.Parse(xaml);

        Assert.Contains("views:InkMeter", xaml);
        Assert.Contains("Gauge=\"{Binding Gauge}\"", xaml);
        Assert.Contains("Source=\"../BattleActionIcons.axaml\"", xaml);
        Assert.Contains("BattleIconConverter", xaml);
        Assert.Contains("BattleActionIcons", xaml);
        Assert.Contains("<PathIcon", xaml);
        Assert.Contains("GuideIconSize", xaml);
        var scrollBar = Elements(document, "ScrollBar").Single();
        Assert.Equal("GuideScrollBar", ElementName(scrollBar));
        Assert.Equal("guide-thin", Attribute(scrollBar, "Classes"));
        Assert.Equal("Vertical", Attribute(scrollBar, "Orientation"));
        Assert.Equal("Hidden", Attribute(
            Elements(document, "ScrollViewer").Single(viewer => ElementName(viewer) == "TopicScroll"),
            "VerticalScrollBarVisibility"));
        Assert.Contains("ScrollBar.guide-thin", xaml);
        Assert.Contains("<Track Name=\"PART_Track\"", xaml);
        Assert.Contains("<Thumb Name=\"PART_Thumb\"", xaml);

        var templates = Elements(document, "DataTemplate")
            .Select(template => template.Attributes()
                .FirstOrDefault(attribute => attribute.Name.LocalName == "DataType")?.Value)
            .Where(type => type is not null)!
            .ToArray();
        foreach (var expectedType in new[]
                 {
                     "GuideParagraph", "GuideSubheading", "GuideBulletList",
                     "GuideActionGroup", "GuideCycleDiagram", "GuidePhaseDiagram", "GuideResourceBoard",
                     "GuideForecastExample", "GuideReplayStrip", "GuideControlsTable",
                 })
        {
            Assert.Contains(templates, type => type!.EndsWith($":{expectedType}", StringComparison.Ordinal));
        }

        var styles = Elements(document, "Style").Select(e => Attribute(e, "Selector")).ToArray();
        Assert.Contains("TextBlock.guide-title", styles);
        Assert.Contains("TextBlock.section-title", styles);
        Assert.Contains("TextBlock.guide-section-title", styles);
        Assert.Contains("TextBlock.guide-body", styles);
        Assert.Contains("TextBlock.guide-action-name", styles);
        Assert.Contains("TextBlock.control-key", styles);

        var doc = XDocument.Parse(xaml);
        Assert.Contains("DisplayFont", StyleSetter(doc, "TextBlock.guide-title", "FontFamily"));
        Assert.Contains("DisplayFont", StyleSetter(doc, "TextBlock.guide-section-title", "FontFamily"));
        Assert.Contains("DisplayFont", StyleSetter(doc, "TextBlock.guide-subheading", "FontFamily"));
        Assert.Contains("UiFont", StyleSetter(doc, "TextBlock.guide-body", "FontFamily"));
        Assert.Contains("UiFont", StyleSetter(doc, "TextBlock.guide-meta", "FontFamily"));
        Assert.Contains("UiFont", StyleSetter(doc, "TextBlock.control-key", "FontFamily"));
        Assert.Contains("UiFont", StyleSetter(doc, "TextBlock.guide-action-name", "FontFamily"));
        Assert.Equal("SemiBold", StyleSetter(doc, "TextBlock.guide-action-name", "FontWeight"));
        Assert.Contains("UiFont", StyleSetter(doc, "TextBlock.resource-title", "FontFamily"));
        Assert.Contains("UiFont", StyleSetter(doc, "TextBlock.phase-desc", "FontFamily"));
        Assert.Equal("{DynamicResource GuideMetaFont}", StyleSetter(doc, "TextBlock.guide-meta", "FontSize"));
        Assert.Equal("{DynamicResource WashiInkSecondary}", StyleSetter(doc, "TextBlock.guide-meta", "Foreground"));
        Assert.Equal("{DynamicResource GuideMetaLineHeight}", StyleSetter(doc, "TextBlock.guide-meta", "LineHeight"));
        Assert.Contains("Spacing=\"{DynamicResource GuideActionSpacing}\"", xaml);
    }

    [Fact]
    public void AllGuideIconsExistInExistingBattleIconDictionaryAndNoNewBitmapAssetsAreCreated()
    {
        var iconsPath = Path.Combine(Root, "src", "Kageyomi.App", "Views", "BattleActionIcons.axaml");
        var iconsXaml = File.ReadAllText(iconsPath);
        var iconKeys = Regex.Matches(iconsXaml, "(?:x:Key|ns1:Key)=\"([^\"]+)\"")
            .Select(match => match.Groups[1].Value)
            .ToHashSet(StringComparer.Ordinal);
        Assert.Contains("BattleActionIcons", iconKeys);

        foreach (var action in AllActions())
            Assert.Contains(action.IconKey, iconKeys);

        // Никаких новых растровых файлов для схем/диаграмм в этом изменении.
        var screensDir = Path.Combine(Root, "src", "Kageyomi.App", "Views", "Screens");
        Assert.False(File.Exists(Path.Combine(screensDir, "HowToPlayView.axaml.png")));
        Assert.Empty(Directory.GetFiles(screensDir, "howto_*", SearchOption.AllDirectories));
        var viewXaml = File.ReadAllText(ViewPath);
        Assert.Equal(2, Regex.Matches(viewXaml, "<Image\\b").Count);
        Assert.Contains("ResultsAssets.Background", viewXaml);
        Assert.Contains("MatchSetupAssets.ButtonBack", viewXaml);
    }

    [Fact]
    public void CodeBehindPreservesKeyboardNavigationEscapeAndScrollReset()
    {
        var code = File.ReadAllText(CodePath);
        Assert.Contains("public event EventHandler<RoutedEventArgs>? BackRequested;", code);
        Assert.Contains("public void FocusInitial()", code);
        Assert.Contains("Key.Left or Key.Right", code);
        Assert.Contains("Key.Up or Key.Down", code);
        Assert.Contains("Key.Escape", code);
        Assert.Contains("RequestBack()", code);
        Assert.Contains("TopicScroll.Offset = default", code);
        Assert.Contains("model.Previous()", code);
        Assert.Contains("model.Next()", code);
        Assert.Contains("model.SelectSection", code);
        Assert.Contains("Classes.Set(\"active\", isActive)", code);
        Assert.Contains("ApplyMetrics(Bounds.Width, Bounds.Height)", code);
        Assert.Contains("SyncGuideScrollBar", code);
        Assert.Contains("GuideScrollBar.ValueChanged", code);
        Assert.DoesNotContain("PreviousSectionButton", code);
        Assert.DoesNotContain("NextSectionButton", code);
    }
}
