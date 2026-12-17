using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Kageyomi.App.Models;
using Kageyomi.App.ViewModels;
using Kageyomi.App.Views.Ui;

namespace Kageyomi.App.Views.Screens;

public partial class HowToPlayView : UserControl
{
    private const string KeyboardFocusClass = "keyboard-focus";

    private readonly HashSet<Button> _keyboardFocusTracked = [];
    private HowToPlayViewModel? _viewModel;

    public HowToPlayView()
    {
        InitializeComponent();

        // Клавиатурный фокус показываем явно (кистевой мазок / подчёркивание / рамка),
        // не полагаясь только на :focus-visible: мышь фокус не подсвечивает.
        EnsureKeyboardFocusClass(BackFromHowToPlay, "highlighted");
        EnsureKeyboardFocusClass(PreviousSectionButton, "highlighted");
        EnsureKeyboardFocusClass(NextSectionButton, "highlighted");

        // Основная кнопка «Назад»: тот же пропорциональный мазок, что и у основных кнопок MainWindow.
        WashiStroke.AttachToButton(
            BackFromHowToPlay,
            height: 56.0,
            widthFactor: 1.5,
            minHorizontalPadding: 64.0,
            maxHorizontalPadding: 150.0,
            rightShiftFraction: 0.045,
            verticalOffset: 4.0);

        DataContextChanged += (_, _) => AttachViewModel();
        AttachedToVisualTree += (_, _) =>
        {
            AttachViewModel();
            SyncSectionState();
            Dispatcher.UIThread.Post(() =>
            {
                SyncSectionState();
                if (DataContext is HowToPlayViewModel) ResetTopicScroll();
            }, DispatcherPriority.Loaded);
        };
        DetachedFromVisualTree += (_, _) => DetachViewModel();

        // Кнопки разделов создаются ItemsControl'ом при первой компоновке; после их
        // появления один раз расставляем активный класс и больше не слушаем LayoutUpdated.
        SectionList.LayoutUpdated += OnSectionListLayoutUpdated;
    }

    /// <summary>Запрос возврата в главное меню: кнопка «Назад» или Esc.</summary>
    public event EventHandler<RoutedEventArgs>? BackRequested;

    /// <summary>
    /// Ставит клавиатурный фокус на выбранный раздел (изначально — на первый).
    /// Если кнопки разделов ещё не созданы, повторяет попытку после загрузки.
    /// </summary>
    public void FocusInitial()
    {
        AttachViewModel();
        var index = _viewModel?.SelectedIndex ?? 0;
        if (FocusSectionButton(index))
            return;

        Dispatcher.UIThread.Post(() =>
        {
            var current = _viewModel?.SelectedIndex ?? 0;
            if (FocusSectionButton(current))
                return;

            BackFromHowToPlay.Focus(NavigationMethod.Tab);
        }, DispatcherPriority.Loaded);
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        if (!e.Handled && e.Key == Key.Escape)
        {
            e.Handled = true;
            RequestBack();
            return;
        }

        if (!e.Handled && DataContext is HowToPlayViewModel model && e.KeyModifiers == KeyModifiers.None)
        {
            var focused = TopLevel.GetTopLevel(this)?.FocusManager?.GetFocusedElement() as Control;
            var sectionButtons = GetSectionButtons();
            var focusedSection = focused is not null ? Array.IndexOf(sectionButtons, focused) : -1;

            // Стрелки влево/вправо переключают разделы, не забирая фокус у кнопок,
            // если фокус не находится в списке разделов. На границах ввод просто гасится.
            if (e.Key is Key.Left or Key.Right)
            {
                var goPrevious = e.Key == Key.Left;
                if (goPrevious ? model.CanGoPrevious : model.CanGoNext)
                {
                    if (goPrevious) model.Previous();
                    else model.Next();

                    if (focusedSection >= 0)
                    {
                        FocusSectionButton(model.SelectedIndex, NavigationMethod.Directional);
                    }
                    else if (ReferenceEquals(focused, PreviousSectionButton) && !model.CanGoPrevious)
                    {
                        // На первом разделе кнопка «Предыдущий» становится недоступной —
                        // не оставляем фокус на заблокированной кнопке.
                        NextSectionButton.Focus(NavigationMethod.Directional);
                    }
                    else if (ReferenceEquals(focused, NextSectionButton) && !model.CanGoNext)
                    {
                        PreviousSectionButton.Focus(NavigationMethod.Directional);
                    }
                }

                e.Handled = true;
                return;
            }

            // В вертикальном списке разделов вверх/вниз ведут по разделам так же, как клик.
            if (focusedSection >= 0 && e.Key is Key.Up or Key.Down)
            {
                var delta = e.Key == Key.Down ? 1 : -1;
                var target = Math.Clamp(focusedSection + delta, 0, model.SectionCount - 1);
                if (target != model.SelectedIndex)
                {
                    model.SelectSection(target);
                    FocusSectionButton(target, NavigationMethod.Directional);
                }

                e.Handled = true;
                return;
            }
        }

        base.OnKeyDown(e);
    }

