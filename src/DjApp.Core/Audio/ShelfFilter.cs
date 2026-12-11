namespace DjApp.Core.Audio;

/// <summary>
/// Filtro shelving estéreo (biquad, fórmulas RBJ) para el EQ de cada canal.
/// Graves: low shelf a 250 Hz. Agudos: high shelf a 2,5 kHz.
/// </summary>
public sealed class ShelfFilter
{
    private readonly bool _high;
    private readonly double _frequency;
    private readonly int _sampleRate;
    private double _b0 = 1, _b1, _b2, _a1, _a2;
    private double _x1L, _x2L, _y1L, _y2L, _x1R, _x2R, _y1R, _y2R;
    private double _gainDb = double.NaN;

    private ShelfFilter(bool high, double frequency, int sampleRate)
    {
        _high = high;
        _frequency = frequency;
        _sampleRate = sampleRate;
        SetGainDb(0);
    }

    public static ShelfFilter LowShelf(int sampleRate, double frequency = 250) => new(false, frequency, sampleRate);
    public static ShelfFilter HighShelf(int sampleRate, double frequency = 2500) => new(true, frequency, sampleRate);

    public double GainDb => _gainDb;
    public bool IsFlat => Math.Abs(_gainDb) < 0.05;

    public void SetGainDb(double db)
    {
        if (db == _gainDb) return;
        _gainDb = db;

        var a = Math.Pow(10, db / 40);
        var w0 = 2 * Math.PI * _frequency / _sampleRate;
        var cos = Math.Cos(w0);
        var alpha = Math.Sin(w0) / 2 * Math.Sqrt(2);
        var twoSqrtAAlpha = 2 * Math.Sqrt(a) * alpha;

        double b0, b1, b2, a0, a1, a2;
        if (_high)
        {
            b0 = a * ((a + 1) + (a - 1) * cos + twoSqrtAAlpha);
            b1 = -2 * a * ((a - 1) + (a + 1) * cos);
            b2 = a * ((a + 1) + (a - 1) * cos - twoSqrtAAlpha);
            a0 = (a + 1) - (a - 1) * cos + twoSqrtAAlpha;
            a1 = 2 * ((a - 1) - (a + 1) * cos);
            a2 = (a + 1) - (a - 1) * cos - twoSqrtAAlpha;
        }
        else
        {
            b0 = a * ((a + 1) - (a - 1) * cos + twoSqrtAAlpha);
            b1 = 2 * a * ((a - 1) - (a + 1) * cos);
            b2 = a * ((a + 1) - (a - 1) * cos - twoSqrtAAlpha);
            a0 = (a + 1) + (a - 1) * cos + twoSqrtAAlpha;
            a1 = -2 * ((a - 1) + (a + 1) * cos);
            a2 = (a + 1) + (a - 1) * cos - twoSqrtAAlpha;
        }

        _b0 = b0 / a0;
        _b1 = b1 / a0;
        _b2 = b2 / a0;
        _a1 = a1 / a0;
        _a2 = a2 / a0;
    }

    /// <summary>Respuesta en frecuencia teórica (magnitud), para pruebas.</summary>
    public double MagnitudeAt(double frequency)
    {
        var w = 2 * Math.PI * frequency / _sampleRate;
        var (c1, s1, c2, s2) = (Math.Cos(w), Math.Sin(w), Math.Cos(2 * w), Math.Sin(2 * w));
        var numRe = _b0 + _b1 * c1 + _b2 * c2;
        var numIm = -(_b1 * s1 + _b2 * s2);
        var denRe = 1 + _a1 * c1 + _a2 * c2;
        var denIm = -(_a1 * s1 + _a2 * s2);
        return Math.Sqrt((numRe * numRe + numIm * numIm) / (denRe * denRe + denIm * denIm));
    }

    /// <summary>Procesa en el sitio un bloque estéreo intercalado.</summary>
    public void Process(Span<float> interleaved)
    {
        for (var i = 0; i + 1 < interleaved.Length; i += 2)
        {
            double xl = interleaved[i];
            var yl = _b0 * xl + _b1 * _x1L + _b2 * _x2L - _a1 * _y1L - _a2 * _y2L;
            _x2L = _x1L; _x1L = xl; _y2L = _y1L; _y1L = yl;

            double xr = interleaved[i + 1];
            var yr = _b0 * xr + _b1 * _x1R + _b2 * _x2R - _a1 * _y1R - _a2 * _y2R;
            _x2R = _x1R; _x1R = xr; _y2R = _y1R; _y1R = yr;

            interleaved[i] = (float)yl;
            interleaved[i + 1] = (float)yr;
        }
    }

    /// <summary>
    /// Perilla de EQ (0..1) a decibelios: centro = 0 dB, tope = +6 dB, mínimo = -26 dB (casi corte).
    /// </summary>
    public static double KnobToDb(double knob)
    {
        knob = Math.Clamp(knob, 0, 1);
        return knob >= 0.5 ? (knob - 0.5) / 0.5 * 6 : -26 * (1 - knob / 0.5);
    }
}
