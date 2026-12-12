using Avalonia;
using Avalonia.Controls;
using Avalonia.Data;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Media.Immutable;

namespace DjApp.UI.Controls;

/// <summary>
/// Perilla: EQ, ganancia, cascos, master. Marca desde el centro hacia donde está girada. Se mueve con el ratón:
/// arrastrar arriba/abajo, la rueda, y doble clic la deja en su valor de fábrica (la mesa manda en cuanto la tocas).
/// </summary>
public sealed class Knob : Control
{
    public static readonly StyledProperty<double> ValueProperty =
        AvaloniaProperty.Register<Knob, double>(nameof(Value), 0.5, defaultBindingMode: BindingMode.TwoWay);
    public static readonly StyledProperty<double> DefaultValueProperty =
        AvaloniaProperty.Register<Knob, double>(nameof(DefaultValue), 0.5);
    public static readonly StyledProperty<Color> AccentProperty =
        AvaloniaProperty.Register<Knob, Color>(nameof(Accent), Color.Parse("#C9D1DB"));
    public static readonly StyledProperty<bool> BipolarProperty =
        AvaloniaProperty.Register<Knob, bool>(nameof(Bipolar), true);

    static Knob()
    {
        AffectsRender<Knob>(ValueProperty, AccentProperty, BipolarProperty);
        FocusableProperty.OverrideDefaultValue<Knob>(false);
        CursorProperty.OverrideDefaultValue<Knob>(new Cursor(StandardCursorType.SizeNorthSouth));
    }

    public double Value { get => GetValue(ValueProperty); set => SetValue(ValueProperty, value); }

    /// <summary>A dónde vuelve con doble clic (0,5 = centro; EQ plano).</summary>
    public double DefaultValue { get => GetValue(DefaultValueProperty); set => SetValue(DefaultValueProperty, value); }

    /// <summary>Píxeles de arrastre para ir de un extremo al otro.</summary>
    public const double DragRange = 150;

    /// <summary>Cuánto gira con cada paso de la rueda.</summary>
    public const double WheelStep = 0.05;
    public Color Accent { get => GetValue(AccentProperty); set => SetValue(AccentProperty, value); }

    /// <summary>true = el arco sale del centro (EQ); false = sale del mínimo (volumen).</summary>
    public bool Bipolar { get => GetValue(BipolarProperty); set => SetValue(BipolarProperty, value); }

    private static readonly IBrush Face = new ImmutableSolidColorBrush(Color.Parse("#20252D"));
    private static readonly IPen Rim = new ImmutablePen(new ImmutableSolidColorBrush(Color.Parse("#3A4350")), 1);

    private const double Sweep = 135; // grados a cada lado

    public override void Render(DrawingContext context)
    {
        var size = Math.Min(Bounds.Width, Bounds.Height);
        if (size < 8) return;
        var c = new Point(Bounds.Width / 2, Bounds.Height / 2);
        var r = size / 2 - 1;
        context.DrawEllipse(Face, Rim, c, r, r);

        var accent = new ImmutableSolidColorBrush(Accent);
        var angle = (-Sweep + Math.Clamp(Value, 0, 1) * 2 * Sweep) * Math.PI / 180;
        var start = (Bipolar ? 0 : -Sweep) * Math.PI / 180;
        if (Math.Abs(angle - start) > 0.01)
        {
            var arcR = r + 0.5 - 2;
            var geometry = new StreamGeometry();
            using (var ctx = geometry.Open())
            {
                ctx.BeginFigure(OnCircle(c, arcR, start), false);
                ctx.ArcTo(OnCircle(c, arcR, angle), new Size(arcR, arcR), 0, Math.Abs(angle - start) > Math.PI,
                    angle > start ? SweepDirection.Clockwise : SweepDirection.CounterClockwise);
                ctx.EndFigure(false);
            }
            context.DrawGeometry(null, new ImmutablePen(new ImmutableSolidColorBrush(Color.FromArgb(150, Accent.R, Accent.G, Accent.B)), 2), geometry);
        }
        context.DrawLine(new ImmutablePen(accent, 2.2, lineCap: PenLineCap.Round), OnCircle(c, r * 0.25, angle), OnCircle(c, r * 0.8, angle));
    }

    private Point? _dragFrom;
    private double _dragStartValue;

    /// <summary>Valor tras arrastrar <paramref name="dy"/> píxeles desde <paramref name="start"/> (arriba = sube).</summary>
    public static double DraggedValue(double start, double dy) => Math.Clamp(start - dy / DragRange, 0, 1);

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) return;
        if (e.ClickCount == 2)
        {
            SetCurrentValue(ValueProperty, DefaultValue);
            _dragFrom = null;
            e.Handled = true;
            return;
        }
        _dragFrom = e.GetPosition(this);
        _dragStartValue = Value;
        e.Pointer.Capture(this);
        e.Handled = true;
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        if (_dragFrom is not { } from) return;
        SetCurrentValue(ValueProperty, DraggedValue(_dragStartValue, e.GetPosition(this).Y - from.Y));
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);
        _dragFrom = null;
        e.Pointer.Capture(null);
    }

    protected override void OnPointerCaptureLost(PointerCaptureLostEventArgs e)
    {
        base.OnPointerCaptureLost(e);
        _dragFrom = null;
    }

    protected override void OnPointerWheelChanged(PointerWheelEventArgs e)
    {
        base.OnPointerWheelChanged(e);
        if (e.Delta.Y == 0) return;
        SetCurrentValue(ValueProperty, Math.Clamp(Value + Math.Sign(e.Delta.Y) * WheelStep, 0, 1));
        e.Handled = true;
    }

    /// <summary>Punto del círculo; 0 = arriba, sentido horario.</summary>
    private static Point OnCircle(Point c, double r, double angle) => new(c.X + r * Math.Sin(angle), c.Y - r * Math.Cos(angle));
}
