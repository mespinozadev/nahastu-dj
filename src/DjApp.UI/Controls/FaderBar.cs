using Avalonia;
using Avalonia.Controls;
using Avalonia.Data;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Media.Immutable;

namespace DjApp.UI.Controls;

/// <summary>
/// Crossfader horizontal. Muestra dónde está el de la mesa y se puede arrastrar con el ratón, mover con la rueda
/// o centrar con doble clic (la mesa vuelve a mandar en cuanto mueves el suyo).
/// </summary>
public sealed class FaderBar : Control
{
    public static readonly StyledProperty<double> ValueProperty =
        AvaloniaProperty.Register<FaderBar, double>(nameof(Value), 0.5, defaultBindingMode: BindingMode.TwoWay);
    public static readonly StyledProperty<Color> LeftColorProperty =
        AvaloniaProperty.Register<FaderBar, Color>(nameof(LeftColor), Color.Parse("#3AA8FF"));
    public static readonly StyledProperty<Color> RightColorProperty =
        AvaloniaProperty.Register<FaderBar, Color>(nameof(RightColor), Color.Parse("#FF8A3D"));
    public static readonly StyledProperty<bool> ShowLabelsProperty =
        AvaloniaProperty.Register<FaderBar, bool>(nameof(ShowLabels), true);

    static FaderBar()
    {
        AffectsRender<FaderBar>(ValueProperty, LeftColorProperty, RightColorProperty, ShowLabelsProperty);
        FocusableProperty.OverrideDefaultValue<FaderBar>(false);
    }

    public double Value { get => GetValue(ValueProperty); set => SetValue(ValueProperty, value); }
    public Color LeftColor { get => GetValue(LeftColorProperty); set => SetValue(LeftColorProperty, value); }
    public Color RightColor { get => GetValue(RightColorProperty); set => SetValue(RightColorProperty, value); }
    public bool ShowLabels { get => GetValue(ShowLabelsProperty); set => SetValue(ShowLabelsProperty, value); }

    private static readonly IBrush Track = new ImmutableSolidColorBrush(Color.Parse("#0E1013"));
    private static readonly IPen Border = new ImmutablePen(new ImmutableSolidColorBrush(Color.Parse("#262C35")), 1);
    private static readonly IPen Center = new ImmutablePen(new ImmutableSolidColorBrush(Color.Parse("#3A4350")), 1);
    private static readonly IBrush Thumb = new ImmutableSolidColorBrush(Color.Parse("#E8ECF1"));

    private const double Pad = 22; // sitio para las letras A y B

    private bool _dragging;

    public override void Render(DrawingContext context)
    {
        var w = Bounds.Width;
        var h = Bounds.Height;
        context.DrawRectangle(Track, Border, new Rect(0.5, 0.5, w - 1, h - 1), 6, 6);
        context.DrawLine(Center, new Point(w / 2, 4), new Point(w / 2, h - 4));
        var thumbW = Math.Min(36, w / 6);
        var x = Pad + Math.Clamp(Value, 0, 1) * (w - 2 * Pad);
        context.DrawRectangle(Thumb, null, new Rect(x - thumbW / 2, 3, thumbW, h - 6), 4, 4);
        if (!ShowLabels) return;
        var typeface = new Typeface(FontFamily.Default, FontStyle.Normal, FontWeight.Bold);
        var a = new FormattedText("A", System.Globalization.CultureInfo.InvariantCulture, FlowDirection.LeftToRight, typeface, 11, new ImmutableSolidColorBrush(LeftColor));
        var b = new FormattedText("B", System.Globalization.CultureInfo.InvariantCulture, FlowDirection.LeftToRight, typeface, 11, new ImmutableSolidColorBrush(RightColor));
        context.DrawText(a, new Point(8, (h - a.Height) / 2));
        context.DrawText(b, new Point(w - 8 - b.Width, (h - b.Height) / 2));
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) return;
        if (e.ClickCount == 2)
        {
            SetCurrentValue(ValueProperty, 0.5);
            e.Handled = true;
            return;
        }
        _dragging = true;
        e.Pointer.Capture(this);
        Follow(e.GetPosition(this));
        e.Handled = true;
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        if (_dragging) Follow(e.GetPosition(this));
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
        SetCurrentValue(ValueProperty, Math.Clamp(Value + Math.Sign(steps) * 0.05, 0, 1));
        e.Handled = true;
    }

    private void Follow(Point p)
    {
        var w = Bounds.Width - 2 * Pad;
        if (w <= 0) return;
        var v = Math.Clamp((p.X - Pad) / w, 0, 1);
        if (Math.Abs(v - 0.5) < 0.02) v = 0.5; // se engancha al centro
        SetCurrentValue(ValueProperty, v);
    }
}
