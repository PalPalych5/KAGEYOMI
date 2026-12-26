using System;
using System.Collections.Generic;
using System.Linq;
using Kageyomi.App.Localization;
using Kageyomi.App.ViewModels;
using Kageyomi.Core;

namespace Kageyomi.App.Models;

public static class BattleParameters
{
    public static IReadOnlyList<SpatialOption> Jump { get; } =
    [
        new("Высоко назад", 0, 0), new("Вертикально · высоко", 1, 0), new("Высоко вперёд", 2, 0),
        new("Низко назад", 0, 1), new("Вертикально · низко", 1, 1), new("Низко вперёд", 2, 1)
    ];

    public static IReadOnlyList<SpatialOption> Di { get; } =
    [
        new("Вверх-влево", 0, 0), new("Вверх", 1, 0), new("Вверх-вправо", 2, 0),
        new("Влево", 0, 1), new("Нейтраль", 1, 1), new("Вправо", 2, 1),
        new("Вниз-влево", 0, 2), new("Вниз", 1, 2), new("Вниз-вправо", 2, 2)
    ];

    public static IReadOnlyList<IntensityOption> Intensities { get; } =
        Array.AsReadOnly(new IntensityOption[]
        {
            new(BattleText.Low, 1), new(BattleText.Medium, 2), new(BattleText.High, 3)
        });

    public static IReadOnlyList<MovementPosition> MovementPositions(bool facesRight) =>
        MovementPositions(facesRight, null, null);

    public static IReadOnlyList<MovementPosition> MovementPositions(
        bool facesRight,
        IReadOnlyList<MoveDirection>? allowedDirections,
        IReadOnlyList<MoveIntensity>? allowedIntensities)
    {
        var positions = new List<MovementPosition>();

        void AddDirection(bool pointsLeft, MoveDirection direction, bool highToLow)
        {
            if (allowedDirections is { Count: > 0 } && !allowedDirections.Contains(direction))
                return;

            string name = direction == MoveDirection.Forward ? BattleText.Forward : BattleText.Backward;
            var option = new DirectionOption(name);
            var ordered = highToLow
                ? new[] { Intensities[2], Intensities[1], Intensities[0] }
                : new[] { Intensities[0], Intensities[1], Intensities[2] };

            foreach (var intensity in ordered)
            {
                if (!IsAllowed(intensity.Level, allowedIntensities))
                    continue;
                positions.Add(new MovementPosition(option, intensity, pointsLeft));
            }
        }

        MoveDirection leftDirection = facesRight ? MoveDirection.Backward : MoveDirection.Forward;
        MoveDirection rightDirection = facesRight ? MoveDirection.Forward : MoveDirection.Backward;
        AddDirection(pointsLeft: true, leftDirection, highToLow: true);
        positions.Add(new MovementPosition(null, null));
        AddDirection(pointsLeft: false, rightDirection, highToLow: false);

        return positions.AsReadOnly();
    }

    public static IReadOnlyList<DirectionPosition> DirectionPositions(
        bool facesRight,
        IReadOnlyList<MoveDirection>? allowedDirections)
    {
        var positions = new List<DirectionPosition>();
        if (allowedDirections is not { Count: > 0 })
            return positions;

        void AddDirection(bool pointsLeft, MoveDirection direction, string name)
        {
            if (!allowedDirections.Contains(direction))
                return;
            positions.Add(new DirectionPosition(name, direction, pointsLeft));
        }

        string leftName = facesRight ? BattleText.Backward : BattleText.Forward;
        string rightName = facesRight ? BattleText.Forward : BattleText.Backward;
        MoveDirection leftDirection = facesRight ? MoveDirection.Backward : MoveDirection.Forward;
        MoveDirection rightDirection = facesRight ? MoveDirection.Forward : MoveDirection.Backward;

        AddDirection(pointsLeft: true, leftDirection, leftName);
        AddDirection(pointsLeft: false, rightDirection, rightName);
        return positions.AsReadOnly();
    }

    public static IReadOnlyList<SpatialOption> JumpOptions(
        IReadOnlyList<MoveDirection>? allowedDirections,
        IReadOnlyList<MoveIntensity>? allowedIntensities)
    {
        var options = Jump
            .Where(option =>
                (allowedDirections is not { Count: > 0 } ||
                 allowedDirections.Contains(GetJumpDirection(option))) &&
                (allowedIntensities is not { Count: > 0 } ||
                 allowedIntensities.Contains(GetJumpIntensity(option))))
            .ToArray();
        return options.Length == 0 ? Array.Empty<SpatialOption>() : Array.AsReadOnly(options);
    }

