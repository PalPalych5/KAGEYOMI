using System;
using System.Collections.Generic;
using System.Linq;
using ReactiveUI;
using Kageyomi.App.Models;
using Kageyomi.Core;

namespace Kageyomi.App.ViewModels;

/// <summary>
/// Состояние панели прогноза для привязки данных. Панель показывает только то, что передал
/// внешний контроллер: готовый PredictionResult, базовый снимок и выбранную гипотезу.
/// Расчёт прогноза, набор доступных гипотез и подписи действий остаются за контроллером (Issue #40).
/// </summary>
public sealed class PredictionPanelViewModel : ViewModelBase
{
    public const string DefaultEmptyStateText = "Прогноз ещё не рассчитан.";
    public const string StaleMessage = "Условия изменились — прогноз устарел. Выполните расчёт заново.";
    public const string NoOpponentOptionsMessage = "Нет доступных гипотез.";

    private IReadOnlyList<PredictionHypothesis> _opponentOptions = Array.Empty<PredictionHypothesis>();
    private PredictionHypothesis? _selectedOpponent;
    private PredictionPresentation _forecast = PredictionPresentation.None;
    private PlayerId _activePlayerId = PlayerId.Player1;
    private string? _playerName;
    private string? _opponentName;
    private string _emptyStateText = DefaultEmptyStateText;
    private bool _isStale;
    private PredictionResult? _forecastResult;
    private FrameSnapshot? _forecastBaseSnapshot;
    private string? _forecastPlayerActionName;
    private string? _forecastOpponentActionName;

    /// <summary>
    /// Событие для будущего контроллера: выбранная гипотеза соперника изменилась
    /// (null — выбор снят). Панель не подписывается на игровые сессии и сама прогноз не считает.
    /// </summary>
    public event EventHandler<PredictionHypothesis?>? OpponentChanged;

    /// <summary>
    /// Игрок, с позиции которого строится и показывается прогноз.
    /// Имена по умолчанию и подписи исхода выбираются относительно этого идентификатора.
    /// </summary>
    public PlayerId ActivePlayerId
    {
        get => _activePlayerId;
        set => ChangeActivePlayerId(value, rebuildForecast: true);
    }

    /// <summary>Имя активного игрока; по умолчанию «Игрок 1» или «Игрок 2» по идентификатору.</summary>
    public string PlayerName
    {
        get => _playerName ?? DefaultPlayerNameFor(_activePlayerId);
        set
        {
            string? normalized = NormalizeNameOverride(value, DefaultPlayerNameFor(_activePlayerId));
            if (_playerName == normalized)
                return;

            string previous = PlayerName;
            _playerName = normalized;
            if (previous == PlayerName)
                return;

            this.RaisePropertyChanged(nameof(PlayerName));
            RebuildForecastIfPresent();
        }
    }

    /// <summary>Имя соперника; по умолчанию имя второго участника относительно активного игрока.</summary>
    public string OpponentName
    {
        get => _opponentName ?? DefaultOpponentNameFor(_activePlayerId);
        set
        {
            string? normalized = NormalizeNameOverride(value, DefaultOpponentNameFor(_activePlayerId));
            if (_opponentName == normalized)
                return;

            string previous = OpponentName;
            _opponentName = normalized;
            if (previous == OpponentName)
                return;

            this.RaisePropertyChanged(nameof(OpponentName));
            RebuildForecastIfPresent();
        }
    }

    /// <summary>Гипотезы о действии соперника, переданные контроллером. Порядок сохраняется.</summary>
    public IReadOnlyList<PredictionHypothesis> OpponentOptions => _opponentOptions;

    public bool HasOpponentOptions => _opponentOptions.Count > 0;

    /// <summary>
    /// Выбранная гипотеза. Двусторонняя привязка для списка; смена выбора снимает показанный
    /// прогноз, помечает его устаревшим и поднимает <see cref="OpponentChanged"/>.
    /// </summary>
    public PredictionHypothesis? SelectedOpponent
    {
        get => _selectedOpponent;
        set => SelectOpponent(value);
    }

    public bool HasSelectedOpponent => _selectedOpponent is not null;

    /// <summary>Текущее отображаемое состояние. Без прогноза — <see cref="PredictionPresentation.None"/>.</summary>
    public PredictionPresentation Forecast => _forecast;

    public bool HasForecast => _forecast.HasForecast;

    /// <summary>Текст пустого состояния; можно переопределить из хоста.</summary>
    public string EmptyStateText
    {
        get => _emptyStateText;
        set
        {
            string normalized = string.IsNullOrWhiteSpace(value) ? DefaultEmptyStateText : value;
            this.RaiseAndSetIfChanged(ref _emptyStateText, normalized);
        }
    }

