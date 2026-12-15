using Avalonia.Media;

namespace Kageyomi.Rendering.Renderers;

internal static class ArenaPalette
{
    internal static readonly IBrush Background = Brush("#1C2530");
    internal static readonly IBrush Outside = Brush("#19212B");
    internal static readonly Pen MinorTick = new(Brush("#82E6D2A8"), 1.1);
    internal static readonly Pen MajorTick = new(Brush("#E6F0D6A4"), 1.75);
    internal static readonly Pen EdgeShadow = new(Brush("#C418110D"), 3.6);
    internal static readonly Pen Edge = new(Brush("#F2EDD098"), 1.8);
    internal static readonly IBrush PlayerOne = Brush("#69B7FF");
    internal static readonly IBrush PlayerTwo = Brush("#FF7070");

    private static IBrush Brush(string color) => new SolidColorBrush(Color.Parse(color));
}
