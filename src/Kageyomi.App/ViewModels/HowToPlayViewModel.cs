using System;
using System.Collections.Generic;
using Kageyomi.App.Models;
using ReactiveUI;

namespace Kageyomi.App.ViewModels;

/// <summary>
/// Состояние экрана «Как играть»: разделы справочника, выбранный раздел и
/// переходы между разделами. Никакой зависимости от Avalonia, поэтому API
/// удобно использовать в модульных тестах.
/// </summary>
public sealed class HowToPlayViewModel : ReactiveObject
{
    private int _selectedIndex;

    public HowToPlayViewModel() : this(0)
    {
    }

    public HowToPlayViewModel(int initialSectionIndex)
    {
        Sections = HowToPlayContent.Sections;
        if (initialSectionIndex < 0 || initialSectionIndex >= Sections.Count)
            throw new ArgumentOutOfRangeException(nameof(initialSectionIndex));

        _selectedIndex = initialSectionIndex;
    }

    /// <summary>Все разделы справочника в порядке отображения.</summary>
    public IReadOnlyList<HowToPlaySection> Sections { get; }

    public int SectionCount => Sections.Count;

    /// <summary>Индекс выбранного раздела. Установка эквивалентна <see cref="SelectSection(int)"/>.</summary>
    public int SelectedIndex
    {
        get => _selectedIndex;
        set => SelectSection(value);
    }

    /// <summary>Текущий раздел. Меняется вместе с <see cref="SelectedIndex"/>.</summary>
    public HowToPlaySection SelectedSection => Sections[_selectedIndex];

    public bool CanGoPrevious => _selectedIndex > 0;

    public bool CanGoNext => _selectedIndex < Sections.Count - 1;

    /// <summary>Единственный заголовок открытого раздела: номер и название.</summary>
    public string SelectedSectionHeading => SelectedSection.Heading;

    /// <summary>Перейти к предыдущему разделу. На первом разделе — без изменений.</summary>
    public void Previous()
    {
        if (CanGoPrevious)
            SelectSection(_selectedIndex - 1);
    }

    /// <summary>Перейти к следующему разделу. На последнем разделе — без изменений.</summary>
    public void Next()
    {
        if (CanGoNext)
            SelectSection(_selectedIndex + 1);
    }

    /// <summary>Выбрать раздел по индексу. Недопустимый индекс — исключение.</summary>
    public void SelectSection(int index)
    {
        if (index < 0 || index >= Sections.Count)
            throw new ArgumentOutOfRangeException(nameof(index), index,
                $"Индекс раздела должен быть в диапазоне 0..{Sections.Count - 1}.");

        if (index == _selectedIndex)
            return;

        this.RaiseAndSetIfChanged(ref _selectedIndex, index, nameof(SelectedIndex));
        this.RaisePropertyChanged(nameof(SelectedSection));
        this.RaisePropertyChanged(nameof(SelectedSectionHeading));
        this.RaisePropertyChanged(nameof(CanGoPrevious));
        this.RaisePropertyChanged(nameof(CanGoNext));
    }

    /// <summary>Выбрать раздел по экземпляру из <see cref="Sections"/>.</summary>
    public void SelectSection(HowToPlaySection section)
    {
        ArgumentNullException.ThrowIfNull(section);

        for (var index = 0; index < Sections.Count; index++)
        {
            if (ReferenceEquals(Sections[index], section) || Sections[index].Equals(section))
            {
                SelectSection(index);
                return;
            }
        }

        throw new ArgumentException("Раздел не принадлежит справочнику.", nameof(section));
    }
}
