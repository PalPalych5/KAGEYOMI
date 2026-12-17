
namespace Kageyomi.Rendering.Models;

/// <summary>
/// Визуальное представление эффекта попадания.
/// Координаты выражены в игровых единицах.
/// Age — количество кадров с момента попадания.
/// </summary>
public readonly record struct RenderImpact(
    double X,
    double Y,
    int Age)
{
    public const int DurationFrames = 18;

    public bool IsVisible =>
        Age >= 0 &&
        Age < DurationFrames &&
        double.IsFinite(X) &&
        double.IsFinite(Y);
}
