namespace DjApp.Core.Audio;

/// <summary>
/// Detecta el BPM y dónde caen los beats de una pista entera, para un tempo estable (lo normal en música
/// grabada). Pasos:
/// 1. Curva de ataques ("onsets"): cuánto sube la energía cada 5 ms, en graves y en toda la banda.
/// 2. Autocorrelación de esa curva para dar con el tempo aproximado dentro de una octava de BPM.
/// 3. Afinado con la transformada de Fourier de la curva en el tempo y sus armónicos, sobre toda la pista:
///    da el BPM con centésimas y la fase, es decir, dónde cae el primer beat.
/// El BPM se da siempre entre <c>minBpm</c> y el doble: una salsa a 180 sale como 90.
/// </summary>
public static class BeatDetector
{
    public const double DefaultMinBpm = 80;

    private const double EnvelopeRate = 200;   // muestras de la curva de ataques por segundo
    private const double LowCutoffHz = 150;
    private const int Harmonics = 4;

    public static BeatGrid? Detect(AudioTrack track, double minBpm = DefaultMinBpm, CancellationToken cancellationToken = default) =>
        Detect(track.Samples, track.SampleRate, minBpm, cancellationToken);

    /// <summary>Devuelve null si la pista es muy corta o no tiene ritmo claro (silencio, un tono fijo…).</summary>
    public static BeatGrid? Detect(float[] stereo, int sampleRate, double minBpm = DefaultMinBpm, CancellationToken cancellationToken = default)
    {
        if (minBpm <= 0) throw new ArgumentOutOfRangeException(nameof(minBpm));
        var hop = Math.Max(1, (int)Math.Round(sampleRate / EnvelopeRate));
        var envRate = (double)sampleRate / hop;
        var count = stereo.Length / 2 / hop;
        if (count < envRate * 4) return null;

        var onset = Onsets(stereo, sampleRate, hop, count, cancellationToken);
        if (onset is null) return null;

        var maxBpm = minBpm * 2;
        var coarse = CoarseBpm(onset, envRate, minBpm, maxBpm, cancellationToken);
        if (coarse is not { } guess) return null;

        // Afinado: primero con pasos de 0,01 BPM cerca de la estimación y luego más fino.
        var best = guess;
        var bestScore = double.MinValue;
        foreach (var (span, step) in new[] { (guess * 0.006, 0.01), (0.012, 0.001) })
        {
            var centre = best;
            for (var bpm = centre - span; bpm <= centre + span; bpm += step)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var score = CombScore(onset, envRate, bpm, out _);
                if (score > bestScore)
                {
                    bestScore = score;
                    best = bpm;
                }
            }
        }

