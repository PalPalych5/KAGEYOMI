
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

    public FighterLayer()
    {
        IsHitTestVisible = false;
    }

    public void UpdateFrame(in RenderFrame frame)
    {
        bool changed = _frame.Player1 != frame.Player1 || _frame.Player2 != frame.Player2;

        _frame = frame;

        if (changed)
            InvalidateVisual();
    }

    public void UpdateCamera(in CoordinateTransform camera)
    {
        _camera = camera;
        InvalidateVisual();
    }

    public override void Render(DrawingContext context)
    {
        base.Render(context);

        if (!_camera.IsValid)
            return;

        _renderer.Draw(
            context,
            in _camera,
            _frame.Player1.X,
            _frame.Player1.Y,
            _frame.Player1.Facing,
            _frame.Player1.Pose,
            _frame.Player1.FromPose,
            _frame.Player1.PoseBlend,
            _frame.Player1.WalkFrame,
            _frame.Player1.AnimationProgress,
            isPlayerOne: true);

        _renderer.Draw(
            context,
            in _camera,
            _frame.Player2.X,
            _frame.Player2.Y,
            _frame.Player2.Facing,
            _frame.Player2.Pose,
            _frame.Player2.FromPose,
            _frame.Player2.PoseBlend,
            _frame.Player2.WalkFrame,
            _frame.Player2.AnimationProgress,
            isPlayerOne: false);
    }
}
