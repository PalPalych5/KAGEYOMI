using System.Collections;
using Kageyomi.Core;

namespace Kageyomi.Rendering.Models;

/// <summary>Проекция текущего снаряда Core в игровые единицы. Не выполняет симуляцию.</summary>
public readonly record struct RenderProjectile(
    int Id, PlayerId OwnerId, double X, double Y, double VelocityX, double VelocityY,
    double HitboxLeft, double HitboxBottom, double HitboxWidth, double HitboxHeight)
{
    public bool IsVisible => HitboxWidth > 0 && HitboxHeight > 0 &&
        double.IsFinite(HitboxLeft) && double.IsFinite(HitboxBottom) &&
        double.IsFinite(HitboxWidth) && double.IsFinite(HitboxHeight) &&
        double.IsFinite(HitboxLeft + HitboxWidth) && double.IsFinite(HitboxBottom + HitboxHeight) &&
        double.IsFinite(X) && double.IsFinite(Y) && double.IsFinite(VelocityX) && double.IsFinite(VelocityY);
}

/// <summary>Неизменяемый набор снарядов кадра, сравниваемый по содержимому.</summary>
public sealed class RenderProjectiles : IReadOnlyList<RenderProjectile>, IEquatable<RenderProjectiles>
{
    private readonly RenderProjectile[] _items;

    private RenderProjectiles(RenderProjectile[] items) => _items = items;

    internal static RenderProjectiles? FromSnapshot(FrameSnapshot snapshot)
    {
        if (snapshot.Projectiles.Count == 0) return null;
        var items = new RenderProjectile[snapshot.Projectiles.Count];
        const double unit = SimulationConstants.UnitsPerWorldUnit;
        for (int i = 0; i < items.Length; i++)
        {
            var p = snapshot.Projectiles[i];
            var box = p.WorldHitbox;
            items[i] = new RenderProjectile(p.Id, p.OwnerId,
                p.Position.X / unit, p.Position.Y / unit,
                p.Velocity.X / unit, p.Velocity.Y / unit,
                box.X / unit, box.Y / unit, box.Width / unit, box.Height / unit);
        }
        return new RenderProjectiles(items);
    }

    public int Count => _items.Length;
    public RenderProjectile this[int index] => _items[index];
    public IEnumerator<RenderProjectile> GetEnumerator() =>
        ((IEnumerable<RenderProjectile>)_items).GetEnumerator();
    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
    public bool Equals(RenderProjectiles? other) =>
        ReferenceEquals(this, other) || (other is not null && _items.AsSpan().SequenceEqual(other._items));
    public override bool Equals(object? obj) => obj is RenderProjectiles other && Equals(other);
    public override int GetHashCode()
    {
        var hash = new HashCode();
        foreach (var item in _items) hash.Add(item);
        return hash.ToHashCode();
    }
}
