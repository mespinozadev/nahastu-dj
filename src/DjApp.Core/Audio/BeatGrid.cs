namespace DjApp.Core.Audio;

/// <summary>
/// Rejilla de beats de una pista: un beat cada <see cref="BeatLength"/> segundos, con uno de ellos en
/// <see cref="Anchor"/>. Los tiempos son de la pista (sin aplicar el pitch).
/// </summary>
public sealed record BeatGrid(double Bpm, double Anchor)
{
    public double BeatLength => 60.0 / Bpm;

    /// <summary>Beats transcurridos desde el ancla en ese segundo de la pista (con decimales; negativo antes del ancla).</summary>
    public double BeatAt(double seconds) => (seconds - Anchor) / BeatLength;

    /// <summary>Segundos desde el último beat (0 ≤ x &lt; <see cref="BeatLength"/>).</summary>
    public double SinceBeat(double seconds) => Mod(seconds - Anchor, BeatLength);

    /// <summary>Mueve la rejilla entera, por ejemplo cuando el beat detectado cae un poco antes o después.</summary>
    public BeatGrid Shifted(double seconds) => this with { Anchor = Anchor + seconds };

    /// <summary>Multiplica el BPM (0,5 = mitad, 2 = doble) sin mover el ancla.</summary>
    public BeatGrid Scaled(double factor) => this with { Bpm = Bpm * factor };

    /// <summary>Pone un beat justo en ese segundo, sin cambiar el BPM.</summary>
    public BeatGrid AnchoredAt(double seconds) => this with { Anchor = seconds };

    internal static double Mod(double x, double m) => ((x % m) + m) % m;
}
