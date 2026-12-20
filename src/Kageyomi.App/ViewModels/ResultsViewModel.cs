using System.Collections.Generic;
using Kageyomi.App.Models;
using Kageyomi.Core;
using ReactiveUI;

namespace Kageyomi.App.ViewModels;

/// <summary>
/// Состояние экрана результатов матча для биндинга. Все подписи и значения вычисляются
/// один раз из <see cref="MatchResultSummary"/>; экран не запрашивает Core и не меняет матч.
/// </summary>
public sealed class ResultsViewModel : ViewModelBase
{
    private bool _localRematchRequested;
    private bool _opponentRematchRequested;
    private bool _isDisconnected;
    private string? _disconnectReason;

    /// <param name="finalSnapshot">Финальный снимок завершённого матча (с заполненным <see cref="FrameSnapshot.Outcome"/>).</param>
    /// <param name="playerOneName">Имя первого бойца; пустое значение заменяется на «Игрок 1».</param>
    /// <param name="playerTwoName">Имя второго бойца; пустое значение заменяется на «Игрок 2».</param>
    /// <param name="isTraining">Матч был тренировкой: меняет только надпись-контекст.</param>
    /// <param name="canReplay">Доступен ли повтор; при false кнопка повтора скрыта и событие не поднимается.</param>
    /// <param name="isNetworked">Матч был сетевым (LAN): включает двухсторонний статус реванша.</param>
    public ResultsViewModel(
        FrameSnapshot finalSnapshot,
        string playerOneName,
        string playerTwoName,
        bool isTraining = false,
        bool canReplay = false,
        bool isNetworked = false)
    {
        Summary = MatchResultSummary.FromSnapshot(finalSnapshot, playerOneName, playerTwoName, isTraining, isNetworked);
        CanReplay = canReplay;
    }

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

    /// <summary>Полный итог матча; доступен, если экрану нужны дополнительные поля модели.</summary>
    public MatchResultSummary Summary { get; }

    /// <summary>Можно ли предложить просмотр повтора. Интеграция с записью повтора появится отдельно.</summary>
    public bool CanReplay { get; }

    /// <summary>Надпись-контекст: «Локальный матч» или «Тренировка».</summary>
    public string Eyebrow => Summary.Eyebrow;

    /// <summary>Надпись-контекст прописными для набора над исходом: «ЛОКАЛЬНЫЙ МАТЧ» или «ТРЕНИРОВКА».</summary>
    public string EyebrowCaption => Summary.Eyebrow.ToUpperInvariant();

    /// <summary>Крупный заголовок исхода: «Победа» или «Ничья».</summary>
    public string OutcomeTitle => Summary.OutcomeTitle;

    /// <summary>Кто победил («Победитель — имя») или «Силы равны» при ничьей.</summary>
    public string OutcomeLine => Summary.OutcomeLine;

    /// <summary>
    /// Имя победителя для строки под заголовком; при ничьей пуста. Служебная метка
    /// «Победитель» в визуальную строку не входит; полное имя остаётся в модели.
    /// </summary>
    public string OutcomeHeadline => Summary.OutcomeHeadline;

    /// <summary>Причина завершения: «Нокаут», «Время вышло» или «Ничья по времени».</summary>
    public string ReasonText => Summary.ReasonText;

    /// <summary>Причина завершения прописными для сдержанной подписи под исходом: «НОКАУТ» и т. п.</summary>
    public string ReasonCaption => Summary.ReasonText.ToUpperInvariant();

    public string PlayerOneName => Summary.PlayerOneName;

    public string PlayerTwoName => Summary.PlayerTwoName;

    /// <summary>Здоровье первого бойца для показа: например «72 / 100».</summary>
    public string PlayerOneHealth => Summary.PlayerOneHealthText;

    /// <summary>Здоровье второго бойца для показа: например «72 / 100».</summary>
    public string PlayerTwoHealth => Summary.PlayerTwoHealthText;

    /// <summary>Нанесённый первым бойцом урон для показа: например «28».</summary>
    public string PlayerOneDamage => Summary.PlayerOneDamageText;

    /// <summary>Нанесённый вторым бойцом урон для показа: например «28».</summary>
    public string PlayerTwoDamage => Summary.PlayerTwoDamageText;

    /// <summary>Финальное здоровье первого бойца числом (как в снимке).</summary>
    public int PlayerOneHealthValue => Summary.PlayerOneHealth;

    /// <summary>Финальное здоровье второго бойца числом (как в снимке).</summary>
    public int PlayerTwoHealthValue => Summary.PlayerTwoHealth;

    public int PlayerOneMaxHealthValue => Summary.PlayerOneMaxHealth;

    public int PlayerTwoMaxHealthValue => Summary.PlayerTwoMaxHealth;

    public int PlayerOneDamageValue => Summary.PlayerOneDamage;

    public int PlayerTwoDamageValue => Summary.PlayerTwoDamage;

    /// <summary>Доля здоровья первого бойца от 0 до 1 для шкалы.</summary>
    public double PlayerOneHealthFraction => Summary.PlayerOneHealthFraction;

    /// <summary>Доля здоровья второго бойца от 0 до 1 для шкалы.</summary>
    public double PlayerTwoHealthFraction => Summary.PlayerTwoHealthFraction;

    public bool PlayerOneWon => Summary.PlayerOneWon;

    public bool PlayerTwoWon => Summary.PlayerTwoWon;

    public bool IsDraw => Summary.IsDraw;

    public bool IsTraining => Summary.IsTraining;

    public MatchResultOutcome Outcome => Summary.Outcome;

    public MatchResultReason Reason => Summary.Reason;

    /// <summary>Имя победителя либо <c>null</c> при ничьей.</summary>
    public string? WinnerName => Summary.WinnerName;

    /// <summary>Число сыгранных кадров (FrameIndex финального снимка).</summary>
    public int Frames => Summary.Frames;

    /// <summary>Номер последнего хода (TurnIndex финального снимка).</summary>
    public int Turns => Summary.Turns;

    /// <summary>Длительность матча в секундах: кадры / 60.</summary>
    public double DurationSeconds => Summary.DurationSeconds;

    public string TurnsValue => Summary.TurnsValue;

    public string FramesValue => Summary.FramesValue;

    public string TimeValue => Summary.TimeValue;

    /// <summary>Готовая строка статистики «Ходов: N».</summary>
    public string TurnsLabel => Summary.TurnsLabel;

    /// <summary>Готовая строка статистики «Кадров: N».</summary>
    public string FramesLabel => Summary.FramesLabel;

    /// <summary>Готовая строка статистики «Длительность: N с» или «Длительность: N,N с».</summary>
    public string TimeLabel => Summary.TimeLabel;

    /// <summary>Три достоверных показателя матча: ходы, кадры и длительность.</summary>
    public IReadOnlyList<ResultStat> ResultStats => Summary.ResultStats;
}
