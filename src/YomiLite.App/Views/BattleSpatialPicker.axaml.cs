using System;
using System.Collections.Generic;
using System.Linq;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Data;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using YomiLite.App.Models;

namespace YomiLite.App.Views;

public partial class BattleSpatialPicker : UserControl
{
    private const double DiSize = 70;
    private const double DiRingRadius = 32;
    private const double DiNodeRadius = 19;
    private const double DiNeutralRadius = 9;
    private const double JumpScale = 0.52;
    private const double JumpRadius = 72 * JumpScale;
    private const double JumpWidth = 96;
    private const double JumpHeight = 48;
    private const double JumpTargetWidth = 26;
    private const double JumpTargetHeight = 24;
    private static Point DiCenter => new(DiSize / 2, DiSize / 2);
    private static Point JumpCenter => new(JumpWidth / 2, 44);

    public static readonly StyledProperty<IEnumerable<SpatialOption>?> ItemsSourceProperty =
        AvaloniaProperty.Register<BattleSpatialPicker, IEnumerable<SpatialOption>?>(nameof(ItemsSource));

    public static readonly StyledProperty<SpatialOption?> SelectedItemProperty =
        AvaloniaProperty.Register<BattleSpatialPicker, SpatialOption?>(
            nameof(SelectedItem), defaultBindingMode: BindingMode.TwoWay);

    public static readonly StyledProperty<bool> IsRadialProperty =
        AvaloniaProperty.Register<BattleSpatialPicker, bool>(nameof(IsRadial));

    public static readonly StyledProperty<bool> IsMirroredProperty =
        AvaloniaProperty.Register<BattleSpatialPicker, bool>(nameof(IsMirrored));

    public bool IsMirrored
    {
        get => GetValue(IsMirroredProperty);
        set => SetValue(IsMirroredProperty, value);
    }

    private IPointer? _dragPointer;
    public event EventHandler<SpatialOption>? ChoiceInvoked;

    private readonly Dictionary<SpatialOption, RadioButton> _nodes = new();

    public BattleSpatialPicker()
    {
        InitializeComponent();
        AddHandler(PointerPressedEvent, BeginDrag, RoutingStrategies.Tunnel);
        AddHandler(PointerMovedEvent, Drag, RoutingStrategies.Tunnel);
        AddHandler(PointerReleasedEvent, EndDrag, RoutingStrategies.Tunnel);
        PointerCaptureLost += (_, e) =>
        {
            if (_dragPointer == e.Pointer) _dragPointer = null;
        };
        Rebuild();
    }

    public IEnumerable<SpatialOption>? ItemsSource
    {
        get => GetValue(ItemsSourceProperty);
        set => SetValue(ItemsSourceProperty, value);
    }

    public SpatialOption? SelectedItem
    {
        get => GetValue(SelectedItemProperty);
        set => SetValue(SelectedItemProperty, value);
    }

    public bool IsRadial
    {
        get => GetValue(IsRadialProperty);
        set => SetValue(IsRadialProperty, value);
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (Positions is null)
        {
            return;
        }

        if (change.Property == ItemsSourceProperty || change.Property == IsRadialProperty || change.Property == IsMirroredProperty)
        {
            Rebuild();
        }
        else if (change.Property == SelectedItemProperty)
        {
            UpdateChecks();
        }
    }

