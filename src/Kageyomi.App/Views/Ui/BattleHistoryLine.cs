using System;
using Avalonia;
using Avalonia.Animation;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia.Styling;
using Avalonia.VisualTree;
using Kageyomi.App.Models;

namespace Kageyomi.App.Views.Ui;

/// <summary>
/// Компактная игровая строка хроники боя: имя, двоеточие, приём и последствие собраны
/// в один блок, урон выровнен по правому краю. Длинное имя сокращается многоточием.
/// В компактном варианте для узких окон имя и урон вынесены в верхнюю строку,
/// а приём и последствие могут переноситься, чтобы текст оставался читаемым.
/// </summary>
public sealed class BattleHistoryLine : Grid
{
    private static readonly IBrush NeutralBrush = new SolidColorBrush(Color.Parse("#F3E2C2"));
    private static readonly IBrush MutedBrush = new SolidColorBrush(Color.Parse("#DCC39A"));
    private static readonly IBrush PlayerOneBrush = new SolidColorBrush(Color.Parse("#539EC9"));
    private static readonly IBrush PlayerTwoBrush = new SolidColorBrush(Color.Parse("#FF8875"));
    private static readonly IBrush DamageBrush = new SolidColorBrush(Color.Parse("#D9A34E"));

    private static readonly Lazy<Bitmap> SeparatorSourceValue = new(() =>
    {
        using var stream = AssetLoader.Open(new Uri("avares://KAGEYOMI/Assets/Deck/horizontal.png"));
        return new Bitmap(stream);
    });

    public static readonly StyledProperty<BattleHistoryEntry?> EntryProperty =
        AvaloniaProperty.Register<BattleHistoryLine, BattleHistoryEntry?>(nameof(Entry));

    public static readonly StyledProperty<bool> ShowSeparatorProperty =
        AvaloniaProperty.Register<BattleHistoryLine, bool>(nameof(ShowSeparator), defaultValue: true);

    private readonly bool _compact;
    private readonly bool _inlineDamage;
    private readonly TextBlock? _actor;
    private readonly TextBlock? _actorColon;
    private readonly TextBlock? _event;
    private readonly TextBlock? _consequence;
    private readonly TextBlock? _damage;
    private readonly InlineGroup? _group;
    private readonly Image? _separator;
    private readonly TextBlock? _compactActor;
    private readonly TextBlock? _compactDetail;
    private readonly TextBlock? _compactDamage;
    private readonly Image? _compactSeparator;
    private readonly TextBlock? _inlineText;
    private string _actorName = string.Empty;
    private bool? _actorTooltipShown;
    private readonly UiMotion.TransitionTokenSource _revealTokens = new();

    public BattleHistoryLine() : this(false)
    {
    }

    public BattleHistoryLine(bool compact) : this(compact, inlineDamage: false)
    {
    }

