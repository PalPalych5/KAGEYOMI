using Avalonia.Controls;
using Avalonia.Media;
using YomiLite.Rendering.Geometry;
using YomiLite.Rendering.Models;
using YomiLite.Rendering.Renderers;

namespace YomiLite.Rendering.Controls.Layers;

internal sealed class FighterLayer : Control
{
    private readonly FighterRenderer _renderer = new();
    private RenderFrame _frame;
    private CoordinateTransform _camera;

    public FighterLayer() => IsHitTestVisible = false;

    public void UpdateFrame(in RenderFrame frame)
    {
        bool changed = _frame.Player1 != frame.Player1 || _frame.Player2 != frame.Player2;
        _frame = frame;
        if (changed) InvalidateVisual();
    }

    public void UpdateCamera(in CoordinateTransform camera)
    {
        _camera = camera;
        InvalidateVisual();
    }

    public override void Render(DrawingContext context)
    {
        base.Render(context);
        if (!_camera.IsValid) return;

        DrawFighter(context, _frame.Player1, true);
        DrawFighter(context, _frame.Player2, false);
    }

    private void DrawFighter(DrawingContext context, in RenderFighter fighter, bool isPlayerOne)
    {
        _renderer.Draw(context, in _camera, fighter.X, fighter.Y, fighter.Facing,
            fighter.Pose, fighter.FromPose, fighter.PoseBlend,
            fighter.WalkFrame, fighter.AnimationProgress, isPlayerOne, fighter.StepPose);
    }
}