    private void OnSectionListLayoutUpdated(object? sender, EventArgs e)
    {
        if (SyncSectionState())
            SectionList.LayoutUpdated -= OnSectionListLayoutUpdated;
    }

    private void OnSectionClick(object? sender, RoutedEventArgs e)
    {
        if (sender is Button { DataContext: HowToPlaySection section } && DataContext is HowToPlayViewModel model)
            model.SelectSection(section);
    }

    private void OnPreviousSection(object? sender, RoutedEventArgs e)
    {
        if (DataContext is not HowToPlayViewModel model)
            return;

        model.Previous();
        if (!model.CanGoPrevious)
            NextSectionButton.Focus(NavigationMethod.Tab);
    }

    private void OnNextSection(object? sender, RoutedEventArgs e)
    {
        if (DataContext is not HowToPlayViewModel model)
            return;

        model.Next();
        if (!model.CanGoNext)
            PreviousSectionButton.Focus(NavigationMethod.Tab);
    }

    private void OnBack(object? sender, RoutedEventArgs e) => RequestBack();

    private void RequestBack() => BackRequested?.Invoke(this, new RoutedEventArgs());

    private void AttachViewModel()
    {
        if (_viewModel is not null)
            _viewModel.PropertyChanged -= OnViewModelPropertyChanged;

        _viewModel = DataContext as HowToPlayViewModel;

        if (_viewModel is not null)
            _viewModel.PropertyChanged += OnViewModelPropertyChanged;

        SyncSectionState();
        ResetTopicScroll();
    }

    /// <summary>
    /// View создаётся заново при каждом входе в раздел, а ViewModel живёт весь сеанс.
    /// При уходе с экрана обязательно снимаем подписку, иначе ViewModel удерживает
    /// предыдущее визуальное дерево до закрытия приложения.
    /// </summary>
    private void DetachViewModel()
    {
        if (_viewModel is not null)
            _viewModel.PropertyChanged -= OnViewModelPropertyChanged;
        _viewModel = null;
    }

    private void OnViewModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is not (nameof(HowToPlayViewModel.SelectedIndex) or nameof(HowToPlayViewModel.SelectedSection)))
            return;

        SyncSectionState();
        ResetTopicScroll();
    }

    /// <summary>
    /// Переносит выбор из ViewModel на кнопки разделов (класс active) и в подсказку
    /// для средств автоматизации. Возвращает true, когда все кнопки уже созданы.
    /// </summary>
    private bool SyncSectionState()
    {
        var buttons = GetSectionButtons();
        var model = DataContext as HowToPlayViewModel;
        if (buttons.Length == 0)
            return false;

        for (var index = 0; index < buttons.Length; index++)
        {
            var isActive = model is not null && index == model.SelectedIndex;
            buttons[index].Classes.Set("active", isActive);
            AutomationProperties.SetHelpText(buttons[index], isActive ? "Текущий раздел" : "Открыть раздел");
            EnsureKeyboardFocusClass(buttons[index], KeyboardFocusClass);
        }

        return model is null || buttons.Length == model.SectionCount;
    }

    private Button[] GetSectionButtons() =>
        SectionList.GetVisualDescendants().OfType<Button>().ToArray();

    /// <summary>
    /// Добавляет кнопке класс, который включается только при фокусе с клавиатуры
    /// (Tab или стрелки) и снимается при потере фокуса. Мышиный фокус класс не получает.
    /// </summary>
    private void EnsureKeyboardFocusClass(Button button, string className)
    {
        if (!_keyboardFocusTracked.Add(button))
            return;

        button.GotFocus += (_, args) =>
        {
            if (args.NavigationMethod is NavigationMethod.Tab or NavigationMethod.Directional)
                button.Classes.Set(className, true);
        };
        button.LostFocus += (_, _) => button.Classes.Set(className, false);
    }

    private bool FocusSectionButton(int index, NavigationMethod method = NavigationMethod.Tab)
    {
        var buttons = GetSectionButtons();
        return index >= 0 && index < buttons.Length && buttons[index].Focus(method);
    }

    private void ResetTopicScroll()
    {
        TopicScroll.Offset = default;

        // Сброс после того, как привязка SelectedSection обновит содержимое ScrollViewer.
        Dispatcher.UIThread.Post(() => TopicScroll.Offset = default, DispatcherPriority.Loaded);
    }
}
