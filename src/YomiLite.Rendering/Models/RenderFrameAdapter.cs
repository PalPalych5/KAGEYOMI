using YomiLite.Core;
using YomiLite.Rendering.Animation;

namespace YomiLite.Rendering.Models;

/// <summary>Проецирует снимок Core в систему координат сцены.</summary>
public static class RenderFrameAdapter
{
    private const double DefaultPresentationHeight = 6;

    public static RenderFrame FromSnapshot(FrameSnapshot snapshot) => FromSnapshot(snapshot, null);

    /// <summary>
    /// Для точной последовательной проекции передаётся предыдущий визуальный кадр.
    /// При разрыве последовательности история сбрасывается. Для точного seek
    /// используйте RenderFrameTimeline, построенный с начального кадра или с точной опоры.
    /// </summary>
    public static RenderFrame FromSnapshot(FrameSnapshot snapshot, RenderFrame? previous)
    {
        if (previous is { } p && !IsSuccessor(snapshot, p)) previous = null;

        return new RenderFrame(
            FrameIndex: snapshot.FrameIndex,
            WorldLeft: ToWorldUnits(snapshot.Arena.LeftBound),
            WorldRight: ToWorldUnits(snapshot.Arena.RightBound),
            WorldFloorY: ToWorldUnits(snapshot.Arena.FloorY),
            ArenaHeight: DefaultPresentationHeight,
            Player1: FighterAnimationResolver.Resolve(snapshot.Player1, previous?.Player1, snapshot.FrameIndex),
            Player2: FighterAnimationResolver.Resolve(snapshot.Player2, previous?.Player2, snapshot.FrameIndex));
    }

    internal static bool IsSuccessor(FrameSnapshot snapshot, RenderFrame previous) =>
        (long)previous.FrameIndex + 1 == snapshot.FrameIndex &&
        previous.WorldLeft == ToWorldUnits(snapshot.Arena.LeftBound) &&
        previous.WorldRight == ToWorldUnits(snapshot.Arena.RightBound) &&
        previous.WorldFloorY == ToWorldUnits(snapshot.Arena.FloorY);

    private static double ToWorldUnits(int coordinate) =>
        coordinate / (double)SimulationConstants.UnitsPerWorldUnit;
}
