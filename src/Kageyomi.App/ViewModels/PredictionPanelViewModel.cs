using System;
using System.Collections.Generic;
using System.Linq;
using Kageyomi.App.Models;
using Kageyomi.Core;
using ReactiveUI;

namespace Kageyomi.App.ViewModels;

/// <summary>
/// Состояние панели прогноза для привязки данных. Панель показывает только то, что передал
/// внешний контроллер: готовый PredictionResult, базовый снимок и выбранную гипотезу.
/// Расчёт прогноза, набор доступных гипотез и подписи действий остаются за контроллером.
/// </summary>
public class PredictionPanelViewModel : ReactiveObject
{
    public const string DefaultEmptyStateText = "Прогноз ещё не рассчитан.";
    public const string StaleMessage = "Условия изменились — прогноз устарел. Выполните расчёт заново.";
    public const string NoOpponentOptionsMessage = "Нет доступных гипотез.";

    private IReadOnlyList<PredictionHypothesis> _opponentOptions = [];
    private PredictionHypothesis? _selectedOpponent;
    private PredictionPresentation _forecast = PredictionPresentation.None;
    private PlayerId _activePlayerId = PlayerId.Player1;
    private string? _playerName;
    private string? _opponentName;
    private string _emptyStateText = DefaultEmptyStateText;
    private bool _isStale;
    private bool _opponentRequiresChoice = true;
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
    public bool ShowPicker => HasOpponentOptions && OpponentRequiresChoice;
    public bool HasNonZeroAdvantage => HasForecast && Forecast.FrameAdvantage is int value && value != 0;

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

    /// <summary>Только рассчитанные снимки; источник теней на арене.</summary>
    public IReadOnlyList<FrameSnapshot> ForecastFrames =>
        HasForecast && _forecastResult is { } result ? result.FrameSnapshots : [];

    private BattleHudState? ForecastHud => ForecastFrames.Count == 0 ? null : BattleHudState.FromSnapshot(ForecastFrames[^1]);
    public FighterHudDisplay? BlueForecastHud => ForecastHud?.BlueFighter;
    public FighterHudDisplay? RedForecastHud => ForecastHud?.RedFighter;
    public string AdvantageText => Forecast.FrameAdvantage is int value
        ? FormatSignedFrames(value) : "—";
    public string AdvantageCompactText => Forecast.FrameAdvantage is int value && value != 0
        ? $"{(value > 0 ? "+" : "−")}{Math.Abs(value)} к."
        : string.Empty;
    public bool IsAdvantageBlue => Forecast.FrameAdvantageP1 is > 0;
    public bool IsAdvantageRed => Forecast.FrameAdvantageP1 is < 0;

    private static string FormatSignedFrames(int value)
    {
        int abs = Math.Abs(value);
        string word = (abs % 100) switch
        {
            >= 11 and <= 14 => "кадров",
            _ => (abs % 10) switch
            {
                1 => "кадр",
                2 or 3 or 4 => "кадра",
                _ => "кадров"
            }
        };
        string sign = value > 0 ? "+" : value < 0 ? "−" : "";
        return $"{sign}{abs} {word}";
    }
    private static readonly Avalonia.Media.IBrush AdvantageBlueBrush = new Avalonia.Media.SolidColorBrush(Avalonia.Media.Color.Parse("#1D5677")).ToImmutable();
    private static readonly Avalonia.Media.IBrush AdvantageRedBrush = new Avalonia.Media.SolidColorBrush(Avalonia.Media.Color.Parse("#962B1D")).ToImmutable();
    private static readonly Avalonia.Media.IBrush AdvantageNeutralBrush = new Avalonia.Media.SolidColorBrush(Avalonia.Media.Color.Parse("#3A2C22")).ToImmutable();
    private static readonly Avalonia.Media.IBrush AdvantageBlueBorderBrush = new Avalonia.Media.SolidColorBrush(Avalonia.Media.Color.Parse("#66539EC9")).ToImmutable();
    private static readonly Avalonia.Media.IBrush AdvantageRedBorderBrush = new Avalonia.Media.SolidColorBrush(Avalonia.Media.Color.Parse("#66CD4634")).ToImmutable();
    private static readonly Avalonia.Media.IBrush AdvantageNeutralBorderBrush = new Avalonia.Media.SolidColorBrush(Avalonia.Media.Color.Parse("#55C5A16D")).ToImmutable();

    public Avalonia.Media.IBrush AdvantageBrush => Forecast.FrameAdvantageP1 switch
    {
        > 0 => AdvantageBlueBrush,
        < 0 => AdvantageRedBrush,
        _ => AdvantageNeutralBrush
    };
    public Avalonia.Media.IBrush AdvantageBorderBrush => Forecast.FrameAdvantageP1 switch
    {
        > 0 => AdvantageBlueBorderBrush,
        < 0 => AdvantageRedBorderBrush,
        _ => AdvantageNeutralBorderBrush
    };

    private void NotifyHudForecast()
    {
        this.RaisePropertyChanged(nameof(BlueForecastHud));
        this.RaisePropertyChanged(nameof(RedForecastHud));
        this.RaisePropertyChanged(nameof(AdvantageText));
        this.RaisePropertyChanged(nameof(AdvantageCompactText));
        this.RaisePropertyChanged(nameof(IsAdvantageBlue));
        this.RaisePropertyChanged(nameof(IsAdvantageRed));
        this.RaisePropertyChanged(nameof(AdvantageBrush));
        this.RaisePropertyChanged(nameof(AdvantageBorderBrush));
        this.RaisePropertyChanged(nameof(HasNonZeroAdvantage));
    }

    public PredictionPanelViewModel(bool usesExternalHypothesisPicker = false)
    {
        UsesExternalHypothesisPicker = usesExternalHypothesisPicker;
    }

    /// <summary>Боевой экран размещает компактный выбор гипотезы рядом с ареной.</summary>
    public bool UsesExternalHypothesisPicker { get; }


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
    public string StaleText { get; } = StaleMessage;

    /// <summary>Подпись на случай пустого списка гипотез.</summary>
    public string NoOpponentOptionsText => OpponentRequiresChoice
        ? NoOpponentOptionsMessage
        : "Соперник продолжает текущее действие; гипотеза не требуется.";

    public bool OpponentRequiresChoice
    {
        get => _opponentRequiresChoice;
        set
        {
            if (_opponentRequiresChoice == value)
                return;
            this.RaiseAndSetIfChanged(ref _opponentRequiresChoice, value);
            this.RaisePropertyChanged(nameof(NoOpponentOptionsText));
            this.RaisePropertyChanged(nameof(ShowPicker));
        }
    }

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
            ?? [];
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
            this.RaisePropertyChanged(nameof(ForecastFrames));
            NotifyHudForecast();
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
        this.RaisePropertyChanged(nameof(ForecastFrames));
        NotifyHudForecast();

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
        NotifyHudForecast();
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
