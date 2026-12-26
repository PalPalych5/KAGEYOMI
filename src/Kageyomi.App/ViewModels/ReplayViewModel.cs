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
public sealed class ReplayViewModel : ReactiveObject
{
    private readonly ReplayPresentation _replay;
    private ReplayPresentationFrame _current;
    private readonly CombatEvent[] _events;
    private readonly int[] _eventCountByPosition;
    private int _displayedEventCount = -1;
    private bool _notifiedPlaying;
    private IReadOnlyList<BattleHistoryEntry> _battleHistory = Array.Empty<BattleHistoryEntry>();
    private string _eventText = string.Empty;

    /// <summary>Каждый реально продвинутый кадр повтора, строго по порядку (включая промежуточные при 2×).</summary>
    internal event Action<ReplayPresentationFrame>? FrameAdvanced;
    /// <summary>Перемотка или перезапуск: позиция изменена без воспроизведения пропущенных кадров.</summary>
    internal event Action<ReplayPresentationFrame>? PositionReset;
    /// <summary>Изменение состояния воспроизведения (старт/пауза/достижение конца).</summary>
    internal event Action<bool>? PlaybackStateChanged;

    public ReplayViewModel(MatchRecord record, string? playerOneName = null, string? playerTwoName = null)
    {
        _replay = new ReplayPresentation(record, playerOneName, playerTwoName);
        _current = _replay.Current;
        // События берём из тех же авторитетных снимков, что и HUD/Rendering.
        // Индекс позволяет выбрать префикс за O(1), не копируя события при seek.
        _eventCountByPosition = new int[_replay.FrameCount];
        var events = new List<CombatEvent>();
        for (int i = 0; i < _replay.FrameCount; i++)
        {
            events.AddRange(record.FrameSnapshots[i].Events);
            _eventCountByPosition[i] = events.Count;
        }
        _events = events.ToArray();
        UpdateChronicle();
    }

    public RenderFrame VisualFrame => _current.RenderFrame;
    internal ReplayPresentationFrame CurrentPresentation => _current;
    public FighterHudDisplay BlueFighter => _current.Hud.BlueFighter;
    public FighterHudDisplay RedFighter => _current.Hud.RedFighter;
    public string Timer => _current.Hud.Timer;
    public int Turn => _current.Hud.Turn;
    public int Frame => _current.Hud.Frame;
    public int FrameCount => _replay.FrameCount;
    public string FrameLabel => $"Кадр {Frame} · {_replay.Position + 1} / {FrameCount}";
    /// <summary>Последние события сыгранного боя до выбранного кадра включительно.</summary>
    public IReadOnlyList<BattleHistoryEntry> BattleHistory => _battleHistory;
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
            Publish(frame);
            PositionReset?.Invoke(frame);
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
        Publish(frame);
        PositionReset?.Invoke(frame);
        NotifyPlayback();
    }

    internal void Advance(TimeSpan elapsed, Action<RenderFrame>? presentFrame = null)
    {
        bool wasPlaying = IsPlaying;
        var frames = _replay.Advance(elapsed);
        if (frames.Count > 0)
        {
            // Автокамере нужны последовательные кадры даже при 2× или задержке UI.
            // Аудио получает каждый кадр по порядку; HUD и подпись событий публикуются
            // один раз для последнего кадра.
            foreach (var frame in frames)
            {
                FrameAdvanced?.Invoke(frame);
                presentFrame?.Invoke(frame.RenderFrame);
            }
            Publish(frames[^1]);
        }
        if (wasPlaying != IsPlaying) NotifyPlayback();
    }

    private void Publish(ReplayPresentationFrame frame)
    {
        var previous = _current;
        _current = frame;
        UpdateChronicle();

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
        bool playing = IsPlaying;
        if (_notifiedPlaying != playing)
        {
            _notifiedPlaying = playing;
            PlaybackStateChanged?.Invoke(playing);
        }
    }

    private void UpdateChronicle()
    {
        int count = _eventCountByPosition[_replay.Position];
        if (count == _displayedEventCount)
            return; // Между событиями хроника остаётся неизменной.

        _displayedEventCount = count;
        var prefix = new ArraySegment<CombatEvent>(_events, 0, count);
        _battleHistory = BattleHistoryFormatter.Format(prefix, BlueFighter.Name, RedFighter.Name);
        var text = string.Join(" · ", _battleHistory.Select(e => $"{e.FrameIndex}: {e.PlainText}"));
        bool textChanged = _eventText != text;
        _eventText = text;
        this.RaisePropertyChanged(nameof(BattleHistory));
        if (textChanged)
            this.RaisePropertyChanged(nameof(EventText));
    }
}
