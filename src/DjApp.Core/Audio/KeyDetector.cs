using DjApp.Core.Library;

namespace DjApp.Core.Audio;

/// <summary>
/// Calcula la tonalidad de una pista: suma cuánta energía hay en cada una de las 12 notas (el "croma")
/// a lo largo de la canción y la compara con el perfil típico de cada tonalidad mayor y menor
/// (perfiles de Krumhansl-Kessler). Es el método clásico; acierta la mayoría de veces y, cuando falla,
/// suele dar la relativa o la quinta, que en la rueda Camelot casan igual. Si la pista ya trae la
/// tonalidad en sus etiquetas, se usa esa.
/// </summary>
public static class KeyDetector
{
    private const int TargetRate = 11025;
    private const int FrameSize = 8192;
    private const int MaxFrames = 400;
    private const double MinFrequency = 60;
    private const double MaxFrequency = 2000;

    private static readonly double[] MajorProfile = [6.35, 2.23, 3.48, 2.33, 4.38, 4.09, 2.52, 5.19, 2.39, 3.66, 2.29, 2.88];
    private static readonly double[] MinorProfile = [6.33, 2.68, 3.52, 5.38, 2.60, 3.53, 2.54, 4.75, 3.98, 2.69, 3.34, 3.17];

    public static MusicalKey? Detect(AudioTrack track, CancellationToken ct = default) =>
        Detect(track.Samples, track.SampleRate, ct);

    /// <param name="stereo">Estéreo intercalado.</param>
    public static MusicalKey? Detect(ReadOnlySpan<float> stereo, int sampleRate, CancellationToken ct = default)
    {
        var chroma = Chroma(stereo, sampleRate, ct);
        if (chroma is null) return null;
        return BestKey(chroma);
    }

    /// <summary>Energía de cada nota (0 = Do … 11 = Si), o null si la pista es silencio o muy corta.</summary>
    public static double[]? Chroma(ReadOnlySpan<float> stereo, int sampleRate, CancellationToken ct = default)
    {
        var mono = Downsample(stereo, sampleRate, out var rate);
        if (mono.Length < FrameSize || rate < 2 * MinFrequency * 2) return null;

        // Qué nota es cada bin de la FFT (o -1 si cae fuera de rango o entre dos notas).
        var nyquist = rate / 2.0;
        var maxFreq = Math.Min(MaxFrequency, nyquist * 0.9);
        var binNote = new int[FrameSize / 2];
        for (var k = 1; k < binNote.Length; k++)
        {
            var f = (double)k * rate / FrameSize;
            binNote[k] = -1;
            if (f < MinFrequency || f > maxFreq) continue;
            var midi = 69 + 12 * Math.Log2(f / 440);
            var nearest = Math.Round(midi);
            if (Math.Abs(midi - nearest) > 0.35) continue;
            binNote[k] = (int)(((nearest % 12) + 12) % 12);
        }

        var window = new double[FrameSize];
        for (var i = 0; i < FrameSize; i++) window[i] = 0.5 - 0.5 * Math.Cos(2 * Math.PI * i / (FrameSize - 1));

        var hop = FrameSize / 2;
        var frames = (mono.Length - FrameSize) / hop + 1;
        var step = Math.Max(1, frames / MaxFrames); // en pistas largas, un fragmento de cada pocos basta
        var re = new double[FrameSize];
        var im = new double[FrameSize];
        var chroma = new double[12];
        var energy = 0.0;

        for (var frame = 0; frame < frames; frame += step)
        {
            ct.ThrowIfCancellationRequested();
            var start = frame * hop;
            for (var i = 0; i < FrameSize; i++)
            {
                re[i] = mono[start + i] * window[i];
                im[i] = 0;
            }
            Fft.Transform(re, im);

            var frameChroma = new double[12];
            for (var k = 1; k < binNote.Length; k++)
            {
                if (binNote[k] < 0) continue;
                var mag = Math.Sqrt(re[k] * re[k] + im[k] * im[k]);
                frameChroma[binNote[k]] += mag;
            }
            // Cada fragmento pesa lo mismo: así no mandan solo las partes más fuertes.
            var sum = frameChroma.Sum();
            if (sum <= 1e-9) continue;
            energy += sum;
            for (var n = 0; n < 12; n++) chroma[n] += frameChroma[n] / sum;
        }

        return energy < 1e-3 || chroma.Sum() <= 0 ? null : chroma;
    }