        CombScore(onset, envRate, best, out var phase);
        var beat = 60.0 / best;
        phase = SharpenPhase(onset, envRate, beat, phase);
        // Cada valor de la curva mide la subida dentro de su ventana de 'hop' muestras: el golpe cae en medio.
        var anchor = BeatGrid.Mod(phase + 0.5 / envRate, beat);
        return new BeatGrid(Math.Round(best, 2), anchor);
    }

    private static double[]? Onsets(float[] stereo, int sampleRate, int hop, int count, CancellationToken ct)
    {
        var low = new double[count];
        var full = new double[count];
        var a = Math.Exp(-2 * Math.PI * LowCutoffHz / sampleRate);
        double lp = 0;
        for (var t = 0; t < count; t++)
        {
            if ((t & 1023) == 0) ct.ThrowIfCancellationRequested();
            double el = 0, ef = 0;
            var s = t * hop * 2;
            for (var i = 0; i < hop; i++, s += 2)
            {
                var m = 0.5 * (stereo[s] + stereo[s + 1]);
                lp = lp * a + (1 - a) * m;
                el += lp * lp;
                ef += m * m;
            }
            low[t] = el;
            full[t] = ef;
        }

        var meanLow = low.Average();
        var meanFull = full.Average();
        if (meanFull <= 1e-12) return null;

        var onset = new double[count];
        double prevL = Compress(low[0], meanLow), prevF = Compress(full[0], meanFull);
        for (var t = 1; t < count; t++)
        {
            var l = Compress(low[t], meanLow);
            var f = Compress(full[t], meanFull);
            onset[t] = Math.Max(0, l - prevL) + Math.Max(0, f - prevF);
            prevL = l;
            prevF = f;
        }

        // Quita la media local (≈ medio segundo) para quedarse solo con los golpes.
        var window = (int)(EnvelopeRate / 4);
        var result = new double[count];
        double sum = 0;
        for (var t = 0; t < count; t++)
        {
            sum += onset[t];
            if (t >= 2 * window + 1) sum -= onset[t - 2 * window - 1];
            var centre = t - window;
            if (centre < 0) continue;
            var n = Math.Min(t + 1, 2 * window + 1);
            result[centre] = Math.Max(0, onset[centre] - sum / n);
        }
        return result.Any(x => x > 0) ? result : null;
    }

    private static double Compress(double energy, double mean) => Math.Log(1 + energy / (mean * 0.01 + 1e-12));

    private static double? CoarseBpm(double[] onset, double envRate, double minBpm, double maxBpm, CancellationToken ct)
    {
        var maxLag = (int)Math.Ceiling(60 * envRate / minBpm * Harmonics) + 2;
        maxLag = Math.Min(maxLag, onset.Length - 1);
        var ac = new double[maxLag + 1];
        for (var lag = 1; lag <= maxLag; lag++)
        {
            if ((lag & 31) == 0) ct.ThrowIfCancellationRequested();
            double sum = 0;
            for (var t = 0; t + lag < onset.Length; t++) sum += onset[t] * onset[t + lag];
            ac[lag] = sum / (onset.Length - lag);
        }

        double? best = null;
        var bestScore = 0.0;
        for (var bpm = minBpm; bpm < maxBpm; bpm += 0.05)
        {
            var lag = 60 * envRate / bpm;
            double score = 0;
            for (var k = 1; k <= Harmonics; k++) score += Interp(ac, lag * k);
            if (score > bestScore)
            {
                bestScore = score;
                best = bpm;
            }
        }
        return best;
    }

    /// <summary>
    /// La fase de Fourier sale del "centro de gravedad" de cada golpe, que la cola del sonido retrasa unos
    /// milisegundos. Aquí se busca, cerca de esa fase, el punto donde de verdad están los picos de ataque.
    /// </summary>
    private static double SharpenPhase(double[] onset, double envRate, double beat, double phase)
    {
        var period = beat * envRate;
        var centre = phase * envRate;
        var best = centre;
        var bestScore = double.MinValue;
        for (var p = centre - period / 8; p <= centre + period / 8; p += 0.1)
        {
            double score = 0;
            var start = BeatGrid.Mod(p, period);
            for (var x = start; x < onset.Length - 1; x += period) score += Interp(onset, x);
            if (score > bestScore)
            {
                bestScore = score;
                best = start;
            }
        }
        return best / envRate;
    }

    private static double Interp(double[] values, double x)
    {
        var i = (int)x;
        if (i + 1 >= values.Length) return 0;
        var f = x - i;
        return values[i] + (values[i + 1] - values[i]) * f;
    }

    /// <summary>
    /// Fuerza del pulso a ese BPM: suma de las magnitudes de Fourier de la curva en el tempo y sus armónicos.
    /// <paramref name="phase"/> = segundos hasta el primer beat según la componente fundamental.
    /// </summary>
    private static double CombScore(double[] onset, double envRate, double bpm, out double phase)
    {
        var period = 60 * envRate / bpm; // en muestras de la curva
        double score = 0;
        phase = 0;
        for (var k = 1; k <= Harmonics; k++)
        {
            var w = 2 * Math.PI * k / period;
            double re = 0, im = 0;
            double c = 1, s = 0;
            var cw = Math.Cos(w);
            var sw = Math.Sin(w);
            for (var t = 0; t < onset.Length; t++)
            {
                var o = onset[t];
                if (o != 0)
                {
                    re += o * c;
                    im -= o * s;
                }
                var nc = c * cw - s * sw;
                s = s * cw + c * sw;
                c = nc;
                if ((t & 4095) == 4095)
                {
                    // Renormaliza para que el oscilador no se desvíe en pistas largas.
                    var mag = Math.Sqrt(c * c + s * s);
                    c /= mag;
                    s /= mag;
                }
            }
            score += Math.Sqrt(re * re + im * im) / k;
            if (k == 1)
            {
                var angle = Math.Atan2(-im, re); // pico en t0 ⇒ ángulo = 2π·t0/period
                phase = BeatGrid.Mod(angle / (2 * Math.PI) * period, period) / envRate;
            }
        }
        return score;
    }
}
