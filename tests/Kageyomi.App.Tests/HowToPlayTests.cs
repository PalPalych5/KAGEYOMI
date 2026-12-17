using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using Kageyomi.App.Models;
using Kageyomi.App.ViewModels;
using Xunit;

namespace Kageyomi.App.Tests;

/// <summary>
/// Модульные тесты экрана «Как играть»: контент, честность формулировок и
/// навигация ViewModel. Не требуют запуска Avalonia.
/// </summary>
public sealed class HowToPlayTests
{
    private static readonly string[] ExpectedSections =
    [
        "Основы",
        "Движение",
        "Атака и защита",
        "Ресурсы и продвинутые механики",
        "Прогноз и повтор",
        "Управление",
    ];

    private static string SectionText(string title)
    {
        var section = HowToPlayContent.Sections.Single(s => s.Title == title);
        return string.Join("\n", new[] { section.Title, section.Lead }
            .Concat(section.Entries.Select(entry => entry.Title + "\n" + entry.Text)));
    }

    private static string AllText() => string.Join("\n\n", HowToPlayContent.Sections.Select(AllText));

    private static string AllText(HowToPlaySection section) =>
        string.Join("\n", new[] { section.Title, section.Lead }
            .Concat(section.Entries.Select(entry => entry.Title + "\n" + entry.Text)));

    private static void ContainsFragment(string haystack, string fragment) =>
        Assert.Contains(fragment, haystack, StringComparison.OrdinalIgnoreCase);

    [Fact]
    public void ContentHasSixRequiredSectionsInOrder()
    {
        var sections = HowToPlayContent.Sections;

        Assert.Equal(ExpectedSections.Length, sections.Count);
        Assert.Equal(ExpectedSections, sections.Select(section => section.Title).ToArray());
    }

    [Fact]
    public void SectionNumbersMatchTheirOrderAndAutomationIdsAreStable()
    {
        var sections = HowToPlayContent.Sections;

        for (var index = 0; index < sections.Count; index++)
        {
            var expectedNumber = (index + 1).ToString("00");
            Assert.Equal(expectedNumber, sections[index].Number);
            Assert.Equal($"HowToPlaySection{expectedNumber}", sections[index].AutomationId);
        }

        Assert.Equal(sections.Count, sections.Select(section => section.AutomationId).Distinct().Count());
    }