    private void Rebuild()
    {
        foreach (var node in _nodes.Values)
        {
            ToolTip.SetIsOpen(node, false);
            Positions.Children.Remove(node);
        }

        _nodes.Clear();
        var options = (ItemsSource ?? Enumerable.Empty<SpatialOption>())
            .OrderBy(option => option.Y)
            .ThenBy(option => option.X)
            .ToArray();

        // Держим весь компас в одном дробном пространстве координат. Раздельное округление
        // дочерних элементов при дробном DPI смещает повёрнутый штрих относительно точек.
        if (IsRadial)
            Positions.UseLayoutRounding = false;
        else
            Positions.ClearValue(UseLayoutRoundingProperty);
        Positions.Width = IsRadial ? DiSize : JumpWidth;
        Positions.Height = IsRadial ? DiSize : JumpHeight;
        JumpGate.Width = 2 * JumpRadius;
        JumpGate.Height = JumpRadius;
        Canvas.SetLeft(JumpGate, JumpCenter.X - JumpRadius);
        Canvas.SetTop(JumpGate, JumpCenter.Y - JumpRadius);
        CompassRing.IsVisible = IsRadial;
        CompassRing.Width = CompassRing.Height = 2 * DiRingRadius;
        Canvas.SetLeft(CompassRing, DiCenter.X - DiRingRadius);
        Canvas.SetTop(CompassRing, DiCenter.Y - DiRingRadius);
        JumpGate.IsVisible = !IsRadial;

        foreach (var option in options)
        {
            var node = new RadioButton
            {
                Width = IsRadial ? 18 : JumpTargetWidth,
                Height = IsRadial ? 18 : JumpTargetHeight
            };
            node.Classes.Add("spatial-node");
            node.Classes.Set("radial", IsRadial);
            AutomationProperties.SetName(node, option.Name);
            // Области нажатия перекрываются, поэтому верхняя кнопка не всегда соответствует ближайшей точке клика.
            var hint = new TextBlock { Text = option.Name };
            ToolTip.SetTip(node, hint);
            node.PointerMoved += (_, args) => hint.Text = NearestOption(args.GetPosition(Positions)).Name;
            ToolTip.SetPlacement(node, PlacementMode.Top);
            ToolTip.SetVerticalOffset(node, -4);
            node.Click += (_, _) => Choose(option);
            node.GotFocus += (_, args) =>
            {
                if (args.NavigationMethod != NavigationMethod.Pointer)
                {
                    hint.Text = option.Name;
                    ToolTip.SetIsOpen(node, true);
                }
            };
            node.LostFocus += (_, _) => ToolTip.SetIsOpen(node, false);
            node.AddHandler(KeyDownEvent, (_, args) => MoveFocus(option, args), RoutingStrategies.Tunnel);

            var position = GetNodePosition(option);
            Canvas.SetLeft(node, position.X - node.Width / 2);
            Canvas.SetTop(node, position.Y - node.Height / 2);
            Positions.Children.Add(node);
            _nodes.Add(option, node);
        }

        UpdateChecks();
    }

    private void BeginDrag(object? sender, PointerPressedEventArgs e)
    {
        if (_dragPointer is not null || _nodes.Count == 0) return;
        var point = e.GetPosition(Positions);
        var insideGate = IsRadial
            ? DistanceSquared(point, DiCenter) <= DiRingRadius * DiRingRadius
            : point.Y <= JumpCenter.Y && DistanceSquared(point, JumpCenter) <= JumpRadius * JumpRadius;
        if (!insideGate && !_nodes.Values.Any(node => node.Bounds.Contains(point))) return;

        var properties = e.GetCurrentPoint(Positions).Properties;
        if (IsRadial && properties.IsRightButtonPressed)
        {
            SelectAt(DiCenter, focus: true);
        }
        else if (properties.IsLeftButtonPressed)
        {
            _dragPointer = e.Pointer;
            e.Pointer.Capture(this);
            SelectAt(point, focus: true);
        }
        else return;

        e.Handled = true;
    }

    private void Drag(object? sender, PointerEventArgs e)
    {
        if (e.Pointer != _dragPointer) return;
        SelectAt(e.GetPosition(Positions), focus: false);
        e.Handled = true;
    }

    private void EndDrag(object? sender, PointerReleasedEventArgs e)
    {
        if (e.Pointer != _dragPointer || e.InitialPressMouseButton != MouseButton.Left) return;
        SelectAt(e.GetPosition(Positions), focus: true);
        _dragPointer = null;
        e.Pointer.Capture(null);
        e.Handled = true;
    }

