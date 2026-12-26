using Kageyomi.Core;
using Kageyomi.Rendering.Controls;
using Xunit;

namespace Kageyomi.App.Tests;

[Collection(AvaloniaUiTestCollection.Name)]
public sealed class PredictionSceneTests
{
    [Fact]
    public void GhostFramesDoNotReplaceLiveSnapshotAndAreDiscardedWhenItChanges()
    {
        var engine = new SimulationEngine();
        var state = engine.CreateInitialState();
        var initial = engine.CreateSnapshot(state);
        var prediction = engine.Predict(new PredictionRequest
        {
            BaseState = state,
            HypotheticalChoices =
            [
                new PlayerChoice(PlayerId.Player1, DecisionChoice.StartMove("step", MoveDirection.Forward)),
                new PlayerChoice(PlayerId.Player2, DecisionChoice.StartMove("wait"))
            ]
        });

        var scene = new BattleSceneControl { Snapshot = initial };
        var live = scene.Frame;
        scene.PredictionFrames = prediction.FrameSnapshots;
        Assert.True(scene.HasPrediction);
        Assert.Same(initial, scene.Snapshot);
        Assert.Equal(live, scene.Frame);

        scene.Snapshot = prediction.FrameSnapshots[^1];
        Assert.False(scene.HasPrediction);

        // Даже повторная подача старой гипотезы не рисуется поверх нового кадра.
        scene.PredictionFrames = null;
        scene.PredictionFrames = prediction.FrameSnapshots;
        Assert.False(scene.HasPrediction);
        Assert.Equal(prediction.FrameSnapshots[^1].FrameIndex, scene.Frame.FrameIndex);
    }

    [Fact]
    public void ClearingForecastRemovesGhostsWithoutChangingLiveFrame()
    {
        var engine = new SimulationEngine();
        var state = engine.CreateInitialState();
        var scene = new BattleSceneControl { Snapshot = engine.CreateSnapshot(state) };
        var live = scene.Frame;
        var forecast = engine.Predict(new PredictionRequest
        {
            BaseState = state,
            HypotheticalChoices =
            [
                new PlayerChoice(PlayerId.Player1, DecisionChoice.StartMove("wait")),
                new PlayerChoice(PlayerId.Player2, DecisionChoice.StartMove("wait"))
            ]
        });
        scene.PredictionFrames = forecast.FrameSnapshots;
        Assert.True(scene.HasPrediction);

        scene.PredictionFrames = null;
        Assert.False(scene.HasPrediction);
        Assert.Equal(live, scene.Frame);
    }
}
