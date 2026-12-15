using YomiLite.Core;

namespace YomiLite.Rendering.Animation;

/// <summary>Время клипа в игровых кадрах, независимо от скорости показа.</summary>
internal readonly record struct ActionAnimationTime(
    ActionDefinition Definition,
    int CompletedFrames,
    MovePhase SamplePhase,
    int PhaseElapsedFrames,
    int PhaseDurationFrames)
{
    public double PhaseProgress => PhaseDurationFrames > 0
        ? (double)PhaseElapsedFrames / PhaseDurationFrames : 0;
    public double Progress => Definition.TotalFrames > 0
        ? (double)CompletedFrames / Definition.TotalFrames : 0;
}

internal static class FighterAnimationClock
{
    private static readonly DefaultActionCatalog Catalog = new();

    public static ActionAnimationTime? GetTime(FighterSnapshot fighter)
    {
        if (fighter.CurrentActionId is not { } id || Catalog.GetById(id) is not { } action)
            return null;
        return Sample(action, fighter.MoveFrame);
    }

    // MoveFrame — количество выполненных кадров. На границе фаз сохраняем
    // конечную позу предыдущей фазы; MovePhase из Core описывает следующий шаг.
    // Это время визуального клипа, а не определение активных хитбоксов.
    internal static ActionAnimationTime Sample(ActionDefinition action, int completedFrames)
    {
        int startup = action.StartupFrames;
        int active = action.ActiveFrames;
        int recovery = action.RecoveryFrames;
        int elapsed = Math.Clamp(completedFrames, 0, action.TotalFrames);
        if (startup > 0 && elapsed <= startup)
            return new(action, elapsed, MovePhase.Startup, elapsed, startup);
        if (active > 0 && elapsed <= startup + active)
            return new(action, elapsed, MovePhase.Active, elapsed - startup, active);
        if (recovery > 0)
            return new(action, elapsed, MovePhase.Recovery, elapsed - startup - active, recovery);
        return new(action, elapsed, MovePhase.None, 0, 0);
    }
}