    /// <summary>
    /// True, если показанный ранее прогноз был снят из-за изменения условий
    /// (гипотезы, набора гипотез или явного <see cref="ClearForecast()"/>).
    /// Пока IsStale == true, прогноза нет; <see cref="ShowForecast"/> сбрасывает признак.
    /// </summary>
    public bool IsStale => _isStale;

    /// <summary>Подпись для состояния IsStale.</summary>
    public string StaleText => StaleMessage;

    /// <summary>Подпись на случай пустого списка гипотез.</summary>
    public string NoOpponentOptionsText => NoOpponentOptionsMessage;

    /// <summary>
    /// Задаёт гипотезы соперника. Текущий выбор сохраняется, если равная гипотеза осталась в списке;
    /// если набор гипотез изменился или выбранная гипотеза исчезла, показанный прогноз снимается
    /// и помечается устаревшим. Если передан <paramref name="opponentName"/> (в том числе пустой —
    /// для сброса), имя соперника обновляется.
    /// </summary>
    public void SetOpponentOptions(IEnumerable<PredictionHypothesis>? options, string? opponentName = null)
    {
        bool nameChanged = false;
        if (opponentName is not null)
        {
            string? normalizedName = NormalizeNameOverride(opponentName, DefaultOpponentNameFor(_activePlayerId));
            if (_opponentName != normalizedName)
            {
                string previous = OpponentName;
                _opponentName = normalizedName;
                nameChanged = previous != OpponentName;
            }
        }

        var nextOptions = options?.Where(option => option is not null).ToArray()
            ?? Array.Empty<PredictionHypothesis>();
        bool optionsChanged = !_opponentOptions.SequenceEqual(nextOptions);
        _opponentOptions = nextOptions;
        this.RaisePropertyChanged(nameof(OpponentOptions));
        this.RaisePropertyChanged(nameof(HasOpponentOptions));
        if (nameChanged)
            this.RaisePropertyChanged(nameof(OpponentName));

        bool selectionCleared = false;
        if (_selectedOpponent is not null)
        {
            var match = nextOptions.FirstOrDefault(option => Equals(option, _selectedOpponent));
            if (match is null)
            {
                _selectedOpponent = null;
                selectionCleared = true;
                this.RaisePropertyChanged(nameof(SelectedOpponent));
                this.RaisePropertyChanged(nameof(HasSelectedOpponent));
            }
            else if (!ReferenceEquals(match, _selectedOpponent))
            {
                // Равная гипотеза из нового списка: значение не изменилось, но для списка
                // важно, чтобы выбранный экземпляр совпадал с элементом ItemsSource.
                _selectedOpponent = match;
                this.RaisePropertyChanged(nameof(SelectedOpponent));
            }
        }

        // Набор гипотез относится к конкретному окну решений: если он изменился, старый прогноз
        // уже не соответствует доступным вариантам, даже когда выбранная гипотеза осталась прежней.
        if (optionsChanged || selectionCleared)
            InvalidateForecast();

        if (nameChanged && HasForecast)
            RebuildForecastIfPresent();

        if (selectionCleared)
            OpponentChanged?.Invoke(this, null);
    }

    /// <summary>
    /// Выбирает гипотезу соперника (null снимает выбор). Смена выбора снимает показанный прогноз
    /// и помечает его устаревшим, затем поднимается <see cref="OpponentChanged"/>.
    /// </summary>
    public void SelectOpponent(PredictionHypothesis? hypothesis)
    {
        if (Equals(_selectedOpponent, hypothesis))
            return;

        _selectedOpponent = hypothesis;
        this.RaisePropertyChanged(nameof(SelectedOpponent));
        this.RaisePropertyChanged(nameof(HasSelectedOpponent));
        InvalidateForecast();
        OpponentChanged?.Invoke(this, hypothesis);
    }

    /// <summary>
    /// Показывает готовый прогноз. Если <paramref name="opponentActionName"/> не задан,
    /// берётся <see cref="PredictionHypothesis.Name"/> выбранной гипотезы. Пустые подписи
    /// заменяются на «Не указано». Сбрасывает <see cref="IsStale"/>.
    /// </summary>
    public void ShowForecast(
        PredictionResult result,
        FrameSnapshot baseSnapshot,
        string? playerActionName = null,
        string? opponentActionName = null,
        PlayerId? activePlayerId = null)
    {
        ArgumentNullException.ThrowIfNull(result);
        ArgumentNullException.ThrowIfNull(baseSnapshot);

        if (activePlayerId is { } playerId)
            ChangeActivePlayerId(playerId, rebuildForecast: false);

        _forecastResult = result;
        _forecastBaseSnapshot = baseSnapshot;
        _forecastPlayerActionName = playerActionName;
        _forecastOpponentActionName = opponentActionName;

        ApplyForecast(BuildForecast());
    }