    /// <summary>
    /// Вариант строки для экрана повтора (<paramref name="inlineDamage"/> = true):
    /// значение урона следует непосредственно за названием действия с постоянным
    /// небольшим отступом, а не прижимается к правому краю колонки.
    /// </summary>
    public BattleHistoryLine(bool compact, bool inlineDamage)
    {
        _compact = compact;
        _inlineDamage = inlineDamage;
        Focusable = false;

        if (inlineDamage)
        {
            _inlineText = new TextBlock
            {
                FontSize = compact ? 12 : 13.5,
                LineHeight = compact ? 16 : 19,
                TextWrapping = TextWrapping.Wrap,
                VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center,
                MinWidth = 0,
                Focusable = false
            };

            HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Stretch;
            RowDefinitions = new RowDefinitions("Auto");
            Children.Add(_inlineText);
            SetRow(_inlineText, 0);
            return;
        }

        if (compact)
        {
            _compactActor = CreateCompactCell();
            _compactActor.TextTrimming = TextTrimming.CharacterEllipsis;
            _compactActor.IsVisible = false;

            _compactDamage = CreateCompactCell();
            _compactDamage.TextAlignment = TextAlignment.Right;
            _compactDamage.FontWeight = FontWeight.SemiBold;
            _compactDamage.Foreground = DamageBrush;

            _compactDetail = CreateCompactCell();
            _compactDetail.TextWrapping = TextWrapping.Wrap;
            _compactDetail.Foreground = NeutralBrush;

            _compactSeparator = CreateSeparator();

            ColumnDefinitions = new ColumnDefinitions("*,Auto");
            RowDefinitions = new RowDefinitions("14,Auto,1.5");

            Children.Add(_compactActor);
            SetRow(_compactActor, 0);
            SetColumn(_compactActor, 0);

            Children.Add(_compactDamage);
            SetRow(_compactDamage, 0);
            SetColumn(_compactDamage, 1);

            Children.Add(_compactDetail);
            SetRow(_compactDetail, 1);
            SetColumn(_compactDetail, 0);
            SetColumnSpan(_compactDetail, 2);

            Children.Add(_compactSeparator);
            SetRow(_compactSeparator, 2);
            SetColumn(_compactSeparator, 0);
            SetColumnSpan(_compactSeparator, 2);
            return;
        }

        _actor = CreateCell();
        _actor.TextTrimming = TextTrimming.CharacterEllipsis;
        _actor.IsVisible = false;

        _actorColon = CreateCell();
        _actorColon.Text = ":";
        _actorColon.IsVisible = false;

        _event = CreateCell();
        _event.TextTrimming = TextTrimming.CharacterEllipsis;
        _event.Foreground = NeutralBrush;

        _consequence = CreateCell();
        _consequence.TextTrimming = TextTrimming.CharacterEllipsis;
        _consequence.Foreground = MutedBrush;

        _damage = CreateCell();
        _damage.TextAlignment = TextAlignment.Right;
        _damage.Foreground = DamageBrush;
        _damage.FontWeight = FontWeight.SemiBold;

        _group = new InlineGroup(_actor, _actorColon, _event, _consequence, SetActorTruncated);
        _separator = CreateSeparator();

        Height = 20;
        ColumnDefinitions = new ColumnDefinitions("*,34");
        RowDefinitions = new RowDefinitions("18,2");

        Children.Add(_group);
        SetRow(_group, 0);
        SetColumn(_group, 0);

        Children.Add(_damage);
        SetRow(_damage, 0);
        SetColumn(_damage, 1);

        Children.Add(_separator);
        SetRow(_separator, 1);
        SetColumnSpan(_separator, 2);
    }

    private static Image CreateSeparator()
    {
        var separator = new Image
        {
            Height = 1.5,
            Source = SeparatorSourceValue.Value,
            Stretch = Stretch.Fill,
            Opacity = 0.30,
            VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center,
            UseLayoutRounding = false,
            IsHitTestVisible = false
        };
        RenderOptions.SetBitmapInterpolationMode(separator, BitmapInterpolationMode.HighQuality);
        return separator;
    }

    public BattleHistoryEntry? Entry
    {
        get => GetValue(EntryProperty);
        set => SetValue(EntryProperty, value);
    }

    public bool ShowSeparator
    {
        get => GetValue(ShowSeparatorProperty);
        set => SetValue(ShowSeparatorProperty, value);
    }

