using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.Immutable;

namespace DjApp.UI.Controls;

/// <summary>Perilla (solo muestra): EQ, ganancia, cascos. Marca desde el centro hacia donde está girada.</summary>
public sealed class Knob : Control
{
    public static readonly StyledProperty<double> ValueProperty =
        AvaloniaProperty.Register<Knob, double>(nameof(Value), 0.5);
    public static readonly StyledProperty<Color> AccentProperty =
        AvaloniaProperty.Register<Knob, Color>(nameof(Accent), Color.Parse("#C9D1DB"));
    public static readonly StyledProperty<bool> BipolarProperty =
        AvaloniaProperty.Register<Knob, bool>(nameof(Bipolar), true);

    static Knob()
    {
        AffectsRender<Knob>(ValueProperty, AccentProperty, BipolarProperty);
    }

    public double Value { get => GetValue(ValueProperty); set => SetValue(ValueProperty, value); }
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

    /// <summary>Punto del círculo; 0 = arriba, sentido horario.</summary>
    private static Point OnCircle(Point c, double r, double angle) => new(c.X + r * Math.Sin(angle), c.Y - r * Math.Cos(angle));
}