    /// <summary>
    /// Снимает прогноз. Если прогноз был показан, состояние помечается как устаревшее
    /// (<see cref="IsStale"/> == true), чтобы интерфейс предложил пересчитать его.
    /// </summary>
    public void ClearForecast() => ClearForecast(markStale: true);

    /// <summary>
    /// Снимает прогноз. <paramref name="markStale"/> == false дополнительно сбрасывает
    /// <see cref="IsStale"/>, например при переходе к новому ходу или передаче управления.
    /// </summary>
    public void ClearForecast(bool markStale)
    {
        bool hadForecast = HasForecast;
        _forecastResult = null;
        _forecastBaseSnapshot = null;
        _forecastPlayerActionName = null;
        _forecastOpponentActionName = null;

        if (hadForecast)
        {
            _forecast = PredictionPresentation.None;
            this.RaisePropertyChanged(nameof(Forecast));
            this.RaisePropertyChanged(nameof(HasForecast));
        }

        bool nextStale = markStale && (_isStale || hadForecast);
        if (_isStale != nextStale)
        {
            _isStale = nextStale;
            this.RaisePropertyChanged(nameof(IsStale));
        }
    }

    private void InvalidateForecast()
    {
        if (HasForecast)
            ClearForecast(markStale: true);
    }

    private void ApplyForecast(PredictionPresentation forecast)
    {
        _forecast = forecast;
        this.RaisePropertyChanged(nameof(Forecast));
        this.RaisePropertyChanged(nameof(HasForecast));

        if (_isStale)
        {
            _isStale = false;
            this.RaisePropertyChanged(nameof(IsStale));
        }
    }

    private PredictionPresentation BuildForecast()
    {
        // Если подпись соперника не передана, показываем имя выбранной гипотезы.
        // Это единственное, что панель берёт из гипотезы; расчёт прогноза остаётся внешним.
        string? opponentActionName = string.IsNullOrWhiteSpace(_forecastOpponentActionName)
            ? _selectedOpponent?.Name
            : _forecastOpponentActionName;

        return PredictionPresentation.Create(
            _forecastResult!,
            _forecastBaseSnapshot!,
            _activePlayerId,
            _forecastPlayerActionName,
            opponentActionName,
            PlayerName,
            OpponentName);
    }

    private void ChangeActivePlayerId(PlayerId activePlayerId, bool rebuildForecast)
    {
        ValidatePlayerId(activePlayerId);
        if (_activePlayerId == activePlayerId)
            return;

        string previousPlayerName = PlayerName;
        string previousOpponentName = OpponentName;
        _activePlayerId = activePlayerId;
        this.RaisePropertyChanged(nameof(ActivePlayerId));
        if (previousPlayerName != PlayerName)
            this.RaisePropertyChanged(nameof(PlayerName));
        if (previousOpponentName != OpponentName)
            this.RaisePropertyChanged(nameof(OpponentName));
        if (rebuildForecast)
            RebuildForecastIfPresent();
    }

    private void RebuildForecastIfPresent()
    {
        if (!HasForecast || _forecastResult is null || _forecastBaseSnapshot is null)
            return;

        _forecast = BuildForecast();
        this.RaisePropertyChanged(nameof(Forecast));
        this.RaisePropertyChanged(nameof(HasForecast));
    }

    private static string DefaultPlayerNameFor(PlayerId activePlayerId) =>
        activePlayerId == PlayerId.Player2
            ? PredictionPresentation.DefaultOpponentName
            : PredictionPresentation.DefaultPlayerName;

    private static string DefaultOpponentNameFor(PlayerId activePlayerId) =>
        activePlayerId == PlayerId.Player2
            ? PredictionPresentation.DefaultPlayerName
            : PredictionPresentation.DefaultOpponentName;

    private static string? NormalizeNameOverride(string? value, string defaultName)
    {
        if (string.IsNullOrWhiteSpace(value))
            return null;

        string trimmed = value.Trim();
        return trimmed == defaultName ? null : trimmed;
    }

    private static void ValidatePlayerId(PlayerId activePlayerId)
    {
        if (activePlayerId is not (PlayerId.Player1 or PlayerId.Player2))
            throw new ArgumentOutOfRangeException(nameof(activePlayerId), activePlayerId, "Неизвестный идентификатор игрока.");
    }
}