    internal void ApplyFontFamily(FontFamily family)
    {
        if (_actor is not null) _actor.FontFamily = family;
        if (_actorColon is not null) _actorColon.FontFamily = family;
        if (_event is not null) _event.FontFamily = family;
        if (_consequence is not null) _consequence.FontFamily = family;
        if (_damage is not null) _damage.FontFamily = family;
        if (_compactActor is not null) _compactActor.FontFamily = family;
        if (_compactDetail is not null) _compactDetail.FontFamily = family;
        if (_compactDamage is not null) _compactDamage.FontFamily = family;
        if (_inlineText is not null) _inlineText.FontFamily = family;
        _group?.InvalidateMeasure();
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        _revealTokens.Cancel();
        Opacity = 1.0;
        base.OnDetachedFromVisualTree(e);
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == EntryProperty)
        {
            Rebuild();
            if (this.IsAttachedToVisualTree() && Entry is not null && !Equals(change.OldValue, change.NewValue))
                TriggerReveal();
        }
        else if (change.Property == ShowSeparatorProperty)
        {
            if (_separator is not null) _separator.IsVisible = ShowSeparator;
            if (_compactSeparator is not null) _compactSeparator.IsVisible = ShowSeparator;
        }
    }

    private void TriggerReveal()
    {
        var (generation, token) = _revealTokens.Begin();
        Opacity = 0.20;
        _ = RunRevealAsync(generation, token);
    }

    private async System.Threading.Tasks.Task RunRevealAsync(
        int generation,
        System.Threading.CancellationToken token)
    {
        try
        {
            await UiMotion.RunTimelineAsync(
                this,
                UiMotion.InteractiveDuration,
                UiMotion.EaseOut,
                progress =>
                {
                    if (_revealTokens.IsCurrent(generation))
                        Opacity = 0.20 + 0.80 * progress;
                },
                token);
        }
        catch (OperationCanceledException)
        {
        }
        finally
        {
            if (_revealTokens.IsCurrent(generation))
                Opacity = 1.0;
        }
    }

    private static TextBlock CreateCell() => new()
    {
        Height = 18,
        LineHeight = 18,
        FontSize = 13.5,
        TextWrapping = TextWrapping.NoWrap,
        VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center,
        MinWidth = 0,
        Focusable = false
    };

    private static TextBlock CreateCompactCell() => new()
    {
        LineHeight = 14,
        FontSize = 11.5,
        TextWrapping = TextWrapping.NoWrap,
        VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center,
        MinWidth = 0,
        Focusable = false
    };

    private void Rebuild()
    {
        if (_inlineDamage)
        {
            RebuildInline();
            return;
        }

        if (_compact)
        {
            RebuildCompact();
            return;
        }

        if (Entry is not { } entry)
        {
            _actorName = string.Empty;
            _actorTooltipShown = null;
            UpdateActorTooltip(false);
            _actor!.Text = string.Empty;
            _actor.IsVisible = false;
            _actorColon!.IsVisible = false;
            _event!.Text = string.Empty;
            _consequence!.Text = string.Empty;
            _consequence.IsVisible = false;
            _damage!.Text = string.Empty;
            Opacity = 1;
            _group!.InvalidateMeasure();
            return;
        }

        _actorName = entry.ActorName;
        _actorTooltipShown = null;
        UpdateActorTooltip(false);

        bool hasActor = !string.IsNullOrWhiteSpace(entry.ActorName);
        IBrush actorBrush = BrushFor(entry.ActorTone);
        FontWeight actorWeight = entry.ActorTone is BattleHistoryTone.PlayerOne or BattleHistoryTone.PlayerTwo
            ? FontWeight.SemiBold
            : FontWeight.Normal;

        _actor!.Text = entry.ActorName;
        _actor.IsVisible = hasActor;
        _actor.Foreground = actorBrush;
        _actor.FontWeight = actorWeight;

        _actorColon!.IsVisible = hasActor;
        _actorColon.Foreground = actorBrush;
        _actorColon.FontWeight = actorWeight;

        _event!.Text = entry.EventText;

        _consequence!.Text = entry.ConsequenceLabel;
        _consequence.IsVisible = !string.IsNullOrWhiteSpace(entry.Consequence);

        _damage!.Text = entry.DamageText;
        Opacity = entry.IsLatest ? 1.0 : 0.86;
        _group!.InvalidateMeasure();
    }

    private void RebuildInline()
    {
        var inlineText = _inlineText!;
        inlineText.Inlines?.Clear();
        if (Entry is not { } entry)
        {
            _actorName = string.Empty;
            ToolTip.SetTip(inlineText, null);
            Opacity = 1;
            return;
        }

        _actorName = entry.ActorName;
        ToolTip.SetTip(inlineText, string.IsNullOrWhiteSpace(entry.ActorName) ? null : entry.PlainText);

        var inlines = inlineText.Inlines!;
        bool hasActor = !string.IsNullOrWhiteSpace(entry.ActorName);
        if (hasActor)
        {
            var actorBrush = BrushFor(entry.ActorTone);
            var actorWeight = entry.ActorTone is BattleHistoryTone.PlayerOne or BattleHistoryTone.PlayerTwo
                ? FontWeight.SemiBold
                : FontWeight.Normal;
            inlines.Add(new Avalonia.Controls.Documents.Run($"{entry.ActorName}:")
            {
                Foreground = actorBrush,
                FontWeight = actorWeight
            });
        }

        if (!string.IsNullOrWhiteSpace(entry.EventText))
        {
            inlines.Add(new Avalonia.Controls.Documents.Run(hasActor ? $" {entry.EventText}" : entry.EventText)
            {
                Foreground = NeutralBrush
            });
        }

        if (!string.IsNullOrWhiteSpace(entry.Consequence))
        {
            inlines.Add(new Avalonia.Controls.Documents.Run($" {entry.ConsequenceLabel}")
            {
                Foreground = MutedBrush
            });
        }

        if (!string.IsNullOrWhiteSpace(entry.DamageText))
        {
            // Постоянный небольшой отступ (два неразрывных пробела) удерживает урон рядом с действием.
            inlines.Add(new Avalonia.Controls.Documents.Run($"\u00A0\u00A0{entry.DamageText}")
            {
                Foreground = DamageBrush,
                FontWeight = FontWeight.SemiBold
            });
        }

        Opacity = entry.IsLatest ? 1.0 : 0.86;
    }

    private void RebuildCompact()
    {
        if (Entry is not { } entry)
        {
            _actorName = string.Empty;
            UpdateCompactActorTooltip(false);
            _compactActor!.Text = string.Empty;
            _compactActor.IsVisible = false;
            _compactDetail!.Text = string.Empty;
            _compactDamage!.Text = string.Empty;
            Opacity = 1;
            return;
        }

        _actorName = entry.ActorName;
        UpdateCompactActorTooltip(!string.IsNullOrWhiteSpace(entry.ActorName));

        bool hasActor = !string.IsNullOrWhiteSpace(entry.ActorName);
        IBrush actorBrush = BrushFor(entry.ActorTone);
        FontWeight actorWeight = entry.ActorTone is BattleHistoryTone.PlayerOne or BattleHistoryTone.PlayerTwo
            ? FontWeight.SemiBold
            : FontWeight.Normal;

        _compactActor!.Text = hasActor ? entry.ActorLabel : string.Empty;
        _compactActor.IsVisible = hasActor;
        _compactActor.Foreground = actorBrush;
        _compactActor.FontWeight = actorWeight;
        _compactDetail!.Text = entry.CompactDetailText;
        _compactDamage!.Text = entry.DamageText;
        Opacity = entry.IsLatest ? 1.0 : 0.86;
    }

    private void SetActorTruncated(bool truncated)
    {
        UpdateActorTooltip(truncated && !string.IsNullOrWhiteSpace(_actorName));
    }

    private void UpdateActorTooltip(bool showFullName)
    {
        if (_actor is null || _actorTooltipShown == showFullName)
            return;

        _actorTooltipShown = showFullName;
        ToolTip.SetTip(_actor, showFullName ? _actorName : null);
    }

    private void UpdateCompactActorTooltip(bool hasActor)
    {
        if (_compactActor is not null)
            ToolTip.SetTip(_compactActor, hasActor ? _actorName : null);
    }

    private static IBrush BrushFor(BattleHistoryTone tone) => tone switch
    {
        BattleHistoryTone.PlayerOne => PlayerOneBrush,
        BattleHistoryTone.PlayerTwo => PlayerTwoBrush,
        _ => NeutralBrush
    };

    private sealed class InlineGroup : Panel
    {
        private const double ActorGap = 4;
        private const double EventGap = 3;
        private const double MinActorWidth = 32;
        private const double MinEventWidth = 40;

        private readonly TextBlock _actor;
        private readonly TextBlock _actorColon;
        private readonly TextBlock _event;
        private readonly TextBlock _consequence;
        private readonly Action<bool> _setActorTruncated;
        private double _actorNaturalWidth;
        private double _colonNaturalWidth;
        private double _eventNaturalWidth;
        private double _consequenceNaturalWidth;

        public InlineGroup(
            TextBlock actor,
            TextBlock actorColon,
            TextBlock @event,
            TextBlock consequence,
            Action<bool> setActorTruncated)
        {
            _actor = actor;
            _actorColon = actorColon;
            _event = @event;
            _consequence = consequence;
            _setActorTruncated = setActorTruncated;
            Children.Add(_actor);
            Children.Add(_actorColon);
            Children.Add(_event);
            Children.Add(_consequence);
        }

        protected override Size MeasureOverride(Size availableSize)
        {
            _eventNaturalWidth = MeasureNatural(_event);
            _consequenceNaturalWidth = MeasureNatural(_consequence);
            _actorNaturalWidth = MeasureNatural(_actor);
            _colonNaturalWidth = _actor.IsVisible ? MeasureNatural(_actorColon) : 0;

            var widths = ComputeWidths(availableSize.Width);
            if (_actor.IsVisible)
            {
                _actor.Measure(new Size(widths.Actor, double.PositiveInfinity));
                _actorColon.Measure(new Size(_colonNaturalWidth, double.PositiveInfinity));
            }

            if (_event.IsVisible)
                _event.Measure(new Size(widths.Event, double.PositiveInfinity));
            if (_consequence.IsVisible)
                _consequence.Measure(new Size(widths.Consequence, double.PositiveInfinity));

            bool hasActor = _actor.IsVisible && _actor.DesiredSize.Width > 0;
            double actorBlockWidth = hasActor ? _actor.DesiredSize.Width + _colonNaturalWidth : 0;
            double eventWidth = _event.IsVisible ? _event.DesiredSize.Width : 0;
            double consequenceWidth = _consequence.IsVisible ? _consequence.DesiredSize.Width : 0;
            double totalWidth = actorBlockWidth +
                                ((eventWidth > 0 && actorBlockWidth > 0) ? ActorGap : 0) +
                                eventWidth +
                                ((consequenceWidth > 0) ? EventGap + consequenceWidth : 0);

            if (!double.IsInfinity(availableSize.Width))
                totalWidth = Math.Min(totalWidth, availableSize.Width);

            return new Size(totalWidth, 18);
        }

        protected override Size ArrangeOverride(Size finalSize)
        {
            var widths = ComputeWidths(finalSize.Width);
            bool hasActor = _actor.IsVisible && widths.Actor > 0;
            double colonWidth = hasActor ? _colonNaturalWidth : 0;
            double actorWidth = hasActor ? Math.Min(_actor.DesiredSize.Width, widths.Actor) : 0;
            _setActorTruncated(hasActor && _actorNaturalWidth > actorWidth + 0.5);

            double x = 0;
            if (hasActor)
            {
                _actor.Arrange(new Rect(0, 0, actorWidth, finalSize.Height));
                _actorColon.Arrange(new Rect(actorWidth, 0, colonWidth, finalSize.Height));
                x = actorWidth + colonWidth;
            }

            if (_event.IsVisible)
            {
                if (x > 0)
                    x += ActorGap;
                double eventWidth = Math.Min(
                    Math.Min(_event.DesiredSize.Width, widths.Event),
                    Math.Max(0, finalSize.Width - x));
                _event.Arrange(new Rect(x, 0, eventWidth, finalSize.Height));
                x += eventWidth;
            }

            if (_consequence.IsVisible)
            {
                if (x > 0)
                    x += EventGap;
                double consequenceWidth = Math.Min(
                    Math.Min(_consequence.DesiredSize.Width, widths.Consequence),
                    Math.Max(0, finalSize.Width - x));
                _consequence.Arrange(new Rect(x, 0, consequenceWidth, finalSize.Height));
            }

            return finalSize;
        }

        private (double Actor, double Event, double Consequence) ComputeWidths(double availableWidth)
        {
            bool hasActor = _actor.IsVisible && _actorNaturalWidth > 0;
            bool hasEvent = _event.IsVisible && _eventNaturalWidth > 0;
            bool hasConsequence = _consequence.IsVisible && _consequenceNaturalWidth > 0;
            double colonWidth = hasActor ? _colonNaturalWidth : 0;

            if (double.IsInfinity(availableWidth))
                return (_actorNaturalWidth, _eventNaturalWidth, _consequenceNaturalWidth);

            if (!hasActor)
            {
                double eventWidth = hasEvent
                    ? Math.Min(_eventNaturalWidth, Math.Max(0, availableWidth))
                    : 0;
                double consequenceWidth = hasConsequence
                    ? Math.Min(_consequenceNaturalWidth, Math.Max(0, availableWidth - eventWidth - (eventWidth > 0 ? EventGap : 0)))
                    : 0;
                return (0, eventWidth, consequenceWidth);
            }

            double gaps = (hasEvent ? ActorGap : 0) + (hasConsequence ? EventGap : 0);
            double actorReserve = Math.Min(_actorNaturalWidth, MinActorWidth);
            double naturalRemainder = availableWidth - colonWidth - gaps - _eventNaturalWidth - _consequenceNaturalWidth;
            if (naturalRemainder >= actorReserve)
                return (naturalRemainder, _eventNaturalWidth, hasConsequence ? _consequenceNaturalWidth : 0);

            double remaining = Math.Max(0, availableWidth - colonWidth - gaps - actorReserve);
            double eventAllowed = hasEvent
                ? Math.Min(_eventNaturalWidth, Math.Max(hasEvent ? Math.Min(_eventNaturalWidth, MinEventWidth) : 0, remaining))
                : 0;
            eventAllowed = Math.Min(eventAllowed, remaining);
            double consequenceAllowed = hasConsequence
                ? Math.Min(_consequenceNaturalWidth, Math.Max(0, remaining - eventAllowed))
                : 0;

            double actorAllowed = Math.Max(
                actorReserve,
                availableWidth - colonWidth - gaps - eventAllowed - consequenceAllowed);
            return (actorAllowed, eventAllowed, consequenceAllowed);
        }

        private static double MeasureNatural(TextBlock cell)
        {
            if (!cell.IsVisible)
                return 0;

            cell.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            return cell.DesiredSize.Width;
        }
    }
}