    [Theory]
    [InlineData("ход")]
    [InlineData("кадр")]
    [InlineData("Startup")]
    [InlineData("Active")]
    [InlineData("Recovery")]
    [InlineData("прогноз")]
    [InlineData("DI")]
    [InlineData("Burst")]
    [InlineData("Free Cancel")]
    [InlineData("Air Options")]
    [InlineData("Super")]
    [InlineData("комбо")]
    [InlineData("кадровое преимущество")]
    [InlineData("тренировка")]
    [InlineData("повтор")]
    public void ContentMentionsEveryRequiredTerm(string term)
    {
        Assert.Contains(term, AllText(), StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void EachSectionHasALeadAndNonEmptyTopics()
    {
        foreach (var section in HowToPlayContent.Sections)
        {
            Assert.False(string.IsNullOrWhiteSpace(section.Title));
            Assert.False(string.IsNullOrWhiteSpace(section.Lead));
            Assert.True(section.Lead.Length >= 40, $"Вступление раздела «{section.Title}» слишком короткое.");
            Assert.NotEmpty(section.Entries);

            foreach (var entry in section.Entries)
            {
                Assert.False(string.IsNullOrWhiteSpace(entry.Title));
                Assert.False(string.IsNullOrWhiteSpace(entry.Text));
            }
        }
    }

    [Fact]
    public void SectionAndTopicTitlesAreUnique()
    {
        var sections = HowToPlayContent.Sections;

        Assert.Equal(sections.Count, sections.Select(section => section.Title).Distinct().Count());

        var allTopics = sections.SelectMany(section => section.Entries).ToList();
        Assert.Equal(allTopics.Count, allTopics.Select(entry => entry.Title).Distinct().Count());
        Assert.True(allTopics.Count >= 30, "Справочник должен покрывать основы, движение, бой, ресурсы, прогноз и управление.");
    }

    [Fact]
    public void EveryTopicIsFinishedReadableTextWithoutPlaceholders()
    {
        foreach (var entry in HowToPlayContent.Sections.SelectMany(section => section.Entries))
        {
            Assert.InRange(entry.Title.Length, 3, 60);
            Assert.InRange(entry.Text.Length, 60, 700);

            Assert.DoesNotContain('\n', entry.Title);
            Assert.DoesNotContain('\n', entry.Text);
            Assert.DoesNotContain("  ", entry.Text);
            Assert.DoesNotContain("TODO", entry.Text, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("TBD", entry.Text, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("lorem", entry.Text, StringComparison.OrdinalIgnoreCase);

            Assert.EndsWith(".", entry.Text.TrimEnd(), StringComparison.Ordinal);
        }
    }

    [Fact]
    public void BasicsExplainTurnFrameChoiceHandoffTrainingAndResult()
    {
        var text = SectionText("Основы");

        ContainsFragment(text, "ход");
        ContainsFragment(text, "кадр");
        ContainsFragment(text, "выбор");
        ContainsFragment(text, "перед");
        ContainsFragment(text, "тренировк");
        ContainsFragment(text, "результат");
        ContainsFragment(text, "Начать выбор");

        // Тренировка и результаты уже доступны из меню/после матча — контент должен это отражать.
        ContainsFragment(text, "доступна из главного меню");
        ContainsFragment(text, "Начать тренировку");
        ContainsFragment(text, "экран результатов");
        ContainsFragment(text, "Реванш");
        ContainsFragment(text, "равном здоровье");
        ContainsFragment(text, "Ничья по времени");
        ContainsFragment(text, "В фазе выбора");
    }

    [Fact]
    public void MovementSectionCoversEveryGddMovementAction()
    {
        var text = SectionText("Движение");

        foreach (var fragment in new[]
                 {
                     "Step", "шаг", "Dash", "рывок", "Jump", "прыжок", "Air Dash", "воздушный рывок",
                     "Wait", "ожидание", "гравитаци", "траектори", "Двойного прыжка нет",
                 })
        {
            ContainsFragment(text, fragment);
        }
    }

    [Fact]
    public void AttackAndDefenseSectionCoversAttacksBlocksParryClashAndGetup()
    {
        var text = SectionText("Атака и защита");

        foreach (var fragment in new[]
                 {
                     "Startup", "Active", "Recovery", "Hitbox", "Hurtbox",
                     "Quick Strike", "Heavy Strike", "Sweep", "Uppercut", "Air Strike", "Grab", "Energy Wave",
                     "Верхний блок", "Нижний блок", "Воздушный блок", "Blockstun",
                     "Dodge", "уклонение", "Parry", "парирование", "Clash", "Trade",
                     "Knockdown", "Getup", "Tech Roll", "подъём", "перекат",
                 })
        {
            ContainsFragment(text, fragment);
        }

        // Подсечка, апперкот и захват — именно те правила, что заданы GDD.
        ContainsFragment(text, "нижний блок");
        ContainsFragment(text, "обходящая обычный блок");
    }

    [Fact]
    public void AdvancedSectionCoversDiBurstFreeCancelAirOptionsSuperComboAndFrameAdvantage()
    {
        var text = SectionText("Ресурсы и продвинутые механики");

        foreach (var fragment in new[]
                 {
                     "DI", "Directional Influence", "восемь направлений", "Hitstun",
                     "Burst", "Всплеск", "Knockdown", "шкала Burst",
                     "Free Cancel", "Отмена", "до двух зарядов", "Продолжить", "Hit Cancel",
                     "Air Options", "Воздух", "один воздушный рывок", "приземлен",
                     "Super", "Energy Wave", "0 до 100",
                     "Комбо", "комбо", "proration",
                     "Кадровое преимущество", "Frame Advantage",
                 })
        {
            ContainsFragment(text, fragment);
        }
    }

    [Fact]
    public void ControlsSectionListsOnlyRealControlsVerifiedInTheApp()
    {
        var text = SectionText("Управление");

        foreach (var fragment in new[]
                 {
                     "Мышь", "Tab", "Shift+Tab", "Enter", "Пробел", "Подтвердить",
                     "B — Всплеск", "доступен", "недоступен",
                     "Esc", "пауза", "Home", "перетаскивание", "колесо мыши",
                     "Центрировать камеру", "Начать выбор",
                 })
        {
            ContainsFragment(text, fragment);
        }
    }

    [Fact]
    public void PredictionAndReplayDescribeGddAndDoNotClaimButtonsAlreadyWork()
    {
        var text = SectionText("Прогноз и повтор");

        // Что это по GDD.
        ContainsFragment(text, "копии текущего состояния");
        ContainsFragment(text, "тем же движком");
        ContainsFragment(text, "без перебора всего дерева ходов");
        ContainsFragment(text, "не раскрывает скрытую команду");
        ContainsFragment(text, "непрерывно");
        ContainsFragment(text, "без остановок");
        ContainsFragment(text, "60 игровым кадрам");
        ContainsFragment(text, "0,5×");
        ContainsFragment(text, "1×");
        ContainsFragment(text, "2×");
        ContainsFragment(text, "фактической истории");
        ContainsFragment(text, "не пересчитывает столкновения заново");

        // Честный статус: подсистемы подключаются отдельно, кнопок ещё нет.
        ContainsFragment(text, "отдельно");
        ContainsFragment(text, "ещё не подключены");
        ContainsFragment(text, "кнопок для них");
        ContainsFragment(text, "нет");
        ContainsFragment(text, "Экран результатов подключён");

        foreach (var falseClaim in new[]
                 {
                     "уже работает", "уже работают", "уже подключен", "уже подключены",
                     "кнопка «Прогноз»", "кнопка «Повтор»", "нажмите «Повтор»", "нажмите «Прогноз»",
                     "запустите повтор", "включите прогноз", "доступен повтор", "доступен прогноз",
                 })
        {
            Assert.DoesNotContain(falseClaim, AllText(), StringComparison.OrdinalIgnoreCase);
        }
    }

    [Fact]
    public void ContentExplainsUnavailableReasonsAndPartialCoreWiring()
    {
        var allText = AllText();

        ContainsFragment(allText, "показывает причину");
        ContainsFragment(allText, "Недоступное действие");
        ContainsFragment(allText, "ещё подключается к ядру");
        ContainsFragment(allText, "не всё описанное уже доступно в бою");

        Assert.False(string.IsNullOrWhiteSpace(HowToPlayContent.HonestyNote));
        ContainsFragment(HowToPlayContent.HonestyNote, "причину");
        ContainsFragment(HowToPlayContent.HonestyNote, "ядру");
        ContainsFragment(HowToPlayContent.HonestyNote, "Недоступные действия");
    }

    [Fact]
    public void ViewModelStartsAtFirstSectionWithConsistentFlags()
    {
        var model = new HowToPlayViewModel();

        Assert.Equal(HowToPlayContent.Sections.Count, model.Sections.Count);
        Assert.Equal(HowToPlayContent.Sections.Count, model.SectionCount);
        Assert.Equal(0, model.SelectedIndex);
        Assert.Same(model.Sections[0], model.SelectedSection);
        Assert.False(model.CanGoPrevious);
        Assert.True(model.CanGoNext);
        Assert.Equal("Раздел 1 из 6", model.ProgressLabel);
        Assert.IsAssignableFrom<INotifyPropertyChanged>(model);
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(6)]
    [InlineData(100)]
    public void ConstructorRejectsOutOfRangeStartingSection(int index)
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new HowToPlayViewModel(index));
    }

    [Fact]
    public void NextWalksAllSectionsAndPreviousWalksBack()
    {
        var model = new HowToPlayViewModel();
        var count = model.SectionCount;

        for (var expected = 1; expected < count; expected++)
        {
            model.Next();

            Assert.Equal(expected, model.SelectedIndex);
            Assert.Same(model.Sections[expected], model.SelectedSection);
            Assert.True(model.CanGoPrevious);
            Assert.Equal(expected < count - 1, model.CanGoNext);
            Assert.Equal($"Раздел {expected + 1} из {count}", model.ProgressLabel);
        }

        model.Next();
        Assert.Equal(count - 1, model.SelectedIndex);

        for (var expected = count - 2; expected >= 0; expected--)
        {
            model.Previous();

            Assert.Equal(expected, model.SelectedIndex);
            Assert.Same(model.Sections[expected], model.SelectedSection);
            Assert.Equal(expected > 0, model.CanGoPrevious);
            Assert.True(model.CanGoNext);
        }

        model.Previous();
        Assert.Equal(0, model.SelectedIndex);
    }

    [Fact]
    public void PreviousAtFirstSectionIsNoOpAndDoesNotNotify()
    {
        var model = new HowToPlayViewModel();
        var changed = new List<string?>();
        model.PropertyChanged += (_, args) => changed.Add(args.PropertyName);

        model.Previous();

        Assert.Equal(0, model.SelectedIndex);
        Assert.False(model.CanGoPrevious);
        Assert.Empty(changed);
    }

    [Fact]
    public void NextAtLastSectionIsNoOpAndDoesNotNotify()
    {
        var model = new HowToPlayViewModel(HowToPlayContent.Sections.Count - 1);
        var changed = new List<string?>();
        model.PropertyChanged += (_, args) => changed.Add(args.PropertyName);

        model.Next();

        Assert.Equal(model.SectionCount - 1, model.SelectedIndex);
        Assert.False(model.CanGoNext);
        Assert.Empty(changed);
    }

    [Fact]
    public void SelectSectionUpdatesStateAndRaisesDerivedNotifications()
    {
        var model = new HowToPlayViewModel();
        var changed = new List<string?>();
        model.PropertyChanged += (_, args) => changed.Add(args.PropertyName);

        model.SelectSection(2);

        Assert.Equal(2, model.SelectedIndex);
        Assert.Same(model.Sections[2], model.SelectedSection);
        Assert.True(model.CanGoPrevious);
        Assert.True(model.CanGoNext);
        Assert.Equal("Раздел 3 из 6", model.ProgressLabel);
        Assert.Equal(
            new[]
            {
                nameof(HowToPlayViewModel.SelectedIndex),
                nameof(HowToPlayViewModel.SelectedSection),
                nameof(HowToPlayViewModel.CanGoPrevious),
                nameof(HowToPlayViewModel.CanGoNext),
                nameof(HowToPlayViewModel.ProgressLabel),
            },
            changed);

        // Повторный выбор того же раздела ничего не меняет и не уведомляет.
        changed.Clear();
        model.SelectSection(2);
        model.SelectedIndex = 2;
        Assert.Empty(changed);
    }

    [Fact]
    public void SelectedIndexSetterUsesTheSameTransitionPathAsSelectSection()
    {
        var model = new HowToPlayViewModel();
        var changed = new List<string?>();
        model.PropertyChanged += (_, args) => changed.Add(args.PropertyName);

        model.SelectedIndex = 4;

        Assert.Equal(4, model.SelectedIndex);
        Assert.Same(model.Sections[4], model.SelectedSection);
        Assert.Equal("Раздел 5 из 6", model.ProgressLabel);
        Assert.Contains(nameof(HowToPlayViewModel.SelectedIndex), changed);
        Assert.Contains(nameof(HowToPlayViewModel.SelectedSection), changed);
        Assert.Contains(nameof(HowToPlayViewModel.ProgressLabel), changed);

        Assert.Throws<ArgumentOutOfRangeException>(() => model.SelectedIndex = model.SectionCount);
        Assert.Equal(4, model.SelectedIndex);
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(6)]
    [InlineData(1000)]
    public void SelectSectionRejectsInvalidIndexAndKeepsSelection(int invalidIndex)
    {
        var model = new HowToPlayViewModel();
        model.SelectSection(1);
        var changed = new List<string?>();
        model.PropertyChanged += (_, args) => changed.Add(args.PropertyName);

        Assert.Throws<ArgumentOutOfRangeException>(() => model.SelectSection(invalidIndex));

        Assert.Equal(1, model.SelectedIndex);
        Assert.Empty(changed);
    }

    [Fact]
    public void SelectSectionByInstanceMatchesContentAndRejectsForeignSections()
    {
        var model = new HowToPlayViewModel();

        model.SelectSection(model.Sections[3]);

        Assert.Equal(3, model.SelectedIndex);
        Assert.Same(model.Sections[3], model.SelectedSection);

        Assert.Throws<ArgumentNullException>(() => model.SelectSection((HowToPlaySection)null!));

        var foreign = new HowToPlaySection("99", "Чужой раздел", "Не из справочника.", []);
        Assert.Throws<ArgumentException>(() => model.SelectSection(foreign));
        Assert.Equal(3, model.SelectedIndex);
    }

    [Fact]
    public void ProgressLabelAndBoundaryFlagsStayCorrectAtLastSection()
    {
        var model = new HowToPlayViewModel();
        var notifications = 0;
        model.PropertyChanged += (_, _) => notifications++;

        model.SelectSection(model.SectionCount - 1);

        Assert.Equal("Раздел 6 из 6", model.ProgressLabel);
        Assert.True(model.CanGoPrevious);
        Assert.False(model.CanGoNext);
        Assert.Equal(5, notifications);

        notifications = 0;
        model.Next();
        model.SelectSection(model.SectionCount - 1);
        Assert.Equal(0, notifications);
    }

    [Fact]
    public void SectionLeadsAndContentUseOnlyRussianTypographyAndNoBrokenArrowGlyphs()
    {
        var allText = AllText();

        // Стрелки заменены словами: шрифт Lora может не содержать символы стрелок.
        Assert.DoesNotContain('←', allText);
        Assert.DoesNotContain('→', allText);
        Assert.DoesNotContain('↑', allText);
        Assert.DoesNotContain('↓', allText);

        foreach (var section in HowToPlayContent.Sections)
        {
            Assert.DoesNotContain("  ", section.Lead);
            Assert.EndsWith(".", section.Lead.TrimEnd(), StringComparison.Ordinal);
        }
    }
}
