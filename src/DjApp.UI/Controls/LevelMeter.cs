using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Immutable;
using DjApp.UI.ViewModels;

namespace DjApp.UI.Controls;

/// <summary>Medidor de nivel por segmentos: verde, amarillo desde −6 dB y rojo desde 0 dB (satura).</summary>
public sealed class LevelMeter : Control
{
    public static readonly StyledProperty<double> ValueProperty =
        AvaloniaProperty.Register<LevelMeter, double>(nameof(Value));
    public static readonly StyledProperty<Orientation> OrientationProperty =
        AvaloniaProperty.Register<LevelMeter, Orientation>(nameof(Orientation), Orientation.Vertical);
    public static readonly StyledProperty<int> SegmentsProperty =
        AvaloniaProperty.Register<LevelMeter, int>(nameof(Segments), 14);
    public static readonly StyledProperty<double> GapProperty =
        AvaloniaProperty.Register<LevelMeter, double>(nameof(Gap), 2);

    static LevelMeter()
    {
        AffectsRender<LevelMeter>(ValueProperty, OrientationProperty, SegmentsProperty, GapProperty);
    }

    /// <summary>0..1, ya en escala de medidor (ver <see cref="MeterMath"/>).</summary>
    public double Value { get => GetValue(ValueProperty); set => SetValue(ValueProperty, value); }
    public Orientation Orientation { get => GetValue(OrientationProperty); set => SetValue(OrientationProperty, value); }
    public int Segments { get => GetValue(SegmentsProperty); set => SetValue(SegmentsProperty, value); }
    public double Gap { get => GetValue(GapProperty); set => SetValue(GapProperty, value); }

    private static readonly IBrush Off = new ImmutableSolidColorBrush(Color.Parse("#2A3039"));
    private static readonly IBrush Green = new ImmutableSolidColorBrush(Color.Parse("#3DDC97"));
    private static readonly IBrush Yellow = new ImmutableSolidColorBrush(Color.Parse("#F5C451"));
    private static readonly IBrush Red = new ImmutableSolidColorBrush(Color.Parse("#FF5A5F"));

    /// <summary>Color del segmento cuyo borde superior está en <paramref name="top"/> (0..1 de la escala).</summary>
    public static IBrush ColorAt(double top) => top > MeterMath.ZeroDb + 1e-9 ? Red : top > MeterMath.WarnDb + 1e-9 ? Yellow : Green;

    public override void Render(DrawingContext context)
    {
        var n = Math.Max(1, Segments);
        var vertical = Orientation == Orientation.Vertical;
        var length = vertical ? Bounds.Height : Bounds.Width;
        var thickness = vertical ? Bounds.Width : Bounds.Height;
        var seg = (length - Gap * (n - 1)) / n;
        if (seg <= 0 || thickness <= 0) return;
        var lit = (int)Math.Round(Math.Clamp(Value, 0, 1) * n);
        for (var i = 0; i < n; i++)
        {
            var brush = i < lit ? ColorAt((i + 1.0) / n) : Off;
            var offset = i * (seg + Gap);
            var rect = vertical
                ? new Rect(0, length - offset - seg, thickness, seg)
                : new Rect(offset, 0, seg, thickness);
            context.DrawRectangle(brush, null, rect, 1.5, 1.5);
        }
    }
}
