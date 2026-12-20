using System;
using System.Threading;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;

namespace Kageyomi.App.Views.Ui;

/// <summary>
/// Аниматор плавного раскрытия и сворачивания листов бумаги васи (пауза, настройки, диалоги подтверждения).
/// Использует compositor-синхронизированный <see cref="UiMotion.RunTimelineAsync"/>, поддерживает
/// прерываемый разворот в середине анимации и не блокирует ввод при закрытии.
/// </summary>
public sealed class WashiSheetAnimator : IDisposable
{
    private readonly Control _sheet;
    private readonly Control? _scrim;
    private readonly WashiUnfurlDirection _direction;
    private readonly string _label;
    private readonly UiMotion.TransitionTokenSource _tokens = new();
    private bool _disposed;

    public WashiSheetAnimator(
        Control sheet,
        Control? scrim,
        WashiUnfurlDirection direction,
        string? label = null)
    {
        _sheet = sheet;
        _scrim = scrim;
        _direction = direction;
        _label = label ?? sheet.Name ?? "Sheet";
    }

    public Task PlayOpenAsync(bool animateScrim = true, Action? onCompleted = null)
    {
        if (_disposed)
        {
            UiMotion.ResetVisualState(_sheet, 1.0);
            _sheet.IsVisible = true;
            _sheet.IsHitTestVisible = true;
            if (animateScrim && _scrim is not null)
                _scrim.Opacity = 1.0;
            onCompleted?.Invoke();
            return Task.CompletedTask;
        }

        var (generation, token) = _tokens.Begin();
        return RunOpenAsync(generation, token, animateScrim, onCompleted);
    }

    private async Task RunOpenAsync(
        int generation,
        CancellationToken token,
        bool animateScrim,
        Action? onCompleted)
    {
        var origin = _direction == WashiUnfurlDirection.Vertical
            ? new RelativePoint(0.5, 0.16, RelativeUnit.Relative)
            : new RelativePoint(0.5, 0.5, RelativeUnit.Relative);

        var (_, translate) = UiMotion.EnsureMotionTransform(_sheet, origin);
        var defaultOffsetY = _direction == WashiUnfurlDirection.Vertical ? -8.0 : 8.0;

        // Если лист открывается повторно посреди закрытия, продолжаем с текущего состояния.
        // ScaleTransform намеренно не анимируется, чтобы Skia не передискретизировал
        // высокодетализированные листы васи (HighQuality) на каждом кадре.
        bool resumeMidFlight = _sheet.IsVisible && _sheet.Opacity > 0.02 && _sheet.Opacity < 0.98;
        var startOpacity = resumeMidFlight ? _sheet.Opacity : 0.0;
        var startOffsetY = resumeMidFlight ? translate.Y : defaultOffsetY;
        var startScrimOpacity = animateScrim && _scrim is not null
            ? (resumeMidFlight ? _scrim.Opacity : 0.0)
            : 1.0;

        _sheet.IsVisible = true;
        _sheet.IsHitTestVisible = true;
        _sheet.Opacity = startOpacity;
        translate.Y = startOffsetY;
        if (_scrim is not null)
            _scrim.Opacity = animateScrim ? startScrimOpacity : 1.0;

        try
        {
            await UiMotion.RunTimelineAsync(
                _sheet,
                UiMotion.SheetOpenDuration,
                UiMotion.EaseOut,
                progress =>
                {
                    if (!_tokens.IsCurrent(generation))
                        return;

                    _sheet.Opacity = startOpacity + (1.0 - startOpacity) * progress;
                    translate.Y = startOffsetY * (1.0 - progress);
                    if (animateScrim && _scrim is not null)
                        _scrim.Opacity = startScrimOpacity + (1.0 - startScrimOpacity) * progress;
                },
                token,
                $"Open:{_label}");
        }
        catch (OperationCanceledException)
        {
            return;
        }

        if (!_tokens.IsCurrent(generation))
            return;

        UiMotion.ResetVisualState(_sheet, 1.0);
        if (animateScrim && _scrim is not null)
            _scrim.Opacity = 1.0;

        onCompleted?.Invoke();
    }

    public Task PlayCloseAsync(bool animateScrim = true, Action? onCompleted = null)
    {
        if (_disposed)
        {
            UiMotion.ResetVisualState(_sheet, 1.0);
            _sheet.IsVisible = false;
            _sheet.IsHitTestVisible = true;
            if (animateScrim && _scrim is not null)
                _scrim.Opacity = 1.0;
            onCompleted?.Invoke();
            return Task.CompletedTask;
        }

        var (generation, token) = _tokens.Begin();
        return RunCloseAsync(generation, token, animateScrim, onCompleted);
    }

    private async Task RunCloseAsync(
        int generation,
        CancellationToken token,
        bool animateScrim,
        Action? onCompleted)
    {
        // Сразу отключаем hit-test, чтобы клики во время закрытия проходили к экрану ниже.
        _sheet.IsHitTestVisible = false;

        if (!_sheet.IsVisible)
        {
            if (animateScrim && _scrim is not null)
                _scrim.Opacity = 0.0;
            onCompleted?.Invoke();
            return;
        }

        var origin = _direction == WashiUnfurlDirection.Vertical
            ? new RelativePoint(0.5, 0.16, RelativeUnit.Relative)
            : new RelativePoint(0.5, 0.5, RelativeUnit.Relative);

        var (_, translate) = UiMotion.EnsureMotionTransform(_sheet, origin);
        var startOpacity = _sheet.Opacity;
        var startOffsetY = translate.Y;
        var endOffsetY = _direction == WashiUnfurlDirection.Vertical ? -6.0 : 6.0;
        var startScrimOpacity = animateScrim && _scrim is not null ? _scrim.Opacity : 1.0;

        try
        {
            await UiMotion.RunTimelineAsync(
                _sheet,
                UiMotion.SheetCloseDuration,
                UiMotion.EaseOut,
                progress =>
                {
                    if (!_tokens.IsCurrent(generation))
                        return;

                    _sheet.Opacity = startOpacity * (1.0 - progress);
                    translate.Y = startOffsetY + (endOffsetY - startOffsetY) * progress;
                    if (animateScrim && _scrim is not null)
                        _scrim.Opacity = startScrimOpacity * (1.0 - progress);
                },
                token,
                $"Close:{_label}");
        }
        catch (OperationCanceledException)
        {
            return;
        }

        if (!_tokens.IsCurrent(generation))
            return;

        UiMotion.ResetVisualState(_sheet, 1.0);
        _sheet.IsVisible = false;
        _sheet.IsHitTestVisible = true;
        if (animateScrim && _scrim is not null)
            _scrim.Opacity = 1.0;

        onCompleted?.Invoke();
    }

    public void CancelAndReset()
    {
        _tokens.Cancel();
        UiMotion.ResetVisualState(_sheet, 1.0);
        _sheet.IsHitTestVisible = true;
        if (_scrim is not null)
            _scrim.Opacity = 1.0;
    }

    public void Dispose()
    {
        if (_disposed)
            return;
        _disposed = true;
        CancelAndReset();
        _tokens.Dispose();
    }
}