    /// <summary>La tonalidad cuyo perfil se parece más al croma (correlación de Pearson).</summary>
    public static MusicalKey? BestKey(double[] chroma)
    {
        MusicalKey? best = null;
        var bestScore = double.NegativeInfinity;
        for (var tonic = 0; tonic < 12; tonic++)
        {
            foreach (var minor in new[] { false, true })
            {
                var profile = minor ? MinorProfile : MajorProfile;
                var score = Correlation(chroma, i => profile[((i - tonic) % 12 + 12) % 12]);
                if (score > bestScore)
                {
                    bestScore = score;
                    best = new MusicalKey(tonic, minor);
                }
            }
        }
        return bestScore > 0.2 ? best : null; // sin una nota clara (ruido, percusión sola) no se adivina
    }

    private static double Correlation(double[] x, Func<int, double> y)
    {
        double mx = x.Average(), my = 0;
        for (var i = 0; i < 12; i++) my += y(i);
        my /= 12;
        double sxy = 0, sxx = 0, syy = 0;
        for (var i = 0; i < 12; i++)
        {
            var dx = x[i] - mx;
            var dy = y(i) - my;
            sxy += dx * dy;
            sxx += dx * dx;
            syy += dy * dy;
        }
        return sxx <= 0 || syy <= 0 ? 0 : sxy / Math.Sqrt(sxx * syy);
    }

    /// <summary>Mono y a unos 11 kHz (media de bloques: basta para notas por debajo de 2 kHz).</summary>
    private static float[] Downsample(ReadOnlySpan<float> stereo, int sampleRate, out int rate)
    {
        var factor = Math.Max(1, sampleRate / TargetRate);
        rate = sampleRate / factor;
        var frames = stereo.Length / 2;
        var mono = new float[frames / factor];
        for (var i = 0; i < mono.Length; i++)
        {
            var sum = 0f;
            var baseIndex = i * factor * 2;
            for (var j = 0; j < factor; j++) sum += stereo[baseIndex + j * 2] + stereo[baseIndex + j * 2 + 1];
            mono[i] = sum / (2 * factor);
        }
        return mono;
    }
}

/// <summary>FFT compleja radix-2 en el sitio (longitud potencia de 2).</summary>
public static class Fft
{
    public static void Transform(double[] re, double[] im)
    {
        var n = re.Length;
        if (n != im.Length || (n & (n - 1)) != 0) throw new ArgumentException("La longitud tiene que ser potencia de 2.");

        for (int i = 1, j = 0; i < n; i++)
        {
            var bit = n >> 1;
            for (; (j & bit) != 0; bit >>= 1) j ^= bit;
            j ^= bit;
            if (i < j)
            {
                (re[i], re[j]) = (re[j], re[i]);
                (im[i], im[j]) = (im[j], im[i]);
            }
        }

        for (var len = 2; len <= n; len <<= 1)
        {
            var angle = -2 * Math.PI / len;
            double wr = Math.Cos(angle), wi = Math.Sin(angle);
            for (var i = 0; i < n; i += len)
            {
                double cr = 1, ci = 0;
                for (var k = 0; k < len / 2; k++)
                {
                    var a = i + k;
                    var b = a + len / 2;
                    var tr = re[b] * cr - im[b] * ci;
                    var ti = re[b] * ci + im[b] * cr;
                    re[b] = re[a] - tr;
                    im[b] = im[a] - ti;
                    re[a] += tr;
                    im[a] += ti;
                    var next = cr * wr - ci * wi;
                    ci = cr * wi + ci * wr;
                    cr = next;
                }
            }
        }
    }
}