    public static bool TryGetJumpDirection(SpatialOption option, out MoveDirection direction)
    {
        switch (option.X)
        {
            case 0: direction = MoveDirection.Backward; return true;
            case 1: direction = MoveDirection.Neutral; return true;
            case 2: direction = MoveDirection.Forward; return true;
            default: direction = default; return false;
        }
    }

    public static MoveDirection GetJumpDirection(SpatialOption option) =>
        TryGetJumpDirection(option, out var direction)
            ? direction
            : throw new ArgumentOutOfRangeException(nameof(option), option, "Недопустимая горизонталь прыжка.");

    public static bool TryGetJumpIntensity(SpatialOption option, out MoveIntensity intensity)
    {
        switch (option.Y)
        {
            case 0: intensity = MoveIntensity.High; return true;
            case 1: intensity = MoveIntensity.Low; return true;
            default: intensity = default; return false;
        }
    }

    public static MoveIntensity GetJumpIntensity(SpatialOption option) =>
        TryGetJumpIntensity(option, out var intensity)
            ? intensity
            : throw new ArgumentOutOfRangeException(nameof(option), option, "Недопустимая высота прыжка.");

    public static bool TryGetDiDirection(SpatialOption option, out DIDirection direction)
    {
        ArgumentNullException.ThrowIfNull(option);
        switch ((option.X, option.Y))
        {
            case (0, 0): direction = DIDirection.UpLeft; return true;
            case (1, 0): direction = DIDirection.Up; return true;
            case (2, 0): direction = DIDirection.UpRight; return true;
            case (0, 1): direction = DIDirection.Left; return true;
            case (1, 1): direction = DIDirection.Neutral; return true;
            case (2, 1): direction = DIDirection.Right; return true;
            case (0, 2): direction = DIDirection.DownLeft; return true;
            case (1, 2): direction = DIDirection.Down; return true;
            case (2, 2): direction = DIDirection.DownRight; return true;
            default: direction = default; return false;
        }
    }

    /// <summary>
    /// Переводит выбранную в радиальной схеме точку DI в направление Core.
    /// Направления DI задаются в мировых координатах и не зависят от разворота бойца.
    /// </summary>
    public static DIDirection GetDiDirection(SpatialOption option) =>
        TryGetDiDirection(option, out var direction)
            ? direction
            : throw new ArgumentOutOfRangeException(nameof(option), option, "Недопустимое направление DI.");

    /// <summary>Возвращает точку радиальной схемы для направления DI из Core.</summary>
    public static SpatialOption GetDiOption(DIDirection direction)
    {
        (int X, int Y) point = direction switch
        {
            DIDirection.UpLeft => (0, 0),
            DIDirection.Up => (1, 0),
            DIDirection.UpRight => (2, 0),
            DIDirection.Left => (0, 1),
            DIDirection.Neutral => (1, 1),
            DIDirection.Right => (2, 1),
            DIDirection.DownLeft => (0, 2),
            DIDirection.Down => (1, 2),
            DIDirection.DownRight => (2, 2),
            _ => throw new ArgumentOutOfRangeException(nameof(direction), direction, "Неизвестное направление DI.")
        };

        return Di.First(option => option.X == point.X && option.Y == point.Y);
    }

    /// <summary>Текстовая подпись направления DI для HUD и подсказок.</summary>
    public static string GetDiDirectionName(DIDirection direction) => GetDiOption(direction).Name;

    public static bool TryFromIntensityLevel(int level, out MoveIntensity intensity)
    {
        switch (level)
        {
            case 1: intensity = MoveIntensity.Low; return true;
            case 2: intensity = MoveIntensity.Medium; return true;
            case 3: intensity = MoveIntensity.High; return true;
            default: intensity = default; return false;
        }
    }

    public static MoveIntensity FromIntensityLevel(int level) =>
        TryFromIntensityLevel(level, out var intensity)
            ? intensity
            : throw new ArgumentOutOfRangeException(nameof(level), level, "Недопустимый уровень интенсивности.");

    private static bool IsAllowed(int level, IReadOnlyList<MoveIntensity>? allowedIntensities)
    {
        if (allowedIntensities is not { Count: > 0 })
            return true;

        MoveIntensity intensity = FromIntensityLevel(level);
        return allowedIntensities.Contains(intensity);
    }
}

public sealed record SpatialOption(string Name, int X, int Y);
