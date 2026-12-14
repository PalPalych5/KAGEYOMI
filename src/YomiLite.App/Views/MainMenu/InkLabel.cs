using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Media;
using Avalonia.Media.Imaging;

namespace YomiLite.App.Views.MainMenu;

/// <summary>
/// Каллиграфическая надпись из растрового ресурса. Форма и фактура задаются альфа-каналом
/// изображения, цвет — <see cref="Foreground"/> (общий с <see cref="TextElement.ForegroundProperty"/>).
/// Смена состояния меняет только кисть заливки: маска создаётся один раз на источник.
/// </summary>
public sealed class InkLabel : Control
{
    public static readonly StyledProperty<Bitmap?> SourceProperty =
        AvaloniaProperty.Register<InkLabel, Bitmap?>(nameof(Source));

    public static readonly StyledProperty<IBrush?> ForegroundProperty =
        TextElement.ForegroundProperty.AddOwner<InkLabel>();

    public static readonly StyledProperty<double> GlyphHeightProperty =
        AvaloniaProperty.Register<InkLabel, double>(nameof(GlyphHeight), 46);

    private ImageBrush? _mask;

    static InkLabel()
    {
        AffectsMeasure<InkLabel>(SourceProperty, GlyphHeightProperty);
        AffectsRender<InkLabel>(SourceProperty, ForegroundProperty);
    }

    public InkLabel()
    {
        IsHitTestVisible = false;
        RenderOptions.SetBitmapInterpolationMode(this, Avalonia.Media.Imaging.BitmapInterpolationMode.HighQuality);
    }

    public Bitmap? Source { get => GetValue(SourceProperty); set => SetValue(SourceProperty, value); }
    public IBrush? Foreground { get => GetValue(ForegroundProperty); set => SetValue(ForegroundProperty, value); }
    public double GlyphHeight { get => GetValue(GlyphHeightProperty); set => SetValue(GlyphHeightProperty, value); }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == SourceProperty)
            _mask = Source is null ? null : new ImageBrush(Source) { Stretch = Stretch.Fill };
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        if (Source is null) return default;
        var size = Source.Size;
        return new Size(GlyphHeight * size.Width / size.Height, GlyphHeight);
    }

    public override void Render(DrawingContext context)
    {
        if (_mask is null || Foreground is null) return;
        var rect = new Rect(Bounds.Size);
        using (context.PushOpacityMask(_mask, rect))
            context.FillRectangle(Foreground, rect);
    }
}
