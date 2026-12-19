using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Immutable;
using DjApp.Core.Audio;

namespace DjApp.UI.Controls;

/// <summary>Hacia dónde crecen las barras de la onda.</summary>
public enum WaveAnchor
{
    /// <summary>Simétrica respecto al centro.</summary>
    Center,

    /// <summary>Desde el borde izquierdo (o el de arriba, en horizontal).</summary>
    Start,

    /// <summary>Desde el borde derecho (o el de abajo).</summary>
    End
}

/// <summary>
/// Onda ampliada que se desplaza en vivo con la pista, con la rejilla de beats, el cue y la línea de reproducción.
/// Se estira con la velocidad del deck, así dos decks al mismo BPM muestran los beats a la misma distancia.
/// Horizontal (vista A y C) o vertical (vista B). Por dentro dibuja los graves más brillantes: ahí está el bombo.
/// </summary>
public sealed class ScrollingWaveform : Control
{
    public static readonly StyledProperty<Waveform?> WaveformProperty =
        AvaloniaProperty.Register<ScrollingWaveform, Waveform?>(nameof(Waveform));
    public static readonly StyledProperty<double> PositionProperty =
        AvaloniaProperty.Register<ScrollingWaveform, double>(nameof(Position));
    public static readonly StyledProperty<double> RateProperty =
        AvaloniaProperty.Register<ScrollingWaveform, double>(nameof(Rate), 1.0);
    public static readonly StyledProperty<BeatGrid?> GridProperty =
        AvaloniaProperty.Register<ScrollingWaveform, BeatGrid?>(nameof(Grid));
    public static readonly StyledProperty<double> CuePointProperty =
        AvaloniaProperty.Register<ScrollingWaveform, double>(nameof(CuePoint), -1);
    public static readonly StyledProperty<Color> AccentProperty =
        AvaloniaProperty.Register<ScrollingWaveform, Color>(nameof(Accent), Colors.DeepSkyBlue);
    public static readonly StyledProperty<Orientation> OrientationProperty =
        AvaloniaProperty.Register<ScrollingWaveform, Orientation>(nameof(Orientation), Orientation.Horizontal);
    public static readonly StyledProperty<WaveAnchor> AnchorProperty =
        AvaloniaProperty.Register<ScrollingWaveform, WaveAnchor>(nameof(Anchor), WaveAnchor.Center);
    public static readonly StyledProperty<double> SecondsProperty =
        AvaloniaProperty.Register<ScrollingWaveform, double>(nameof(Seconds), 8.0);
    public static readonly StyledProperty<double> PlayheadRatioProperty =
        AvaloniaProperty.Register<ScrollingWaveform, double>(nameof(PlayheadRatio), 0.5);
    public static readonly StyledProperty<bool> ShowPlayheadProperty =
        AvaloniaProperty.Register<ScrollingWaveform, bool>(nameof(ShowPlayhead), true);
    public static readonly StyledProperty<IBrush?> BackgroundProperty =
        AvaloniaProperty.Register<ScrollingWaveform, IBrush?>(nameof(Background));

    static ScrollingWaveform()
    {
        AffectsRender<ScrollingWaveform>(WaveformProperty, PositionProperty, RateProperty, GridProperty, CuePointProperty,
            AccentProperty, OrientationProperty, AnchorProperty, SecondsProperty, PlayheadRatioProperty,
            ShowPlayheadProperty, BackgroundProperty);
    }

    public Waveform? Waveform { get => GetValue(WaveformProperty); set => SetValue(WaveformProperty, value); }
    public double Position { get => GetValue(PositionProperty); set => SetValue(PositionProperty, value); }
    public double Rate { get => GetValue(RateProperty); set => SetValue(RateProperty, value); }
    public BeatGrid? Grid { get => GetValue(GridProperty); set => SetValue(GridProperty, value); }
    public double CuePoint { get => GetValue(CuePointProperty); set => SetValue(CuePointProperty, value); }
    public Color Accent { get => GetValue(AccentProperty); set => SetValue(AccentProperty, value); }
    public Orientation Orientation { get => GetValue(OrientationProperty); set => SetValue(OrientationProperty, value); }
    public WaveAnchor Anchor { get => GetValue(AnchorProperty); set => SetValue(AnchorProperty, value); }

    /// <summary>Segundos reales que caben en pantalla.</summary>
    public double Seconds { get => GetValue(SecondsProperty); set => SetValue(SecondsProperty, value); }

    /// <summary>Dónde va la línea de reproducción (0 = principio, 0,5 = centro).</summary>
    public double PlayheadRatio { get => GetValue(PlayheadRatioProperty); set => SetValue(PlayheadRatioProperty, value); }

    public bool ShowPlayhead { get => GetValue(ShowPlayheadProperty); set => SetValue(ShowPlayheadProperty, value); }
    public IBrush? Background { get => GetValue(BackgroundProperty); set => SetValue(BackgroundProperty, value); }

    private static readonly IPen PlayheadPen = new ImmutablePen(Brushes.White, 2);
    private static readonly IPen BeatPen = new ImmutablePen(new ImmutableSolidColorBrush(Color.FromArgb(70, 255, 255, 255)), 1);
    private static readonly IPen DownbeatPen = new ImmutablePen(new ImmutableSolidColorBrush(Color.FromArgb(170, 255, 255, 255)), 1);
    private static readonly IBrush PastShade = new ImmutableSolidColorBrush(Color.FromArgb(110, 0, 0, 0));

