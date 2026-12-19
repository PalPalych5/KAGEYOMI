using System;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Kageyomi.App.Models;

namespace Kageyomi.App.Views.Ui;

/// <summary>
/// Компактная игровая строка хроники боя: имя, двоеточие, приём и последствие собраны
/// в один блок, урон выровнен по правому краю. Длинное имя сокращается многоточием.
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

    private readonly TextBlock _actor;
    private readonly TextBlock _actorColon;
    private readonly TextBlock _event;
    private readonly TextBlock _consequence;
    private readonly TextBlock _damage;
    private readonly InlineGroup _group;
    private readonly Image _separator;
    private string _actorName = string.Empty;
    private bool? _actorTooltipShown;

    public BattleHistoryLine()
    {
        Height = 20;
        Focusable = false;
        ColumnDefinitions = new ColumnDefinitions("*,34");
        RowDefinitions = new RowDefinitions("18,2");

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
        Children.Add(_group);
        SetRow(_group, 0);
        SetColumn(_group, 0);

        Children.Add(_damage);
        SetRow(_damage, 0);
        SetColumn(_damage, 1);

        _separator = new Image
        {
            Height = 1.5,
            Source = SeparatorSourceValue.Value,
            Stretch = Stretch.Fill,
            Opacity = 0.30,
            VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center,
            UseLayoutRounding = false,
            IsHitTestVisible = false
        };
        RenderOptions.SetBitmapInterpolationMode(_separator, BitmapInterpolationMode.HighQuality);
        Children.Add(_separator);
        SetRow(_separator, 1);
        SetColumnSpan(_separator, 2);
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
        _actor.FontFamily = family;
        _actorColon.FontFamily = family;
        _event.FontFamily = family;
        _consequence.FontFamily = family;
        _damage.FontFamily = family;
        _group.InvalidateMeasure();
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == EntryProperty)
            Rebuild();
        else if (change.Property == ShowSeparatorProperty)
            _separator.IsVisible = ShowSeparator;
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

    private void Rebuild()
    {
        if (Entry is not { } entry)
        {
            _actorName = string.Empty;
            _actorTooltipShown = null;
            UpdateActorTooltip(false);
            _actor.Text = string.Empty;
            _actor.IsVisible = false;
            _actorColon.IsVisible = false;
            _event.Text = string.Empty;
            _consequence.Text = string.Empty;
            _consequence.IsVisible = false;
            _damage.Text = string.Empty;
            Opacity = 1;
            _group.InvalidateMeasure();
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

        _actor.Text = entry.ActorName;
        _actor.IsVisible = hasActor;
        _actor.Foreground = actorBrush;
        _actor.FontWeight = actorWeight;

        _actorColon.IsVisible = hasActor;
        _actorColon.Foreground = actorBrush;
        _actorColon.FontWeight = actorWeight;

        _event.Text = entry.EventText;

        _consequence.Text = entry.ConsequenceLabel;
        _consequence.IsVisible = !string.IsNullOrWhiteSpace(entry.Consequence);

        _damage.Text = entry.DamageText;
        Opacity = entry.IsLatest ? 1.0 : 0.86;
        _group.InvalidateMeasure();
    }

    private void SetActorTruncated(bool truncated)
    {
        UpdateActorTooltip(truncated && !string.IsNullOrWhiteSpace(_actorName));
    }

    private void UpdateActorTooltip(bool showFullName)
    {
        if (_actorTooltipShown == showFullName)
            return;

        _actorTooltipShown = showFullName;
        ToolTip.SetTip(_actor, showFullName ? _actorName : null);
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
            double eventAndConsequenceNatural = _eventNaturalWidth + (hasConsequence ? _consequenceNaturalWidth : 0);

            if (double.IsInfinity(availableWidth))
                return (_actorNaturalWidth, _eventNaturalWidth, _consequenceNaturalWidth);

            if (!hasActor)
            {
                double available = Math.Max(0, availableWidth - (hasConsequence && hasEvent ? EventGap : 0));
                double eventAllowed = hasEvent
                    ? Math.Min(_eventNaturalWidth, Math.Max(0, available - (hasConsequence ? _consequenceNaturalWidth : 0)))
                    : 0;
                if (hasEvent && hasConsequence && eventAllowed + _consequenceNaturalWidth > available)
                {
                    double eventMinimum = Math.Min(_eventNaturalWidth, MinEventWidth);
                    eventAllowed = Math.Min(_eventNaturalWidth, Math.Max(eventMinimum, available - _consequenceNaturalWidth));
                    eventAllowed = Math.Min(eventAllowed, available);
                }
                double consequenceAllowed = hasConsequence
                    ? Math.Min(_consequenceNaturalWidth, Math.Max(0, available - eventAllowed))
                    : 0;
                return (0, eventAllowed, consequenceAllowed);
            }

            double gaps = (hasEvent ? ActorGap : 0) + (hasConsequence ? EventGap : 0);
            double actorReserve = Math.Min(_actorNaturalWidth, MinActorWidth);
            double naturalRemainder = availableWidth - colonWidth - gaps - eventAndConsequenceNatural;
            if (naturalRemainder >= actorReserve)
                return (naturalRemainder, _eventNaturalWidth, hasConsequence ? _consequenceNaturalWidth : 0);

            double remaining = Math.Max(0, availableWidth - colonWidth - gaps - actorReserve);
            double eventAllowedNatural;
            double consequenceAllowedNatural;
            if (!hasEvent)
            {
                eventAllowedNatural = 0;
                consequenceAllowedNatural = hasConsequence
                    ? Math.Min(_consequenceNaturalWidth, remaining)
                    : 0;
            }
            else if (eventAndConsequenceNatural <= remaining)
            {
                eventAllowedNatural = _eventNaturalWidth;
                consequenceAllowedNatural = hasConsequence ? _consequenceNaturalWidth : 0;
            }
            else
            {
                double consequenceReserve = hasConsequence
                    ? Math.Min(_consequenceNaturalWidth, remaining)
                    : 0;
                double eventMinimum = Math.Min(_eventNaturalWidth, MinEventWidth);
                eventAllowedNatural = Math.Min(
                    _eventNaturalWidth,
                    Math.Max(eventMinimum, remaining - consequenceReserve));
                eventAllowedNatural = Math.Min(eventAllowedNatural, remaining);
                consequenceAllowedNatural = hasConsequence
                    ? Math.Min(_consequenceNaturalWidth, Math.Max(0, remaining - eventAllowedNatural))
                    : 0;
            }

            double actorAllowed = Math.Max(
                actorReserve,
                availableWidth - colonWidth - gaps - eventAllowedNatural - consequenceAllowedNatural);
            return (actorAllowed, eventAllowedNatural, consequenceAllowedNatural);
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
