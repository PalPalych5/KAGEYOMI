using System;
using System.Diagnostics;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;

namespace Kageyomi.App.Views.Ui;

/// <summary>
/// Лёгкий оверлей художественных переходов между экранами KAGEYOMI.
/// Всегда пропускает ввод (<see cref="InputElement.IsHitTestVisible"/> = false),
/// мгновенно отменяет предыдущий переход при быстром переключении экранов
/// и работает синхронно с vsync через <see cref="UiMotion.RunTimelineAsync"/>.
/// </summary>
public sealed class ScreenTransitionOverlay : Grid, IDisposable
{
    private static readonly IBrush WashiBrush = new SolidColorBrush(Color.Parse("#EFE6D3"));
    private static readonly IBrush InkBrush = new SolidColorBrush(Color.Parse("#18110D"));
    private static readonly IBrush MixedTransitionBrush = new LinearGradientBrush
    {
        StartPoint = new RelativePoint(0, 0, RelativeUnit.Relative),
        EndPoint = new RelativePoint(0, 1, RelativeUnit.Relative),
        GradientStops =
        {
            new GradientStop(Color.Parse("#18110D"), 0.0),
            new GradientStop(Color.Parse("#2B1F17"), 0.52),
            new GradientStop(Color.Parse("#D8C39E"), 1.0)
        }
    };

    private static Bitmap? _brushEdgeBitmap;
    private static bool _brushEdgeLoadAttempted;
    private static readonly object BrushLock = new();

    private readonly Border _veil;
    private readonly Image _brushBand;
    private readonly TranslateTransform _bandTranslate = new(0, 0);
    private readonly UiMotion.TransitionTokenSource _tokens = new();
    private Control? _currentIncoming;
    private bool _disposed;

    public ScreenTransitionOverlay()
    {
        IsHitTestVisible = false;
        IsVisible = false;
        Opacity = 0;
        ClipToBounds = true;

        _veil = new Border
        {
            HorizontalAlignment = HorizontalAlignment.Stretch,
            VerticalAlignment = VerticalAlignment.Stretch,
            IsHitTestVisible = false,
            Background = WashiBrush,
            Opacity = 0
        };

        _brushBand = new Image
        {
            Source = LoadBrushEdge(),
            Stretch = Stretch.Fill,
            Height = 28,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            VerticalAlignment = VerticalAlignment.Top,
            IsHitTestVisible = false,
            Opacity = 0,
            RenderTransform = _bandTranslate
        };

        Children.Add(_veil);
        Children.Add(_brushBand);
    }

    public ScreenTransitionKind ActiveKind { get; private set; } = ScreenTransitionKind.None;

    private static Bitmap? LoadBrushEdge()
    {
        lock (BrushLock)
        {
            if (_brushEdgeLoadAttempted)
                return _brushEdgeBitmap;

            _brushEdgeLoadAttempted = true;
            try
            {
                using var stream = AssetLoader.Open(new Uri("avares://KAGEYOMI/Assets/Deck/horizontal.png"));
                _brushEdgeBitmap = new Bitmap(stream);
            }
            catch (Exception error) when (error is FileNotFoundException or InvalidDataException or IOException or ArgumentException)
            {
                Trace.TraceWarning($"Failed to load screen transition brush edge: {error.Message}");
                _brushEdgeBitmap = null;
            }

            return _brushEdgeBitmap;
        }
    }

    public Task PlayAsync(ScreenTransitionKind kind, Control? incoming = null, string? perfLabel = null)
    {
        if (_disposed || kind == ScreenTransitionKind.None)
        {
            CancelAndHide();
            if (incoming is not null)
                UiMotion.ResetVisualState(incoming);
            return Task.CompletedTask;
        }

        if (_currentIncoming is not null && !ReferenceEquals(_currentIncoming, incoming))
            UiMotion.ResetVisualState(_currentIncoming);

        _currentIncoming = incoming;
        var (generation, token) = _tokens.Begin();
        return RunTransitionAsync(kind, incoming, generation, token, perfLabel);
    }

    private async Task RunTransitionAsync(
        ScreenTransitionKind kind,
        Control? incoming,
        int generation,
        CancellationToken token,
        string? perfLabel)
    {
        ActiveKind = kind;
        IsVisible = true;
        Opacity = 1.0;

        var duration = kind switch
        {
            ScreenTransitionKind.InkCurtain => TimeSpan.FromMilliseconds(320),
            ScreenTransitionKind.InkToWashi => TimeSpan.FromMilliseconds(320),
            _ => TimeSpan.FromMilliseconds(280)
        };

        _veil.Background = kind switch
        {
            ScreenTransitionKind.InkCurtain => InkBrush,
            ScreenTransitionKind.InkToWashi => MixedTransitionBrush,
            _ => WashiBrush
        };

        double startVeilOpacity = kind switch
        {
            ScreenTransitionKind.InkCurtain => 0.70,
            ScreenTransitionKind.InkToWashi => 0.62,
            _ => 0.54
        };
        double startBandOpacity = kind == ScreenTransitionKind.WashiVeil ? 0.18 : 0.30;
        double startIncomingY = kind == ScreenTransitionKind.WashiVeil ? 5.0 : 3.0;

        _veil.Opacity = startVeilOpacity;
        _brushBand.Opacity = startBandOpacity;
        _bandTranslate.Y = -4.0;

        TranslateTransform? incomingTranslate = null;
        if (incoming is not null)
        {
            var (_, tr) = UiMotion.EnsureMotionTransform(incoming, RelativePoint.Center);
            incomingTranslate = tr;
            // Держим входящий экран непрозрачным под полупрозрачной вуалью:
            // это полностью исключает пустой одноцветный кадр в начале перехода.
            incoming.Opacity = 1.0;
            incomingTranslate.Y = startIncomingY;
        }

        try
        {
            await UiMotion.RunTimelineAsync(
                this,
                duration,
                UiMotion.EaseOut,
                progress =>
                {
                    if (!_tokens.IsCurrent(generation))
                        return;

                    _veil.Opacity = startVeilOpacity * (1.0 - progress);
                    _brushBand.Opacity = startBandOpacity * (1.0 - progress);
                    _bandTranslate.Y = -4.0 + 32.0 * progress;

                    if (incomingTranslate is not null)
                        incomingTranslate.Y = startIncomingY * (1.0 - progress);
                },
                token,
                perfLabel ?? $"Screen:{kind}");
        }
        catch (OperationCanceledException)
        {
        }
        finally
        {
            if (_tokens.IsCurrent(generation))
            {
                if (incoming is not null)
                    UiMotion.ResetVisualState(incoming, 1.0);
                _currentIncoming = null;
                _veil.Opacity = 0.0;
                _brushBand.Opacity = 0.0;
                _bandTranslate.Y = 0.0;
                IsVisible = false;
                Opacity = 0.0;
                ActiveKind = ScreenTransitionKind.None;
            }
        }
    }

    public void CancelAndHide()
    {
        _tokens.Cancel();
        if (_currentIncoming is not null)
        {
            UiMotion.ResetVisualState(_currentIncoming);
            _currentIncoming = null;
        }
        _veil.Opacity = 0.0;
        _brushBand.Opacity = 0.0;
        _bandTranslate.Y = 0.0;
        Opacity = 0.0;
        IsVisible = false;
        ActiveKind = ScreenTransitionKind.None;
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        CancelAndHide();
        base.OnDetachedFromVisualTree(e);
    }

    public void Dispose()
    {
        if (_disposed)
            return;
        _disposed = true;
        CancelAndHide();
        _tokens.Dispose();
    }
}
