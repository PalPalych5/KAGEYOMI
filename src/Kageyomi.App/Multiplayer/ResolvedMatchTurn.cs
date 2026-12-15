
using System.Collections.Generic;
using Kageyomi.Core;

namespace Kageyomi.App.Multiplayer;

/// <summary>
/// Результат разрешения одного окна решений.
/// Не содержит изменяемого состояния игрового ядра.
/// </summary>
internal sealed record ResolvedMatchTurn(
    DecisionWindow ResolvedWindow,
    IReadOnlyList<PlayerChoice> AppliedChoices,
    IReadOnlyList<FrameSnapshot> FrameSnapshots,
    IReadOnlyList<CombatEvent> CombatEvents,
    SimulationStopReason StopReason,
    MatchOutcome Outcome)
{
    public FrameSnapshot FinalSnapshot => FrameSnapshots[^1];

    public DecisionWindow? NextDecisionWindow =>
        FinalSnapshot.ActiveDecisionWindow;
}
