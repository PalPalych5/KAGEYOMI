using System;
using System.Collections.Generic;
using System.Linq;
using Kageyomi.App.Models;
using Kageyomi.App.Models.Replay;
using Kageyomi.Core;
using Kageyomi.Rendering.Models;
using ReactiveUI;

namespace Kageyomi.App.ViewModels;

/// <summary>Модель экрана повтора. Не управляет состоянием сыгранного матча.</summary>
public sealed class ReplayViewModel : ViewModelBase
{
    private readonly ReplayPresentation _replay;
    private ReplayPresentationFrame _current;
    private string _eventText = string.Empty;

    public ReplayViewModel(MatchRecord record, string? playerOneName = null, string? playerTwoName = null)
    {
        _replay = new ReplayPresentation(record, playerOneName, playerTwoName);
        _current = _replay.Current;
        _eventText = FormatEvents(_current.Events);
    }

    public RenderFrame VisualFrame => _current.RenderFrame;
    public FighterHudDisplay BlueFighter => _current.Hud.BlueFighter;
    public FighterHudDisplay RedFighter => _current.Hud.RedFighter;
    public string Timer => _current.Hud.Timer;
    public int Turn => _current.Hud.Turn;
    public int Frame => _current.Hud.Frame;
    public int FrameCount => _replay.FrameCount;
    public string FrameLabel => $"Кадр {Frame} · {_replay.Position + 1} / {FrameCount}";
    public string EventText => _eventText;
    public bool IsPlaying => _replay.IsPlaying;
    public bool CanPlay => IsPlaying || !_replay.IsAtEnd;
    public string PlayPauseLabel => IsPlaying ? "Пауза" : "Воспроизвести";

    public double LastPosition => Math.Max(1, FrameCount - 1);
    public bool CanSeek => FrameCount > 1;

    public double SeekPosition
    {
        get => _replay.Position;
        set
        {
            if (!double.IsFinite(value)) return;
            int position = (int)Math.Round(Math.Clamp(value, 0, FrameCount - 1));
            if (position == _replay.Position) return;
            var frame = _replay.Seek(position);
            Publish(frame, frame.Events);
            NotifyPlayback();
        }
    }

    public int SpeedIndex
    {
        get => _replay.Speed == 0.5 ? 0 : _replay.Speed == 2 ? 2 : 1;
        set
        {
            if (value is < 0 or > 2 || value == SpeedIndex) return;
            _replay.SetSpeed(value == 0 ? 0.5 : value == 2 ? 2 : 1);
            this.RaisePropertyChanged(nameof(SpeedIndex));
        }
    }

    internal void TogglePlayback()
    {
        if (IsPlaying) _replay.Pause();
        else _replay.Play();
        NotifyPlayback();
    }

    internal void Pause()
    {
        if (!IsPlaying) return;
        _replay.Pause();
        NotifyPlayback();
    }

    internal void Restart()
    {
        var frame = _replay.Restart();
        Publish(frame, frame.Events);
        NotifyPlayback();
    }

    internal void Advance(TimeSpan elapsed, Action<RenderFrame>? presentFrame = null)
    {
        bool wasPlaying = IsPlaying;
        var frames = _replay.Advance(elapsed);
        if (frames.Count > 0)
        {
            // Автокамере нужны последовательные кадры даже при 2x или задержке UI.
            // HUD и подпись событий публикуются один раз для последнего кадра.
            if (presentFrame is not null)
                foreach (var frame in frames)
                    presentFrame(frame.RenderFrame);
            // Проекция обработала все кадры; HUD соответствует последнему.
            // События промежуточных кадров сохраняем в подписи даже при 2x.
            var events = frames.SelectMany(frame => frame.Events).ToArray();
            Publish(frames[^1], events, keepPreviousEvent: true);
        }
        if (wasPlaying != IsPlaying) NotifyPlayback();
    }

    private void Publish(ReplayPresentationFrame frame, IReadOnlyList<CombatEvent> events,
        bool keepPreviousEvent = false)
    {
        var previous = _current;
        _current = frame;
        if (!keepPreviousEvent || events.Count > 0)
        {
            _eventText = FormatEvents(events);
            this.RaisePropertyChanged(nameof(EventText));
        }

        this.RaisePropertyChanged(nameof(VisualFrame));
        if (previous.Hud.BlueFighter != frame.Hud.BlueFighter)
            this.RaisePropertyChanged(nameof(BlueFighter));
        if (previous.Hud.RedFighter != frame.Hud.RedFighter)
            this.RaisePropertyChanged(nameof(RedFighter));
        if (previous.Hud.Timer != frame.Hud.Timer)
            this.RaisePropertyChanged(nameof(Timer));
        if (previous.Hud.Turn != frame.Hud.Turn)
            this.RaisePropertyChanged(nameof(Turn));
        this.RaisePropertyChanged(nameof(Frame));
        this.RaisePropertyChanged(nameof(FrameLabel));
        this.RaisePropertyChanged(nameof(SeekPosition));
    }

    private void NotifyPlayback()
    {
        this.RaisePropertyChanged(nameof(IsPlaying));
        this.RaisePropertyChanged(nameof(CanPlay));
        this.RaisePropertyChanged(nameof(PlayPauseLabel));
    }

    private string FormatEvents(IReadOnlyList<CombatEvent> events)
    {
        // Используем тот же перевод действий и имена, что и в хронике боя.
        var entries = BattleHistoryFormatter.Format(events, _current.Hud.BlueFighter.Name,
            _current.Hud.RedFighter.Name);
        return entries.Count > 0
            ? string.Join(" · ", entries.Select(e => $"{e.FrameIndex}: {e.PlainText}"))
            : string.Join(" · ", events.Select(e => $"{e.FrameIndex}: {e.Message ?? e.Type.ToString()}"));
    }
}
