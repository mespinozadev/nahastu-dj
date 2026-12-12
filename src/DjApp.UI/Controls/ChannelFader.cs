using Avalonia;
using Avalonia.Controls;
using Avalonia.Data;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Immutable;

namespace DjApp.UI.Controls;

/// <summary>
/// Fader de volumen de canal. Muestra dónde está el de la mesa y se puede mover con el ratón: arrastrar,
/// pulsar en la pista o la rueda (la mesa vuelve a mandar en cuanto mueves el suyo).
/// </summary>
public sealed class ChannelFader : Control
{
    public static readonly StyledProperty<double> ValueProperty =
        AvaloniaProperty.Register<ChannelFader, double>(nameof(Value), defaultBindingMode: BindingMode.TwoWay);
    public static readonly StyledProperty<Orientation> OrientationProperty =
        AvaloniaProperty.Register<ChannelFader, Orientation>(nameof(Orientation), Orientation.Vertical);

    /// <summary>Cuánto se mueve con cada paso de la rueda.</summary>
    public const double WheelStep = 0.05;

    private const double ThumbSize = 12;

    static ChannelFader()
    {
        AffectsRender<ChannelFader>(ValueProperty, OrientationProperty);
        FocusableProperty.OverrideDefaultValue<ChannelFader>(false);
        CursorProperty.OverrideDefaultValue<ChannelFader>(new Cursor(StandardCursorType.Hand));
    }

    public double Value { get => GetValue(ValueProperty); set => SetValue(ValueProperty, value); }

    /// <summary>Vertical (abajo = 0) u horizontal (izquierda = 0).</summary>
    public Orientation Orientation { get => GetValue(OrientationProperty); set => SetValue(OrientationProperty, value); }

    private static readonly IBrush Track = new ImmutableSolidColorBrush(Color.Parse("#0E1013"));
    private static readonly IBrush Thumb = new ImmutableSolidColorBrush(Color.Parse("#E8ECF1"));

    private bool _dragging;

    private bool Vertical => Orientation == Orientation.Vertical;

    public override void Render(DrawingContext context)
    {
        var w = Bounds.Width;
        var h = Bounds.Height;
        var v = Math.Clamp(Value, 0, 1);
        if (Vertical)
        {
            var trackW = Math.Min(6, w);
            context.DrawRectangle(Track, null, new Rect((w - trackW) / 2, 0, trackW, h), 3, 3);
            var y = (1 - v) * (h - ThumbSize);
            context.DrawRectangle(Thumb, null, new Rect(0, y, w, ThumbSize), 3, 3);
        }
        else
        {
            var trackH = Math.Min(6, h);
            context.DrawRectangle(Track, null, new Rect(0, (h - trackH) / 2, w, trackH), 3, 3);
            var x = v * (w - ThumbSize);
            context.DrawRectangle(Thumb, null, new Rect(x, 0, ThumbSize, h), 3, 3);
        }
    }

    /// <summary>Valor que corresponde a un punto del control (el centro del tirador va al punto).</summary>
    public double ValueAt(Point p)
    {
        var length = (Vertical ? Bounds.Height : Bounds.Width) - ThumbSize;
        if (length <= 0) return Value;
        var v = Vertical ? 1 - (p.Y - ThumbSize / 2) / length : (p.X - ThumbSize / 2) / length;
        return Math.Clamp(v, 0, 1);
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) return;
        _dragging = true;
        e.Pointer.Capture(this);
        SetCurrentValue(ValueProperty, ValueAt(e.GetPosition(this)));
        e.Handled = true;
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        if (_dragging) SetCurrentValue(ValueProperty, ValueAt(e.GetPosition(this)));
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);
        _dragging = false;
        e.Pointer.Capture(null);
    }

    protected override void OnPointerCaptureLost(PointerCaptureLostEventArgs e)
    {
        base.OnPointerCaptureLost(e);
        _dragging = false;
    }

    protected override void OnPointerWheelChanged(PointerWheelEventArgs e)
    {
        base.OnPointerWheelChanged(e);
        var steps = Math.Abs(e.Delta.Y) >= Math.Abs(e.Delta.X) ? e.Delta.Y : e.Delta.X;
        if (steps == 0) return;
        SetCurrentValue(ValueProperty, Math.Clamp(Value + Math.Sign(steps) * WheelStep, 0, 1));
        e.Handled = true;
    }
}
