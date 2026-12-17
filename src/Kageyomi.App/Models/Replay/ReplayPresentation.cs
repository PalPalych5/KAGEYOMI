using System;
using System.Collections.Generic;
using Kageyomi.Core;
using Kageyomi.Rendering.Models;

namespace Kageyomi.App.Models.Replay;

/// <summary>
/// Согласованные данные одного отображаемого кадра повтора.
/// События принадлежат именно этому кадру, независимо от направления перемотки.
/// </summary>
internal sealed record ReplayPresentationFrame(
    FrameSnapshot Snapshot,
    RenderFrame RenderFrame,
    BattleHudState Hud)
{
    public IReadOnlyList<CombatEvent> Events => Snapshot.Events;
}

/// <summary>
/// Связывает время повтора с Rendering и HUD, не обращаясь к симуляции.
/// Визуальная проекция кэшируется последовательно от начала матча:
/// произвольный переход не теряет историю анимаций.
/// Вызывается из потока владельца, без собственного таймера.
/// </summary>
internal sealed class ReplayPresentation
{
    private readonly ReplayController _controller;
    private readonly RenderFrame[] _visualFrames;
    private readonly string? _playerOneName;
    private readonly string? _playerTwoName;
    private int _projectedThrough = -1;

    public ReplayPresentation(
        MatchRecord record,
        string? playerOneName = null,
        string? playerTwoName = null)
    {
        _controller = new ReplayController(record, SimulationConstants.FramesPerSecond);
        _visualFrames = new RenderFrame[_controller.FrameCount];
        _playerOneName = playerOneName;
        _playerTwoName = playerTwoName;
    }

    public int Position => _controller.Position;
    public int FrameCount => _controller.FrameCount;
    public int FramesPerSecond => _controller.FramesPerSecond;
    public bool IsPlaying => _controller.IsPlaying;
    public bool IsAtEnd => _controller.IsAtEnd;
    public double Speed => _controller.Speed;

    /// <summary>
    /// Текущий кадр, готовый для сопоставления с HUD и прямой передачи
    /// в BattleSceneControl.Frame (не в Snapshot).
    /// </summary>
    public ReplayPresentationFrame Current => GetPresentation(Position);

    public void Play() => _controller.Play();
    public void Pause() => _controller.Pause();
    public void SetSpeed(double speed) => _controller.SetSpeed(speed);

    public ReplayPresentationFrame Seek(int position)
    {
        _controller.Seek(position);
        return Current;
    }

    public ReplayPresentationFrame Restart()
    {
        _controller.Restart();
        return Current;
    }

    /// <summary>
    /// Возвращает данные всех новых кадров, без пропуска событий между ними.
    /// При отсутствии продвижения возвращает пустой список.
    /// </summary>
    public IReadOnlyList<ReplayPresentationFrame> Advance(TimeSpan elapsed)
    {
        int first = Position + 1;
        var advanced = _controller.Advance(elapsed);

        if (advanced.Count == 0)
            return Array.Empty<ReplayPresentationFrame>();

        var result = new ReplayPresentationFrame[advanced.Count];
        for (int i = 0; i < result.Length; i++)
            result[i] = GetPresentation(first + i);

        return result;
    }

    private ReplayPresentationFrame GetPresentation(int position)
    {
        // Даже при первом переходе далеко вперёд вычисляем пропущенный
        // визуальный префикс. Дальнейшие переходы назад используют кэш.
        while (_projectedThrough < position)
        {
            int next = _projectedThrough + 1;
            RenderFrame? previous = next == 0 ? null : _visualFrames[next - 1];
            _visualFrames[next] = RenderFrameAdapter.FromSnapshot(
                _controller.Frames[next], previous);
            _projectedThrough = next;
        }

        var snapshot = _controller.Frames[position];
        return new ReplayPresentationFrame(
            snapshot,
            _visualFrames[position],
            BattleHudState.FromSnapshot(snapshot, _playerOneName, _playerTwoName));
    }
}
