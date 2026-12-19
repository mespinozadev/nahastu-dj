using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.Immutable;
using DjApp.Core.Audio;

namespace DjApp.UI.Controls;

/// <summary>
/// La pista entera de un vistazo: lo que ya sonó en gris, lo que queda en el color del deck, el cue y, al final,
/// la zona de aviso (los últimos segundos) marcada en rojo.
/// </summary>
public sealed class TrackOverview : Control
{
    public static readonly StyledProperty<Waveform?> WaveformProperty =
        AvaloniaProperty.Register<TrackOverview, Waveform?>(nameof(Waveform));
    public static readonly StyledProperty<double> PositionProperty =
        AvaloniaProperty.Register<TrackOverview, double>(nameof(Position));
    public static readonly StyledProperty<double> DurationProperty =
        AvaloniaProperty.Register<TrackOverview, double>(nameof(Duration));
    public static readonly StyledProperty<double> CuePointProperty =
        AvaloniaProperty.Register<TrackOverview, double>(nameof(CuePoint), -1);
    public static readonly StyledProperty<double> WarningSecondsProperty =
        AvaloniaProperty.Register<TrackOverview, double>(nameof(WarningSeconds), 30);
    public static readonly StyledProperty<Color> AccentProperty =
        AvaloniaProperty.Register<TrackOverview, Color>(nameof(Accent), Colors.DeepSkyBlue);

    static TrackOverview()
    {
        AffectsRender<TrackOverview>(WaveformProperty, PositionProperty, DurationProperty, CuePointProperty,
            WarningSecondsProperty, AccentProperty);
    }

    public Waveform? Waveform { get => GetValue(WaveformProperty); set => SetValue(WaveformProperty, value); }
    public double Position { get => GetValue(PositionProperty); set => SetValue(PositionProperty, value); }
    public double Duration { get => GetValue(DurationProperty); set => SetValue(DurationProperty, value); }
    public double CuePoint { get => GetValue(CuePointProperty); set => SetValue(CuePointProperty, value); }
    public double WarningSeconds { get => GetValue(WarningSecondsProperty); set => SetValue(WarningSecondsProperty, value); }
    public Color Accent { get => GetValue(AccentProperty); set => SetValue(AccentProperty, value); }

    private static readonly IBrush Played = new ImmutableSolidColorBrush(Color.Parse("#5A6472"));
    private static readonly IBrush Empty = new ImmutableSolidColorBrush(Color.Parse("#20252D"));
    private static readonly IBrush Warning = new ImmutableSolidColorBrush(Color.Parse("#FF5A5F"));
    private static readonly IPen PlayheadPen = new ImmutablePen(Brushes.White, 2);

    private Waveform? _cachedFor;
    private int _cachedWidth;
    private float[] _peaks = [];

    public override void Render(DrawingContext context)
    {
        var w = Bounds.Width;
        var h = Bounds.Height;
        if (w < 2 || h < 2) return;
        var duration = Duration > 0 ? Duration : Waveform?.Duration.TotalSeconds ?? 0;
        if (Waveform is not { Count: > 0 } wave || duration <= 0)
        {
            context.FillRectangle(Empty, new Rect(0, h - 2, w, 2));
            return;
        }

        const double bar = 2, gap = 1;
        var columns = Math.Max(1, (int)(w / (bar + gap)));
        if (!ReferenceEquals(_cachedFor, wave) || _cachedWidth != columns)
        {
            _peaks = wave.Overview(columns).Peaks;
            _cachedFor = wave;
            _cachedWidth = columns;
        }

        var accent = new ImmutableSolidColorBrush(Accent);
        var progress = Math.Clamp(Position / duration, 0, 1);
        for (var i = 0; i < _peaks.Length; i++)
        {
            var x = i * (bar + gap);
            var bh = Math.Max(1.5, Math.Sqrt(_peaks[i]) * h); // raíz: que se vean también las partes suaves
            var brush = (i + 0.5) / _peaks.Length < progress ? Played : accent;
            context.FillRectangle(brush, new Rect(x, h - bh, bar, bh));
        }

        if (WarningSeconds > 0 && duration > WarningSeconds)
        {
            var from = (duration - WarningSeconds) / duration * w;
            context.FillRectangle(Warning, new Rect(from, h - 2, w - from, 2));
        }
        if (CuePoint >= 0)
        {
            var cx = CuePoint / duration * w;
            context.FillRectangle(new ImmutableSolidColorBrush(ScrollingWaveform.Lighten(Accent, 0.5)), new Rect(cx - 1, 0, 2, 5));
        }
        var px = progress * w;
        context.DrawLine(PlayheadPen, new Point(px, 0), new Point(px, h));
    }
}
