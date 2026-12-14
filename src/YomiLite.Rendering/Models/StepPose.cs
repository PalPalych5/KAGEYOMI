using Avalonia;

namespace YomiLite.Rendering.Models;

/// <summary>
/// Визуальный снимок короткого шага. Стопы заданы относительно
/// точки привязки бойца в локальной системе (вперёд = +X, вверх = +Y).
/// Не является частью игровой физики.
/// </summary>
public readonly record struct StepPose(
    Point FrontFoot,
    Point RearFoot,
    double HipHeight,
    double Lean,
    double ArmSwing);
