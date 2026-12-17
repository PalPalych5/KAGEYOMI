using System;
using Kageyomi.App.Localization;
using Kageyomi.App.Models;
using ReactiveUI;

namespace Kageyomi.App.ViewModels;

/// <summary>
/// Состояние экрана подготовки локального матча и свободной тренировки.
/// Имена сохраняются между открытиями экрана и переходят в HUD и результаты.
/// </summary>
public sealed class MatchSetupViewModel : ViewModelBase
{
    public const int MaxNameLength = 20;

    private MatchMode _mode;
    private string _playerOneName = BattleText.PlayerOne;
    private string _playerTwoName = BattleText.PlayerTwo;
    private string? _validationMessage;

    public MatchSetupViewModel() : this(MatchMode.Local) { }

    public MatchSetupViewModel(MatchMode mode) => _mode = mode;

    public MatchMode Mode
    {
        get => _mode;
        set
        {
            if (_mode == value) return;
            this.RaiseAndSetIfChanged(ref _mode, value);
            RaiseModeProperties();
        }
    }

    public bool IsTraining => Mode == MatchMode.Training;
    public bool IsLocal => Mode == MatchMode.Local;
    public string Eyebrow => IsTraining ? "СВОБОДНАЯ ТРЕНИРОВКА" : "ЛОКАЛЬНЫЙ МАТЧ";
    public string Title => IsTraining ? "Тренировка" : "Подготовка к бою";
    public string PrimaryActionLabel => IsTraining ? "Начать тренировку" : "Начать бой";
    public string Subtitle => IsTraining
        ? "Один человек управляет обоими бойцами. Экран передачи управления не появляется — можно сразу переходить ко второму выбору."
        : "Два бойца за одним экраном. После выбора первого управление перейдёт второму.";
    // ModeNote и ColorsNote остаются в модели для совместимости и технических сценариев,
    // но на экране подготовки не дублируются: цвет уже указан в подписи колонки.
    public string ModeNote => IsTraining
        ? "Свободная тренировка использует те же правила боя и доступные действия, что и локальный матч."
        : "Оба участника равноправны: одинаковые характеристики, действия и ресурсы.";

    public string PlayerOneName
    {
        get => _playerOneName;
        set
        {
            if (_playerOneName == value) return;
            this.RaiseAndSetIfChanged(ref _playerOneName, value ?? string.Empty);
            Validate();
        }
    }

    public string PlayerTwoName
    {
        get => _playerTwoName;
        set
        {
            if (_playerTwoName == value) return;
            this.RaiseAndSetIfChanged(ref _playerTwoName, value ?? string.Empty);
            Validate();
        }
    }

    public string PlayerOneColorName => "Лазурь";
    public string PlayerTwoColorName => "Киноварь";
    public string PlayerOneLabel => $"ИГРОК 1 · {PlayerOneColorName.ToUpperInvariant()}";
    public string PlayerTwoLabel => $"ИГРОК 2 · {PlayerTwoColorName.ToUpperInvariant()}";
    public string PlayerOneColorHex => "#539EC9";
    public string PlayerTwoColorHex => "#CD4634";
    public string ColorsNote => "Цветовые метки сторон сохраняются во всех экранах: лазурь — первый боец, киноварь — второй.";
    public string NameHint =>
        $"До {MaxNameLength} символов · пустое имя заменится на «{BattleText.PlayerOne}» или «{BattleText.PlayerTwo}».";
    public string? ValidationMessage => _validationMessage;
    public bool HasValidationError => _validationMessage is not null;
    public bool CanStart => _validationMessage is null;

    public void Validate()
    {
        string? message = null;
        if (PlayerOneName.Trim().Length > MaxNameLength)
            message = $"Имя первого бойца длиннее {MaxNameLength} символов.";
        else if (PlayerTwoName.Trim().Length > MaxNameLength)
            message = $"Имя второго бойца длиннее {MaxNameLength} символов.";

        if (_validationMessage == message) return;
        _validationMessage = message;
        this.RaisePropertyChanged(nameof(ValidationMessage));
        this.RaisePropertyChanged(nameof(HasValidationError));
        this.RaisePropertyChanged(nameof(CanStart));
    }

    public MatchConfiguration BuildConfiguration() =>
        MatchConfiguration.Create(Mode, PlayerOneName, PlayerTwoName);

    private void RaiseModeProperties()
    {
        this.RaisePropertyChanged(nameof(IsTraining));
        this.RaisePropertyChanged(nameof(IsLocal));
        this.RaisePropertyChanged(nameof(Eyebrow));
        this.RaisePropertyChanged(nameof(Title));
        this.RaisePropertyChanged(nameof(PrimaryActionLabel));
        this.RaisePropertyChanged(nameof(Subtitle));
        this.RaisePropertyChanged(nameof(ModeNote));
    }
}