    public override void Render(DrawingContext context)
    {
        var bounds = new Rect(Bounds.Size);
        if (Background is { } bg) context.FillRectangle(bg, bounds);
        var vertical = Orientation == Orientation.Vertical;
        var length = vertical ? bounds.Height : bounds.Width;
        var thickness = vertical ? bounds.Width : bounds.Height;
        if (length < 2 || thickness < 2) return;

        var playhead = Math.Round(length * Math.Clamp(PlayheadRatio, 0, 1));
        var spp = Math.Max(1e-4, Seconds) * Math.Max(0.05, Rate) / length; // segundos de pista por píxel

        if (Waveform is { Count: > 0 } wave)
        {
            var accent = Accent;
            var body = new ImmutableSolidColorBrush(Color.FromArgb(150, accent.R, accent.G, accent.B));
            var core = new ImmutableSolidColorBrush(Lighten(accent, 0.35));
            context.DrawGeometry(body, null, Envelope(wave.Peaks, wave, length, thickness, playhead, spp, vertical));
            context.DrawGeometry(core, null, Envelope(wave.Lows, wave, length, thickness, playhead, spp, vertical));
        }

        if (Grid is { } grid) DrawGrid(context, grid, length, thickness, playhead, spp, vertical);

        if (CuePoint >= 0 && Waveform is not null)
        {
            var at = playhead + (CuePoint - Position) / spp;
            if (at >= 0 && at <= length)
            {
                var cuePen = new ImmutablePen(new ImmutableSolidColorBrush(Lighten(Accent, 0.5)), 2);
                context.DrawLine(cuePen, P(at, 0, vertical), P(at, Math.Min(10, thickness), vertical));
                context.DrawLine(cuePen, P(at, thickness - Math.Min(10, thickness), vertical), P(at, thickness, vertical));
            }
        }

        // Lo que ya sonó, un poco más apagado.
        context.FillRectangle(PastShade, vertical ? new Rect(0, 0, thickness, playhead) : new Rect(0, 0, playhead, thickness));
        if (ShowPlayhead) context.DrawLine(PlayheadPen, P(playhead, 0, vertical), P(playhead, thickness, vertical));
    }

    private Geometry Envelope(float[] values, Waveform wave, double length, double thickness, double playhead, double spp, bool vertical)
    {
        var geometry = new StreamGeometry();
        using var ctx = geometry.Open();
        var columns = (int)Math.Ceiling(length);
        var heights = new double[columns + 1];
        var bps = wave.BinsPerSecond;
        for (var i = 0; i <= columns; i++)
        {
            var t0 = Position + (i - playhead) * spp;
            var t1 = t0 + spp;
            var from = (int)Math.Floor(t0 * bps);
            var to = Math.Max(from + 1, (int)Math.Floor(t1 * bps));
            float peak = 0;
            for (var b = Math.Max(0, from); b < Math.Min(values.Length, to); b++) peak = Math.Max(peak, values[b]);
            heights[i] = peak;
        }

        var anchor = Anchor;
        double Edge(double h, bool outer) => anchor switch
        {
            WaveAnchor.Start => outer ? h * thickness : 0,
            WaveAnchor.End => outer ? thickness - h * thickness : thickness,
            _ => outer ? thickness / 2 - h * thickness / 2 : thickness / 2 + h * thickness / 2
        };

        ctx.BeginFigure(P(0, Edge(heights[0], true), vertical), true);
        for (var i = 1; i <= columns; i++) ctx.LineTo(P(i, Edge(heights[i], true), vertical));
        for (var i = columns; i >= 0; i--) ctx.LineTo(P(i, Edge(heights[i], false), vertical));
        ctx.EndFigure(true);
        return geometry;
    }

    private void DrawGrid(DrawingContext context, BeatGrid grid, double length, double thickness, double playhead, double spp, bool vertical)
    {
        var start = Position - playhead * spp;
        var end = start + length * spp;
        var first = (int)Math.Ceiling(grid.BeatAt(start));
        var last = (int)Math.Floor(grid.BeatAt(end));
        if (last - first > 400) return; // demasiados beats para verlos
        for (var k = first; k <= last; k++)
        {
            var t = grid.Anchor + k * grid.BeatLength;
            var at = playhead + (t - Position) / spp;
            var downbeat = ((k % 4) + 4) % 4 == 0;
            var tick = downbeat ? thickness : Math.Min(thickness, 8);
            context.DrawLine(downbeat ? DownbeatPen : BeatPen, P(at, 0, vertical), P(at, tick * (downbeat ? 1 : 0.5), vertical));
            if (!downbeat) context.DrawLine(BeatPen, P(at, thickness - tick * 0.5, vertical), P(at, thickness, vertical));
        }
    }

    /// <summary>Punto con el eje del tiempo a lo largo (horizontal) o hacia abajo (vertical).</summary>
    private static Point P(double along, double across, bool vertical) => vertical ? new Point(across, along) : new Point(along, across);

    internal static Color Lighten(Color c, double amount) => Color.FromRgb(
        (byte)(c.R + (255 - c.R) * amount), (byte)(c.G + (255 - c.G) * amount), (byte)(c.B + (255 - c.B) * amount));
}
