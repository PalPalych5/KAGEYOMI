using System.Collections;
using Kageyomi.Core;

namespace Kageyomi.Rendering.Models;

/// <summary>Один активный визуальный эффект; Age отсчитывается в игровых кадрах.</summary>
public readonly record struct RenderCombatEffect(
    CombatEventType Type, PlayerId ActorId, PlayerId? TargetId,
    double X, double Y, int Age)
{
    /// <summary>Горизонтальное направление атаки в момент контакта (-1 или +1).
    /// Ноль для ненаправленных эффектов и старого демонстрационного режима.</summary>
    public int DirectionX { get; init; }

    internal const int ParryFlashFrames = 5;

    public const int HitDurationFrames = 18;

    public int DurationFrames => Type switch
    {
        CombatEventType.Hit or CombatEventType.Trade => HitDurationFrames,
        CombatEventType.Block => 14,
        CombatEventType.Parry => 20,
        CombatEventType.Clash => 16,
        CombatEventType.Burst => 24,
        _ => 0
    };
    public bool IsVisible => Age >= 0 && Age < DurationFrames &&
        double.IsFinite(X) && double.IsFinite(Y);
}

/// <summary>
/// Неизменяемый список с равенством по содержимому: две одинаковые проекции
/// должны давать равные RenderFrame, даже если созданы независимо.
/// </summary>
public sealed class RenderCombatEffects : IReadOnlyList<RenderCombatEffect>, IEquatable<RenderCombatEffects>
{
    private readonly RenderCombatEffect[] _items;

    internal RenderCombatEffects(IEnumerable<RenderCombatEffect> items) => _items = items.ToArray();

    public int Count => _items.Length;
    public RenderCombatEffect this[int index] => _items[index];
    public IEnumerator<RenderCombatEffect> GetEnumerator() =>
        ((IEnumerable<RenderCombatEffect>)_items).GetEnumerator();
    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();

    public bool Equals(RenderCombatEffects? other) =>
        ReferenceEquals(this, other) || (other is not null && _items.AsSpan().SequenceEqual(other._items));
    public override bool Equals(object? obj) => obj is RenderCombatEffects other && Equals(other);
    public override int GetHashCode()
    {
        var hash = new HashCode();
        foreach (var item in _items) hash.Add(item);
        return hash.ToHashCode();
    }
}
