using System;
using System.Linq;
using YomiLite.App.Localization;
using System.Collections.Generic;
using YomiLite.App.ViewModels;

namespace YomiLite.App.Models;

internal static class DemoBattleData
{
    private static string? PreviewState =>
        Environment.GetEnvironmentVariable("YOMI_HUD_PREVIEW_STATE")?.Trim();

    private static bool IsPartialPreview =>
        string.Equals(PreviewState, "partial", StringComparison.OrdinalIgnoreCase) ||
        string.Equals(PreviewState, "multidigit", StringComparison.OrdinalIgnoreCase);

    private static bool IsMultiDigitPreview =>
        string.Equals(PreviewState, "multidigit", StringComparison.OrdinalIgnoreCase);

    private static string? PreviewTimer =>
        Environment.GetEnvironmentVariable("YOMI_HUD_PREVIEW_TIMER")?.Trim();

    public static string Timer => !string.IsNullOrEmpty(PreviewTimer)
        ? PreviewTimer
        : IsMultiDigitPreview ? "11:28" : IsPartialPreview ? "00:28" : "00:45";
    public static int Turn => IsMultiDigitPreview ? 128 : IsPartialPreview ? 4 : 1;
    public static int Frame => IsMultiDigitPreview ? 2450 : IsPartialPreview ? 17 : 0;
    public static DemoParticipant BluePlayer { get; } = new(BattleText.PlayerOne, FacesRight: true);
    public static DemoParticipant RedPlayer { get; } = new(BattleText.PlayerTwo, FacesRight: false);
    public static IReadOnlyList<DemoParticipant> RequiredPlayers { get; } =
        Array.AsReadOnly(new[] { BluePlayer, RedPlayer });

    private static string? PreviewResources =>
        Environment.GetEnvironmentVariable("YOMI_HUD_PREVIEW_RESOURCES")?.Trim();

    private static bool TryParsePreviewResources(int playerIndex, out int burst, out int super, out int air, out int cancel)
    {
        burst = super = air = cancel = 0;
        var raw = PreviewResources;
        if (string.IsNullOrEmpty(raw)) return false;
        var sides = raw.Split('|');
        if (sides.Length <= playerIndex) return false;
        var parts = sides[playerIndex].Split(',');
        return parts.Length == 4
            && int.TryParse(parts[0], out burst)
            && int.TryParse(parts[1], out super)
            && int.TryParse(parts[2], out air)
            && int.TryParse(parts[3], out cancel);
    }

    public static FighterHudDisplay BlueFighter => TryParsePreviewResources(0, out var b, out var s, out var a, out var c)
        ? new(BattleText.PlayerOne, IsPartialPreview ? 68 : 100, 100, b, s, a, c)
        : IsPartialPreview
            ? new(BattleText.PlayerOne, 68, 100, 75, 45, 1, 1)
            : new(BattleText.PlayerOne, 100, 100, 100, 0, 1, 2);

    public static FighterHudDisplay RedFighter => TryParsePreviewResources(1, out var b, out var s, out var a, out var c)
        ? new(BattleText.PlayerTwo, IsPartialPreview ? 42 : 100, 100, b, s, a, c)
        : IsPartialPreview
            ? new(BattleText.PlayerTwo, 42, 100, 50, 80, 0, 2)
            : new(BattleText.PlayerTwo, 100, 100, 100, 0, 1, 2);

    public static IReadOnlyList<DirectionOption> Directions { get; } =
        Array.AsReadOnly(new DirectionOption[] { new(BattleText.Forward), new(BattleText.Backward) });
    public static IReadOnlyList<IntensityOption> Intensities { get; } = Array.AsReadOnly(new IntensityOption[] { new(BattleText.Low, 1), new(BattleText.Medium, 2), new(BattleText.High, 3) });

    public static IReadOnlyList<MovementPosition> MovementPositions(bool facesRight)
    {
        var left = Directions[facesRight ? 1 : 0];
        var right = Directions[facesRight ? 0 : 1];

        return Array.AsReadOnly(new MovementPosition[]
        {
            new(left, Intensities[2], PointsLeft: true),
            new(left, Intensities[1], PointsLeft: true),
            new(left, Intensities[0], PointsLeft: true),
            new(null, null),
            new(right, Intensities[0]),
            new(right, Intensities[1]),
            new(right, Intensities[2])
        });
    }
}

internal sealed record DemoParticipant(string Name, bool FacesRight);

public sealed record FighterHudDisplay(
    string Name, int Health, int MaxHealth, int BurstPercent, int SuperPercent, int AirOptions, int FreeCancels)
{
    public string HealthText => string.Format(BattleText.Health, Health, MaxHealth);
    public IEnumerable<int> AirCharges => Enumerable.Range(0, Math.Max(AirOptions, 0));
    public IEnumerable<int> CancelCharges => Enumerable.Range(0, Math.Max(FreeCancels, 0));
    public IEnumerable<int> BurstSegments => Enumerable.Range(0, 4)
        .Select(index => Math.Clamp(BurstPercent - index * 25, 0, 25));
}
