using Avalonia.Media;

namespace YomiLite.Rendering.Renderers;

internal static class ArenaPalette
{
    internal static readonly IBrush Background = Brush("#1C2530");
    internal static readonly IBrush Outside = Brush("#19212B");
    internal static readonly Pen GridShadow = new(Brush("#491E100B"), 1.65);
    internal static readonly Pen Grid = new(Brush("#78FFE1A8"), .6);
    internal static readonly Pen Tick = new(Brush("#C5FFDA94"), 1);
    internal static readonly Pen EdgeShadow = new(Brush("#D62D120B"), 4);
    internal static readonly Pen Edge = new(Brush("#F3FFCA77"), 1.8);
    internal static readonly IBrush PlayerOne = Brush("#69B7FF");
    internal static readonly IBrush PlayerTwo = Brush("#FF7070");

    private static IBrush Brush(string color) => new SolidColorBrush(Color.Parse(color));
}
