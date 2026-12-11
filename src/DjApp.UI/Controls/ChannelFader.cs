using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.Immutable;

namespace DjApp.UI.Controls;

/// <summary>Fader de volumen de canal (solo muestra dónde está el de la mesa).</summary>
public sealed class ChannelFader : Control
{
    public static readonly StyledProperty<double> ValueProperty =
        AvaloniaProperty.Register<ChannelFader, double>(nameof(Value));

    static ChannelFader()
    {
        AffectsRender<ChannelFader>(ValueProperty);
    }

    public double Value { get => GetValue(ValueProperty); set => SetValue(ValueProperty, value); }

    private static readonly IBrush Track = new ImmutableSolidColorBrush(Color.Parse("#0E1013"));
    private static readonly IBrush Thumb = new ImmutableSolidColorBrush(Color.Parse("#E8ECF1"));

    public override void Render(DrawingContext context)
    {
        var w = Bounds.Width;
        var h = Bounds.Height;
        const double thumbH = 12;
        var trackW = Math.Min(6, w);
        context.DrawRectangle(Track, null, new Rect((w - trackW) / 2, 0, trackW, h), 3, 3);
        var y = (1 - Math.Clamp(Value, 0, 1)) * (h - thumbH);
        context.DrawRectangle(Thumb, null, new Rect(0, y, w, thumbH), 3, 3);
    }
}
