using System.Collections.Generic;
using Kageyomi.App.Models;
using Kageyomi.Core;
using ReactiveUI;

namespace Kageyomi.App.ViewModels;

/// <summary>
/// Состояние экрана результатов матча для биндинга. Все подписи и значения вычисляются
/// один раз из <see cref="MatchResultSummary"/>; экран не запрашивает Core и не меняет матч.
/// </summary>
public class ResultsViewModel(
    FrameSnapshot finalSnapshot,
    string playerOneName,
    string playerTwoName,
    bool isTraining = false,
    bool canReplay = false,
    bool isNetworked = false) : ReactiveObject
{
    private bool _localRematchRequested;
    private bool _opponentRematchRequested;
    private bool _isDisconnected;
    private string? _disconnectReason;

    public bool IsNetworked => Summary.IsNetworked;

    public bool LocalRematchRequested => _localRematchRequested;
    public bool OpponentRematchRequested => _opponentRematchRequested;
    public bool IsDisconnected => _isDisconnected;

    public bool CanRequestRematch => !IsNetworked || (!_isDisconnected && !_localRematchRequested);

    public string RematchButtonLabel
    {
        get
        {
            if (!IsNetworked)
                return "Реванш";
            if (_localRematchRequested)
                return "Ожидание…";
            if (_opponentRematchRequested)
                return "Принять реванш";
            return "Реванш";
        }
    }

    public string RematchStatusText
    {
        get
        {
            if (!IsNetworked)
                return string.Empty;
            if (_isDisconnected)
                return string.IsNullOrWhiteSpace(_disconnectReason) ? "Соперник отключился." : _disconnectReason;
            if (_localRematchRequested)
                return "Ожидание согласия соперника…";
            if (_opponentRematchRequested)
                return "Соперник предлагает реванш.";
            return string.Empty;
        }
    }

    public bool HasRematchStatus => !string.IsNullOrWhiteSpace(RematchStatusText);

    internal void UpdateNetworkRematchState(
        bool localRequested,
        bool opponentRequested,
        bool isDisconnected,
        string? disconnectReason)
    {
        if (!IsNetworked)
            return;

        if (_localRematchRequested == localRequested &&
            _opponentRematchRequested == opponentRequested &&
            _isDisconnected == isDisconnected &&
            _disconnectReason == disconnectReason)
        {
            return;
        }

        _localRematchRequested = localRequested;
        _opponentRematchRequested = opponentRequested;
        _isDisconnected = isDisconnected;
        _disconnectReason = disconnectReason;

        this.RaisePropertyChanged(nameof(LocalRematchRequested));
        this.RaisePropertyChanged(nameof(OpponentRematchRequested));
        this.RaisePropertyChanged(nameof(IsDisconnected));
        this.RaisePropertyChanged(nameof(CanRequestRematch));
        this.RaisePropertyChanged(nameof(RematchButtonLabel));
        this.RaisePropertyChanged(nameof(RematchStatusText));
        this.RaisePropertyChanged(nameof(HasRematchStatus));
    }

    public MatchResultSummary Summary { get; } = MatchResultSummary.FromSnapshot(finalSnapshot, playerOneName, playerTwoName, isTraining, isNetworked);

    public bool CanReplay { get; } = canReplay;

    public string Eyebrow => Summary.Eyebrow;

    public string EyebrowCaption => Summary.Eyebrow.ToUpperInvariant();

    public string OutcomeTitle => Summary.OutcomeTitle;

    public string OutcomeLine => Summary.OutcomeLine;

    public string OutcomeHeadline => Summary.OutcomeHeadline;

    public string ReasonText => Summary.ReasonText;

    public string ReasonCaption => Summary.ReasonText.ToUpperInvariant();

    public string PlayerOneName => Summary.PlayerOneName;

    public string PlayerTwoName => Summary.PlayerTwoName;

    public string PlayerOneHealth => Summary.PlayerOneHealthText;

    public string PlayerTwoHealth => Summary.PlayerTwoHealthText;

    /// <summary>Потерянное первым бойцом здоровье для показа (например «28»).</summary>
    public string PlayerOneDamage => Summary.PlayerOneDamageText;

    /// <summary>Потерянное вторым бойцом здоровье для показа (например «28»).</summary>
    public string PlayerTwoDamage => Summary.PlayerTwoDamageText;

    public int PlayerOneHealthValue => Summary.PlayerOneHealth;

    public int PlayerTwoHealthValue => Summary.PlayerTwoHealth;

    public int PlayerOneMaxHealthValue => Summary.PlayerOneMaxHealth;

    public int PlayerTwoMaxHealthValue => Summary.PlayerTwoMaxHealth;

    public int PlayerOneDamageValue => Summary.PlayerOneDamage;

    public int PlayerTwoDamageValue => Summary.PlayerTwoDamage;

    public double PlayerOneHealthFraction => Summary.PlayerOneHealthFraction;

    public double PlayerTwoHealthFraction => Summary.PlayerTwoHealthFraction;

    public bool PlayerOneWon => Summary.PlayerOneWon;

    public bool PlayerTwoWon => Summary.PlayerTwoWon;

    public bool IsDraw => Summary.IsDraw;

    public bool IsTraining => Summary.IsTraining;

    public MatchResultOutcome Outcome => Summary.Outcome;

    public MatchResultReason Reason => Summary.Reason;

    public string? WinnerName => Summary.WinnerName;

    public int Frames => Summary.Frames;

    public int Turns => Summary.Turns;

    public double DurationSeconds => Summary.DurationSeconds;

    public string TurnsValue => Summary.TurnsValue;

    public string FramesValue => Summary.FramesValue;

    public string TimeValue => Summary.TimeValue;

    public string TurnsLabel => Summary.TurnsLabel;

    public string FramesLabel => Summary.FramesLabel;

    public string TimeLabel => Summary.TimeLabel;

    public IReadOnlyList<ResultStat> ResultStats => Summary.ResultStats;
}
