using System;
using System.Collections.Generic;
using Avalonia.Controls;
using Avalonia.Interactivity;

namespace Kageyomi.App.Audio;

/// <summary>Аргументы запроса звука интерфейса через визуальное дерево.</summary>
public class UiAudioRequestedEventArgs : RoutedEventArgs
{
    public UiAudioRequestedEventArgs(RoutedEvent routedEvent, AudioUiCue cue)
        : base(routedEvent)
    {
        Cue = cue;
    }

    public AudioUiCue Cue { get; }
}

/// <summary>
/// Маршрутизируемое событие запроса UI-звука. Представления не зависят от аудиосервиса
/// и лишь сообщают о семантическом действии; окно преобразует его в звук.
/// </summary>
public static class UiAudio
{
    public static readonly RoutedEvent<UiAudioRequestedEventArgs> RequestedEvent =
        RoutedEvent.Register<Control, UiAudioRequestedEventArgs>(
            "UiAudioRequested",
            RoutingStrategies.Bubble);

    public static void Request(Interactive source, AudioUiCue cue)
    {
        ArgumentNullException.ThrowIfNull(source);
        // Пошаговая настройка и служебная навигация не звучат: это уменьшает шум интерфейса.
        if (cue == AudioUiCue.Adjust)
            return;
        source.RaiseEvent(new UiAudioRequestedEventArgs(RequestedEvent, cue));
    }
}

/// <summary>
/// Подключает обработчики UI-звука к корневому элементу Avalonia. Вынесено отдельно,
/// чтобы маршрутизация кнопок и UiAudio.RequestedEvent проверялась тестами без окна.
/// </summary>
internal static class UiAudioRouting
{
    public static void Attach(Interactive root, Action<AudioUiCue> play)
    {
        ArgumentNullException.ThrowIfNull(root);
        ArgumentNullException.ThrowIfNull(play);
        root.AddHandler(Button.ClickEvent, (_, args) =>
        {
            if (args.Source is Button button)
            {
                var cue = UiAudioCueResolver.Resolve(button.Name);
                if (cue != AudioUiCue.Adjust)
                    play(cue);
            }
        }, RoutingStrategies.Bubble);
        root.AddHandler(UiAudio.RequestedEvent, (_, args) => play(args.Cue), RoutingStrategies.Bubble);
    }
}

/// <summary>Классификация стандартных кнопок по семантике UI-звука.</summary>
internal static class UiAudioCueResolver
{
    private static readonly HashSet<string> BackButtons =
    [
        with(StringComparer.Ordinal),
        "BackFromSettings",
        "BackFromSetup",
        "BackButton",
        "CancelNavigation",
        "MainMenuButton",
        "TerminalMenuButton"
    ];

    private static readonly HashSet<string> ConfirmButtons =
    [
        with(StringComparer.Ordinal),
        "AcceptNavigation",
        "StartMatchButton",
        "ContinueBattle",
        "HandoffButton",
        "ConfirmDecision",
        "RematchButton",
        "PrimaryButton",
        "PauseRestartButton"
    ];

    private static readonly HashSet<string> AdjustButtons =
    [
        with(StringComparer.Ordinal),
        "PrevArrow",
        "NextArrow"
    ];

    public static AudioUiCue Resolve(string? name)
    {
        if (!string.IsNullOrEmpty(name))
        {
            if (BackButtons.Contains(name))
                return AudioUiCue.Back;
            if (ConfirmButtons.Contains(name))
                return AudioUiCue.Confirm;
            if (AdjustButtons.Contains(name))
                return AudioUiCue.Adjust;
        }

        return AudioUiCue.Click;
    }
}