    private void SelectAt(Point point, bool focus)
    {
        if (_nodes.Count == 0) return;
        var selected = NearestOption(point);
        if (focus) _nodes[selected].Focus(NavigationMethod.Pointer);
        Choose(selected);
    }

    private SpatialOption NearestOption(Point point) =>
        IsRadial && DistanceSquared(point, DiCenter) <= DiNeutralRadius * DiNeutralRadius
            ? _nodes.Keys.Single(option => option.X == 1 && option.Y == 1)
            : _nodes.Keys.Where(option => !IsRadial || option.X != 1 || option.Y != 1)
                .MinBy(option => DistanceSquared(GetNodePosition(option), point))!;

    private static double DistanceSquared(Point first, Point second)
    {
        var dx = first.X - second.X;
        var dy = first.Y - second.Y;
        return dx * dx + dy * dy;
    }

    private void Choose(SpatialOption option)
    {
        if (ChoiceInvoked is { } handler)
            handler(this, option);
        else
            SetCurrentValue(SelectedItemProperty, option);
    }

    private Point GetNodePosition(SpatialOption option)
    {
        if (!IsRadial)
        {
            var direction = (option.X - 1) * (IsMirrored ? -1 : 1);
            // Смещаем крайние узлы внутрь, чтобы 12 px маркеры выбора оставались в пределах дуги прыжка.
            var horizontalOffset = option.Y == 0 ? 38 : 29;
            var heightAboveFloor = option.Y == 0
                ? (direction == 0 ? 52 : 38)
                : (direction == 0 ? 29 : 18);
            return new Point(JumpCenter.X + direction * horizontalOffset * JumpScale,
                JumpCenter.Y - heightAboveFloor * JumpScale);
        }

        var x = option.X - 1;
        var y = option.Y - 1;
        var distance = Math.Sqrt(x * x + y * y);
        return distance == 0 ? DiCenter :
            new Point(DiCenter.X + x * DiNodeRadius / distance, DiCenter.Y + y * DiNodeRadius / distance);
    }

    private void MoveFocus(SpatialOption current, KeyEventArgs args)
    {
        var (dx, dy) = args.Key switch
        {
            Key.Left => (-1, 0),
            Key.Right => (1, 0),
            Key.Up => (0, -1),
            Key.Down => (0, 1),
            _ => (0, 0)
        };
        if (dx == 0 && dy == 0)
        {
            return;
        }

        if (!IsRadial && IsMirrored) dx = -dx;

        var next = _nodes.Keys
            .Where(other => (other.X - current.X) * dx + (other.Y - current.Y) * dy > 0)
            .OrderBy(other => Math.Abs((other.X - current.X) * dy - (other.Y - current.Y) * dx))
            .ThenBy(other => Math.Abs(other.X - current.X) + Math.Abs(other.Y - current.Y))
            .FirstOrDefault();

        if (next is not null)
        {
            _nodes[next].Focus(NavigationMethod.Directional);
            Choose(next);
        }

        args.Handled = true;
    }

    private void UpdateChecks()
    {
        var selection = SelectedItem;
        var origin = IsRadial ? DiCenter : JumpCenter;
        var endpoint = selection is not null && _nodes.ContainsKey(selection)
            ? GetNodePosition(selection)
            : origin;
        Vector.IsVisible = endpoint != origin;
        if (Vector.IsVisible)
        {
            Canvas.SetLeft(Vector, origin.X);
            Canvas.SetTop(Vector, origin.Y - Vector.Height / 2);
            Vector.Width = Math.Sqrt(DistanceSquared(origin, endpoint));
            Vector.RenderTransform = new RotateTransform(
                Math.Atan2(endpoint.Y - origin.Y, endpoint.X - origin.X) * 180 / Math.PI);
        }

        foreach (var (option, node) in _nodes)
        {
            node.IsChecked = option == SelectedItem;
        }
    }
}
