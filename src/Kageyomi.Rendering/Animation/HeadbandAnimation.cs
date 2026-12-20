using Kageyomi.Core;
using Kageyomi.Rendering.Models;

namespace Kageyomi.Rendering.Animation;

/// <summary>Угол изгиба ткани, его изменение за кадр и небольшая волна на концах.</summary>
internal readonly record struct HeadbandMotion(double Bend, double AngularVelocity, double Flutter);

/// <summary>
/// Затухающая визуальная инерция повязки. Один шаг на кадр Core,
/// никакой зависимости от часов UI, частоты рендера или масштаба камеры.
/// </summary>
internal static class HeadbandAnimation
{
    internal static HeadbandMotion Advance(FighterSnapshot source, in RenderFighter current,
        RenderFighter? previous, int frameIndex)
    {
        double unit = SimulationConstants.UnitsPerWorldUnit;
        double dx = source.FrameDisplacement.X / unit * current.Facing;
        double dy = source.FrameDisplacement.Y / unit;

        HeadbandMotion old = default;
        if (previous is { } p && p.Facing == current.Facing)
        {
            old = p.Headband;
            // Учитываем не только перемещение корня, но и движение головы
            // при ударе, уклонении, приземлении и других изменениях позы.
            var before = FighterAnimationResolver.ResolvePose(in p);
            var after = FighterAnimationResolver.ResolvePose(in current);
            dx += after.Head.X - before.Head.X;
            dy += after.Head.Y - before.Head.Y;
        }
        else if (dx == 0 && dy == 0)
        {
            // Начало матча, разрыв истории или разворот: без старого импульса.
            return default;
        }

        // Движение вперёд приподнимает ткань, движение вверх опускает её.
        // Сильные скачки позы ограничиваются, чтобы концы не переворачивались.
        double target = Math.Clamp(3.0 * dx - 2.7 * dy, -.40, .48);
        double velocity = Math.Clamp((old.AngularVelocity + (target - old.Bend) * .23) * .73,
            -.13, .13);
        double bend = Math.Clamp(old.Bend + velocity, -.43, .52);
        if ((bend <= -.43 && velocity < 0) || (bend >= .52 && velocity > 0))
            velocity = 0;

        // Слабое движение воздуха даже в спокойной стойке; разная форма
        // двух концов задаётся при построении контуров.
        double amplitude = .055 + .065 * Math.Clamp(Math.Abs(bend) / .48, 0, 1);
        double flutter = amplitude * Math.Sin(2 * Math.PI * (frameIndex % 26) / 26.0);
        return new HeadbandMotion(bend, velocity, flutter);
    }
}
