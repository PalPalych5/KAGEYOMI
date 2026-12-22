using System;
using System.ComponentModel;
using System.Globalization;
using System.Linq;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Kageyomi.App.Audio;
using Kageyomi.App.Models;
using Kageyomi.App.ViewModels;
using Kageyomi.App.Views.Ui;

namespace Kageyomi.App.Views.Screens;

public partial class HowToPlayView : UserControl
{
    private readonly SmoothScrollController _smoothScroll;
    private readonly UiMotion.TransitionTokenSource _sectionRevealTokens = new();
    private HowToPlayViewModel? _viewModel;
    private bool _syncingScrollBar;

    public HowToPlayView()
    {
        InitializeComponent();
        _smoothScroll = new SmoothScrollController(TopicScroll, "Scroll:Guide");

        // До первого SizeChanged ресурсы размеров уже заданы широкой контрольной точкой,
        // чтобы шаблоны блоков и шрифты не успели отрисоваться с нулевыми значениями.
        ApplyMetrics(1920, 1080);

        DataContextChanged += (_, _) => AttachViewModel();
        AttachedToVisualTree += (_, _) =>
        {
            ApplyMetrics(Bounds.Width, Bounds.Height);
            AttachViewModel();
            SyncSectionState();
            Dispatcher.UIThread.Post(() =>
            {
                ApplyMetrics(Bounds.Width, Bounds.Height);
                SyncSectionState();
                if (DataContext is HowToPlayViewModel) ResetTopicScroll();
            }, DispatcherPriority.Loaded);
        };
        DetachedFromVisualTree += (_, _) => DetachViewModel();
        SizeChanged += (_, args) => ApplyMetrics(args.NewSize.Width, args.NewSize.Height);
        TopicScroll.ScrollChanged += (_, _) => SyncGuideScrollBar();
        GuideScrollBar.ValueChanged += OnGuideScrollBarValueChanged;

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

            BackButton.Focus(NavigationMethod.Tab);
        }, DispatcherPriority.Loaded);
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        if (!e.Handled && e.Key == Key.Escape)
        {
            UiAudio.Request(this, AudioUiCue.Back);
            e.Handled = true;
            RequestBack();
            return;
        }

        if (!e.Handled && DataContext is HowToPlayViewModel model && e.KeyModifiers == KeyModifiers.None)
        {
            var focused = TopLevel.GetTopLevel(this)?.FocusManager?.GetFocusedElement() as Control;
            var sectionButtons = GetSectionButtons();
            var focusedSection = focused is not null ? Array.IndexOf(sectionButtons, focused) : -1;

            // Стрелки влево/вправо переключают разделы. Если фокус был на
            // оглавлении, он следует за новым активным пунктом; на границах
            // ввод гасится, чтобы не уводить фокус за пределы экрана.
            if (e.Key is Key.Left or Key.Right)
            {
                var goPrevious = e.Key == Key.Left;
                if (goPrevious ? model.CanGoPrevious : model.CanGoNext)
                {
                    UiAudio.Request(this, AudioUiCue.Click);
                    if (goPrevious) model.Previous();
                    else model.Next();

                    if (focusedSection >= 0)
                        FocusSectionButton(model.SelectedIndex, NavigationMethod.Directional);
                }

                e.Handled = true;
                return;
            }

            // Вертикальное оглавление: стрелки вверх/вниз ведут по разделам так же, как клик.
            if (focusedSection >= 0 && e.Key is Key.Up or Key.Down)
            {
                var delta = e.Key == Key.Down ? 1 : -1;
                var target = Math.Clamp(focusedSection + delta, 0, model.SectionCount - 1);
                if (target != model.SelectedIndex)
                {
                    UiAudio.Request(this, AudioUiCue.Click);
                    model.SelectSection(target);
                }
                FocusSectionButton(target, NavigationMethod.Directional);
                e.Handled = true;
                return;
            }

            // Клавиатурная прокрутка длинного раздела (стандартные клавиши чтения).
            if (e.Key is Key.PageDown or Key.PageUp or Key.Home or Key.End)
            {
                var maximum = Math.Max(0, TopicScroll.Extent.Height - TopicScroll.Viewport.Height);
                var page = Math.Max(1, TopicScroll.Viewport.Height * 0.85);
                var target = e.Key switch
                {
                    Key.PageDown => Math.Min(maximum, TopicScroll.Offset.Y + page),
                    Key.PageUp => Math.Max(0, TopicScroll.Offset.Y - page),
                    Key.Home => 0,
                    _ => maximum
                };
                if (Math.Abs(TopicScroll.Offset.Y - target) > 0.01)
                    _smoothScroll.AnimateTo(target);
                e.Handled = true;
                return;
            }
        }

        base.OnKeyDown(e);
    }

    private void ApplyMetrics(double width, double height)
    {
        if (width <= 0 || height <= 0)
            return;

        var m = HowToPlayLayout.Compute(width, height);
        double compactLineHeight = Math.Round(m.DiagramDescFont * 1.38, 2, MidpointRounding.AwayFromZero);
        double tocLineHeight = Math.Round(m.TocTitleFont * 1.06, 2, MidpointRounding.AwayFromZero);
        double metaLineHeight = Math.Round(m.MetaFont * 1.42, 2, MidpointRounding.AwayFromZero);

        Resources["GuideTitleFont"] = m.TitleFont;
        Resources["GuideTitleLineHeight"] = m.TitleLineHeight;
        Resources["GuideTocTitleFont"] = m.TocTitleFont;
        Resources["GuideTocLineHeight"] = tocLineHeight;
        Resources["GuideSectionTitleFont"] = m.SectionTitleFont;
        Resources["GuideSectionTitleLineHeight"] = m.SectionTitleLineHeight;
        Resources["GuideLeadFont"] = m.LeadFont;
        Resources["GuideLeadLineHeight"] = m.LeadLineHeight;
        Resources["GuideSubheadingFont"] = m.SubheadingFont;
        Resources["GuideGroupHeadingFont"] = m.GroupHeadingFont;
        Resources["GuideCycleTitleFont"] = m.CycleTitleFont;
        Resources["GuideBodyFont"] = m.BodyFont;
        Resources["GuideBodyLineHeight"] = m.BodyLineHeight;
        Resources["GuideActionNameFont"] = m.ActionNameFont;
        Resources["GuideMetaFont"] = m.MetaFont;
        Resources["GuideMetaLineHeight"] = metaLineHeight;
        Resources["GuideDiagramLabelFont"] = m.DiagramLabelFont;
        Resources["GuideDiagramDescFont"] = m.DiagramDescFont;
        Resources["GuideResourceTitleFont"] = m.ResourceTitleFont;
        Resources["GuideControlKeyFont"] = m.ControlKeyFont;
        Resources["GuideSmallFont"] = m.SmallFont;
        Resources["GuideCaptionFont"] = m.CaptionFont;
        Resources["GuideIconSize"] = m.IconSize;
        Resources["GuideIconGap"] = Math.Round(m.IconSize * 0.42, 1, MidpointRounding.AwayFromZero);
        Resources["GuideCompactLineHeight"] = compactLineHeight;
        Resources["GuideResourcePanelWidth"] = Math.Clamp(width * 0.11, 148.0, 215.0);

        Resources["GuideTocMargin"] = new Thickness(0, m.TocTopGap, 0, Math.Round(m.BlockGap * 0.6, 1));
        Resources["GuideTocPadding"] = new Thickness(0, m.TocItemPaddingVertical, 0, m.TocItemPaddingVertical + 1);
        Resources["GuideTocUnderlineHeight"] = Math.Round(Math.Clamp(m.TocTitleFont * 0.12, 4.0, 5.5), 1);
        Resources["GuideTocUnderlineMargin"] = new Thickness(
            -Math.Round(m.TocTitleFont * 0.12, 1),
            -Math.Round(m.TocTitleFont * 0.02, 1),
            -Math.Round(m.TocTitleFont * 0.16, 1),
            0);
        Resources["GuideLeadMargin"] = new Thickness(0, Math.Round(m.BlockGap * 0.08, 1), 0, 0);
        Resources["GuideActionSpacing"] = Math.Round(m.BlockGap * 0.24, 1);
        Resources["GuideContentMargin"] = new Thickness(0, m.ContentTopInset, m.ContentPaddingRight, m.BlockGap);
        Resources["GuideBlocksMargin"] = new Thickness(0, Math.Round(m.BlockGap * 1.15, 1), 0, 0);
        Resources["GuideParagraphMargin"] = new Thickness(0, 0, 0, m.BlockGap);
        Resources["GuideSubheadingMargin"] = new Thickness(
            0,
            Math.Round(m.BlockGap * 0.75, 1),
            0,
            Math.Round(m.BlockGap * 0.48, 1));
        Resources["GuideListMargin"] = new Thickness(0, 0, 0, Math.Round(m.BlockGap * 0.6, 1));
        Resources["GuideBulletMargin"] = new Thickness(0, 0, 0, m.BulletGap);
        Resources["GuideBulletDotMargin"] = new Thickness(0, Math.Round((m.BodyLineHeight - 4) / 2, 1), 0, 0);
        Resources["GuideActionGroupMargin"] = new Thickness(0, 0, 0, Math.Round(m.BlockGap * 0.35, 1));
        Resources["GuideActionRowMargin"] = new Thickness(0, 0, 0, m.ActionGap);
        Resources["GuideDiagramMargin"] = new Thickness(0, 0, 0, Math.Round(m.BlockGap * 0.9, 1));
        Resources["GuideCycleBodyMargin"] = new Thickness(
            0,
            Math.Round(m.BlockGap * 0.75, 1),
            0,
            0);
        Resources["GuidePhaseBodyMargin"] = new Thickness(
            0,
            Math.Round(m.BlockGap * 0.65, 1),
            0,
            Math.Round(m.BlockGap * 0.55, 1));
        Resources["GuideHintMargin"] = new Thickness(0, Math.Round(m.BlockGap * 0.45, 1), 0, 0);
        Resources["GuideResourceRowMargin"] = new Thickness(0, 0, 0, Math.Round(m.BlockGap * 0.8, 1));
        Resources["GuideFootnoteMargin"] = new Thickness(0, Math.Round(m.BlockGap * 0.55, 1), 0, 0);
        Resources["GuideTableRowPadding"] = new Thickness(
            0,
            Math.Round(m.BlockGap * 0.34, 1),
            0,
            Math.Round(m.BlockGap * 0.36, 1));
        Resources["GuideReplayMarksMargin"] = new Thickness(0, 4, 0, Math.Round(m.BlockGap * 0.65, 1));
        Resources["GuideReplayTextMargin"] = new Thickness(0, Math.Round(m.BlockGap * 0.25, 1), 0, 0);
        Resources["GuideControlGroupMargin"] = new Thickness(0, 0, 0, Math.Round(m.BlockGap * 0.8, 1));

        GuideLayout.Margin = new Thickness(m.HorizontalMargin, m.TopMargin, m.HorizontalMargin, m.BottomMargin);
        GuideLayout.ColumnDefinitions = new ColumnDefinitions(string.Create(
            CultureInfo.InvariantCulture,
            $"{m.SidebarWidth:0.##},{m.GutterWidth:0.##},*"));
        GuideDivider.Margin = new Thickness(0, m.DividerTop, 0, m.DividerBottom);

        BackButton.Width = m.BackWidth;
        BackButton.Height = m.BackHeight;
        BackButtonSurface.Width = m.BackBrushWidth;
        BackButtonSurface.Height = m.BackBrushHeight;
        BackWash.Width = Math.Round(m.BackBrushWidth * 0.94, 1);
        BackWash.Height = Math.Round(m.BackBrushHeight * 0.88, 1);
        BackLabel.FontSize = m.BackFont;
        // Caveat сильнее уходит вниз выносными элементами: слегка приподнимаем
        // подпись, чтобы буква «з» не касалась нижнего края мазка.
        BackLabel.RenderTransform = new TranslateTransform(0, -Math.Round(m.BackFont * 0.086, 1));

        Dispatcher.UIThread.Post(SyncGuideScrollBar, DispatcherPriority.Loaded);
    }

    private void SyncGuideScrollBar()
    {
        if (GuideScrollBar is null || TopicScroll is null)
            return;

        double viewport = Math.Max(0, TopicScroll.Viewport.Height);
        double maximum = Math.Max(0, TopicScroll.Extent.Height - viewport);

        _syncingScrollBar = true;
        try
        {
            GuideScrollBar.Minimum = 0;
            GuideScrollBar.Maximum = maximum;
            GuideScrollBar.ViewportSize = viewport;
            GuideScrollBar.Value = Math.Clamp(TopicScroll.Offset.Y, 0, maximum);
            GuideScrollBar.IsVisible = maximum > 0.5;
        }
        finally
        {
            _syncingScrollBar = false;
        }
    }

    private void OnGuideScrollBarValueChanged(object? sender, RangeBaseValueChangedEventArgs e)
    {
        if (_syncingScrollBar || TopicScroll is null)
            return;

        double maximum = Math.Max(0, TopicScroll.Extent.Height - TopicScroll.Viewport.Height);
        double target = Math.Clamp(e.NewValue, 0, maximum);
        if (Math.Abs(TopicScroll.Offset.Y - target) > 0.01)
        {
            _smoothScroll.Cancel();
            TopicScroll.Offset = new Vector(TopicScroll.Offset.X, target);
        }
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
        _smoothScroll.Cancel();
        _sectionRevealTokens.Cancel();
        if (SectionContentHost is not null)
            UiMotion.ResetVisualState(SectionContentHost, 1.0);
        if (_viewModel is not null)
            _viewModel.PropertyChanged -= OnViewModelPropertyChanged;
        _viewModel = null;
    }

    private void OnViewModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName != nameof(HowToPlayViewModel.SelectedIndex))
            return;

        SyncSectionState();
        ResetTopicScroll();
        TriggerSectionReveal();
    }

    private void TriggerSectionReveal()
    {
        if (SectionContentHost is null || !this.IsAttachedToVisualTree() || UiMotion.InstantMode)
            return;

        var (generation, token) = _sectionRevealTokens.Begin();
        var (_, translate) = UiMotion.EnsureMotionTransform(SectionContentHost, RelativePoint.TopLeft);
        SectionContentHost.Opacity = 0.18;
        translate.Y = 6.0;

        _ = RunSectionRevealAsync(generation, token, translate);
    }

    private async System.Threading.Tasks.Task RunSectionRevealAsync(
        int generation,
        System.Threading.CancellationToken token,
        TranslateTransform translate)
    {
        try
        {
            await UiMotion.RunTimelineAsync(
                SectionContentHost,
                TimeSpan.FromMilliseconds(170),
                UiMotion.EaseOut,
                progress =>
                {
                    if (!_sectionRevealTokens.IsCurrent(generation))
                        return;

                    SectionContentHost.Opacity = 0.18 + 0.82 * progress;
                    translate.Y = 6.0 * (1.0 - progress);
                },
                token,
                "Switch:GuideSection");
        }
        catch (OperationCanceledException)
        {
        }
        finally
        {
            if (_sectionRevealTokens.IsCurrent(generation))
                UiMotion.ResetVisualState(SectionContentHost, 1.0);
        }
    }

    /// <summary>
    /// Переносит выбор из ViewModel на кнопки оглавления (класс active) и в подсказку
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
            var underline = buttons[index].GetVisualDescendants()
                .OfType<Border>()
                .FirstOrDefault(border => border.Classes.Contains("section-underline"));
            underline?.Classes.Set("active", isActive);
            AutomationProperties.SetHelpText(buttons[index], isActive ? "Текущий раздел" : "Открыть раздел");
        }

        return model is null || buttons.Length == model.SectionCount;
    }

    private Button[] GetSectionButtons() =>
        SectionList.GetVisualDescendants().OfType<Button>().ToArray();

    private bool FocusSectionButton(int index, NavigationMethod method = NavigationMethod.Tab)
    {
        var buttons = GetSectionButtons();
        return index >= 0 && index < buttons.Length && buttons[index].Focus(method);
    }

    private void ResetTopicScroll()
    {
        _smoothScroll.Cancel();
        TopicScroll.Offset = default;
        SyncGuideScrollBar();

        // Сброс после того, как привязка SelectedSection обновит содержимое ScrollViewer.
        Dispatcher.UIThread.Post(() =>
        {
            _smoothScroll.Cancel();
            TopicScroll.Offset = default;
            SyncGuideScrollBar();
        }, DispatcherPriority.Loaded);
    }
}
