namespace Kageyomi.Rendering.Models;

/// <summary>
/// Базовые визуальные позы персонажа.
/// Не определяет правила игровой симуляции.
/// </summary>
public enum FighterPoseKind : byte
{
    Idle,
    Move,
    Jump,
    Attack,
    Block,
    Hitstun
}