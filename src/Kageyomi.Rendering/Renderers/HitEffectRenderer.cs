using Avalonia.Media;
using Kageyomi.Core;
using Kageyomi.Rendering.Geometry;
using Kageyomi.Rendering.Models;

namespace Kageyomi.Rendering.Renderers;

/// <summary>Совместимость с низкоуровневым демонстрационным Impact.</summary>
internal sealed class HitEffectRenderer
{
    public void Draw(DrawingContext context, in CoordinateTransform transform, in RenderImpact impact)
    {
        var effect = new RenderCombatEffect(CombatEventType.Hit, PlayerId.Player1, null,
            impact.X, impact.Y, impact.Age) { DirectionX = 1 };
        ContactEffectRenderer.Draw(context, in transform, in effect);
    }
}
