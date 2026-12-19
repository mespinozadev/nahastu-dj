namespace DjApp.Core.Audio;

/// <summary>
/// Forma de onda de una pista para dibujarla: por cada trocito de tiempo, el pico de toda la señal y el de los
/// graves (lo que marca el bombo). Se calcula una vez al cargar la pista; tarda unos milisegundos.
/// </summary>
public sealed class Waveform
{
    /// <summary>Trocitos por segundo de pista: suficiente para ver cada golpe con la onda ampliada.</summary>
    public const int DefaultBinsPerSecond = 150;

    /// <summary>Corte del filtro de graves, en Hz.</summary>
    public const double LowCutoffHz = 180;

    private Waveform(float[] peaks, float[] lows, double binsPerSecond, TimeSpan duration)
    {
        Peaks = peaks;
        Lows = lows;
        BinsPerSecond = binsPerSecond;
        Duration = duration;
    }

    /// <summary>Pico de la señal (0..1) en cada trocito.</summary>
    public float[] Peaks { get; }

    /// <summary>Pico de los graves (0..1) en cada trocito.</summary>
    public float[] Lows { get; }

    public double BinsPerSecond { get; }
    public TimeSpan Duration { get; }
    public int Count => Peaks.Length;

    public static Waveform Empty { get; } = new([], [], DefaultBinsPerSecond, TimeSpan.Zero);

    public static Waveform From(AudioTrack track, int binsPerSecond = DefaultBinsPerSecond, CancellationToken ct = default)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(binsPerSecond, 1);
        var frames = track.FrameCount;
        var framesPerBin = Math.Max(1, track.SampleRate / binsPerSecond);
        var count = (frames + framesPerBin - 1) / framesPerBin;
        var peaks = new float[count];
        var lows = new float[count];
        var samples = track.Samples;

        // Paso bajo de un polo (dos veces, para que caiga más) sobre la mezcla mono.
        var a = (float)(1 - Math.Exp(-2 * Math.PI * LowCutoffHz / track.SampleRate));
        float lp1 = 0, lp2 = 0;
        for (var bin = 0; bin < count; bin++)
        {
            if ((bin & 1023) == 0) ct.ThrowIfCancellationRequested();
            var start = bin * framesPerBin;
            var end = Math.Min(frames, start + framesPerBin);
            float peak = 0, low = 0;
            for (var f = start; f < end; f++)
            {
                var mono = (samples[f * 2] + samples[f * 2 + 1]) * 0.5f;
                var abs = Math.Abs(mono);
                if (abs > peak) peak = abs;
                lp1 += a * (mono - lp1);
                lp2 += a * (lp1 - lp2);
                var l = Math.Abs(lp2);
                if (l > low) low = l;
            }
            peaks[bin] = Math.Min(1f, peak);
            lows[bin] = Math.Min(1f, low);
        }
        return new Waveform(peaks, lows, (double)track.SampleRate / framesPerBin, track.Duration);
    }

    /// <summary>Índice del trocito que suena en ese segundo (puede caer fuera de la pista).</summary>
    public int BinAt(double seconds) => (int)Math.Floor(seconds * BinsPerSecond);

    /// <summary>
    /// Reduce la onda a <paramref name="bins"/> columnas (la vista completa de la pista), quedándose con el pico
    /// de cada grupo para que no se pierdan los golpes.
    /// </summary>
    public (float[] Peaks, float[] Lows) Overview(int bins)
    {
        if (bins <= 0 || Count == 0) return ([], []);
        var p = new float[bins];
        var l = new float[bins];
        for (var i = 0; i < bins; i++)
        {
            var from = (int)((long)i * Count / bins);
            var to = Math.Max(from + 1, (int)((long)(i + 1) * Count / bins));
            float mp = 0, ml = 0;
            for (var j = from; j < Math.Min(to, Count); j++)
            {
                if (Peaks[j] > mp) mp = Peaks[j];
                if (Lows[j] > ml) ml = Lows[j];
            }
            p[i] = mp;
            l[i] = ml;
        }
        return (p, l);
    }
}
