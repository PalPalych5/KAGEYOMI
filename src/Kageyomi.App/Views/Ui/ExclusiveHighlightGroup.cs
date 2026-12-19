using System;
using Avalonia.Controls;
using Avalonia.Input;

namespace Kageyomi.App.Views.Ui;

/// <summary>
/// Простая модель выделения для группы навигации с разделением режимов мыши и клавиатуры.
/// При открытии экрана ни один элемент визуально не выделяется.
/// При наведении выделяется только элемент под курсором; между элементами выделение отсутствует.
/// После фактической клавиатурной навигации выделяется текущий элемент фокуса.
/// </summary>
public sealed class ExclusiveHighlightState<T> where T : class
{
    private bool _keyboardVisualActive;

    public T? Hovered { get; private set; }
    public T? Focused { get; private set; }
    public bool IsKeyboardVisualActive => _keyboardVisualActive;
    public T? Active => _keyboardVisualActive ? Focused : Hovered;

    public event Action? Changed;

    public void SetHover(T item)
    {
        if (!_keyboardVisualActive && ReferenceEquals(Hovered, item))
            return;

        _keyboardVisualActive = false;
        Hovered = item;
        Changed?.Invoke();
    }

    public void ClearHover(T item)
    {
        if (!ReferenceEquals(Hovered, item))
            return;

        Hovered = null;
        Changed?.Invoke();
    }

    public void ClearAllHover()
    {
        if (Hovered is null)
            return;

        Hovered = null;
        Changed?.Invoke();
    }

    public void SetKeyboardFocus(T item)
    {
        if (_keyboardVisualActive && ReferenceEquals(Focused, item) && Hovered is null)
            return;

        Focused = item;
        Hovered = null;
        _keyboardVisualActive = true;
        Changed?.Invoke();
    }

    public void SetSilentFocus(T item)
    {
        if (!_keyboardVisualActive && ReferenceEquals(Focused, item) && Hovered is null)
            return;

        Focused = item;
        Hovered = null;
        _keyboardVisualActive = false;
        Changed?.Invoke();
    }

    public void ClearFocus(T item)
    {
        if (!ReferenceEquals(Focused, item))
            return;

        Focused = null;
        if (_keyboardVisualActive)
            _keyboardVisualActive = false;
        Changed?.Invoke();
    }

    public void Reset(T? focused = null, bool showFocusVisual = false)
    {
        var show = showFocusVisual && focused is not null;
        if (ReferenceEquals(Focused, focused) && Hovered is null && _keyboardVisualActive == show)
            return;

        Hovered = null;
        Focused = focused;
        _keyboardVisualActive = show;
        Changed?.Invoke();
    }
}

/// <summary>
/// Связывает <see cref="ExclusiveHighlightState{T}"/> с набором элементов Avalonia.
/// </summary>
internal sealed class ExclusiveHighlightGroup
{
    private readonly Control[] _items;
    private readonly ExclusiveHighlightState<Control> _state = new();

    public ExclusiveHighlightGroup(Control container, Control[] items, bool hoverTracksAllItems = true)
    {
        _items = items;
        _state.Changed += Apply;

        foreach (var item in _items)
        {
            // Для строк настроек и ползунков наведение мыши обрабатывают только внутренние интерактивные зоны.
            var trackHover = hoverTracksAllItems || item is not (SettingSelector or VolumeSlider);
            if (trackHover)
            {
                item.PointerEntered += (_, _) =>
                {
                    if (item.IsEffectivelyEnabled)
                        _state.SetHover(item);
                };
                item.PointerExited += (_, _) => _state.ClearHover(item);
            }

            item.GotFocus += (_, e) =>
            {
                if (!item.IsEffectivelyEnabled)
                    return;

                if (e.NavigationMethod is NavigationMethod.Tab or NavigationMethod.Directional)
                    _state.SetKeyboardFocus(item);
                else
                    _state.SetSilentFocus(item);
            };
            item.LostFocus += (_, _) => _state.ClearFocus(item);
        }

        container.PointerExited += (_, _) => _state.ClearAllHover();
    }

    /// <summary>
    /// Устанавливает внутренний фокус без визуального выделения (при открытии экрана).
    /// </summary>
    public bool FocusSilently(Control item)
    {
        var focused = item.Focus(NavigationMethod.Unspecified);
        _state.Reset(item, showFocusVisual: false);
        return focused;
    }

    /// <summary>
    /// Устанавливает фокус в результате клавиатурной навигации с показом индикатора.
    /// </summary>
    public void FocusFromKeyboard(Control item, NavigationMethod method)
    {
        item.Focus(method);
        _state.SetKeyboardFocus(item);
    }

    public void Reset(Control? focused = null) => _state.Reset(focused, showFocusVisual: false);

    private void Apply()
    {
        var active = _state.Active;
        foreach (var item in _items)
        {
            var isActive = ReferenceEquals(item, active);
            if (item is SettingSelector selector)
            {
                selector.SetKeyboardFocused(isActive && _state.IsKeyboardVisualActive);
            }
            else if (item is VolumeSlider slider)
            {
                slider.SetKeyboardFocused(isActive && _state.IsKeyboardVisualActive);
            }
            else
            {
                item.Classes.Set("highlighted", isActive);
            }
        }
    }
}
