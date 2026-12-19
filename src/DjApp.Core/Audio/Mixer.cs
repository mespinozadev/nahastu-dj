namespace DjApp.Core.Audio;

/// <summary>
/// Mezcla los dos decks. Salida master en los canales 1-2 de la tarjeta y, si tiene exactamente 4
/// (como la de la Party Mix), auriculares en los canales 3-4.
/// </summary>
public sealed class Mixer
{
    private float[] _a = Array.Empty<float>();
    private float[] _b = Array.Empty<float>();
    private readonly object _meterGate = new();
    private float _peakA, _peakB, _peakMaster;

    /// <param name="stretcherFactory">Crea el keylock de cada deck (recibe la frecuencia); sin él no hay keylock.</param>
    public Mixer(int sampleRate, Func<int, ITimeStretcher>? stretcherFactory = null)
    {
        SampleRate = sampleRate;
        DeckA = new Deck("A", sampleRate, stretcherFactory?.Invoke(sampleRate));
        DeckB = new Deck("B", sampleRate, stretcherFactory?.Invoke(sampleRate));
    }

    public int SampleRate { get; }
    public Deck DeckA { get; }
    public Deck DeckB { get; }

    /// <summary>0 = todo deck A, 1 = todo deck B.</summary>
    public double Crossfader { get; set; } = 0.5;

    public double MasterGain { get; set; } = 0.8;
    public double HeadGain { get; set; } = 0.8;

    /// <summary>0 = solo lo que marcas con PFL, 1 = solo el master.</summary>
    public double HeadMix { get; set; } = 0.0;

    /// <summary>Curva DJ: los dos a tope en el centro; cada lado cae hasta 0 en su extremo.</summary>
    public static (double A, double B) CrossfaderGains(double position)
    {
        position = Math.Clamp(position, 0, 1);
        return (Math.Min(1, 2 * (1 - position)), Math.Min(1, 2 * position));
    }

    /// <summary>Perilla de volumen 0..1 a factor lineal con curva suave (cuadrática).</summary>
    public static double KnobToLinear(double knob) => Math.Clamp(knob, 0, 1) * Math.Clamp(knob, 0, 1);

    /// <summary>Rellena un bloque intercalado de <paramref name="channels"/> canales.</summary>
    public void Render(Span<float> output, int frames, int channels)
    {
        if (channels < 2) throw new ArgumentOutOfRangeException(nameof(channels), "Se necesitan al menos 2 canales.");
        EnsureCapacity(frames * 2);
        var a = _a.AsSpan(0, frames * 2);
        var b = _b.AsSpan(0, frames * 2);
        DeckA.SyncTick();
        DeckB.SyncTick();
        DeckA.Render(a, frames);
        DeckB.Render(b, frames);

        var (xa, xb) = CrossfaderGains(Crossfader);
        var master = KnobToLinear(MasterGain);
        var ga = (float)(KnobToLinear(DeckA.Volume) * xa * master);
        var gb = (float)(KnobToLinear(DeckB.Volume) * xb * master);

        var phones = channels == 4; // 4 canales = tarjeta DJ (master + auriculares); 6 u 8 = surround, no se toca
        var pflA = DeckA.Pfl ? 1f : 0f;
        var pflB = DeckB.Pfl ? 1f : 0f;
        var mix = (float)Math.Clamp(HeadMix, 0, 1);
        var head = (float)KnobToLinear(HeadGain);

        var block = output[..(frames * channels)];
        block.Clear();
        float pa = 0, pb = 0, pm = 0;
        for (var f = 0; f < frames; f++)
        {
            var o = f * channels;
            var l = a[f * 2] * ga + b[f * 2] * gb;
            var r = a[f * 2 + 1] * ga + b[f * 2 + 1] * gb;
            block[o] = Clip(l);
            block[o + 1] = Clip(r);
            pa = Math.Max(pa, Math.Max(Math.Abs(a[f * 2]), Math.Abs(a[f * 2 + 1])));
            pb = Math.Max(pb, Math.Max(Math.Abs(b[f * 2]), Math.Abs(b[f * 2 + 1])));
            pm = Math.Max(pm, Math.Max(Math.Abs(l), Math.Abs(r)));

            if (phones)
            {
                var cueL = a[f * 2] * pflA + b[f * 2] * pflB;
                var cueR = a[f * 2 + 1] * pflA + b[f * 2 + 1] * pflB;
                block[o + 2] = Clip((cueL * (1 - mix) + l * mix) * head);
                block[o + 3] = Clip((cueR * (1 - mix) + r * mix) * head);
            }
        }

        lock (_meterGate)
        {
            _peakA = Math.Max(_peakA, pa);
            _peakB = Math.Max(_peakB, pb);
            _peakMaster = Math.Max(_peakMaster, pm);
        }
    }

    /// <summary>
    /// Picos desde la última lectura (para los medidores de nivel) y los pone a cero. El de cada canal es antes del
    /// fader de volumen, como en una mesa: sirve para ajustar la ganancia. El del master es lo que sale.
    /// 1 = 0 dBFS; el master por encima de 1 se recorta.
    /// </summary>
    public MeterLevels TakePeaks()
    {
        lock (_meterGate)
        {
            var levels = new MeterLevels(_peakA, _peakB, _peakMaster);
            _peakA = _peakB = _peakMaster = 0;
            return levels;
        }
    }

    private static float Clip(float x) => x > 1f ? 1f : x < -1f ? -1f : x;

    private void EnsureCapacity(int samples)
    {
        if (_a.Length >= samples) return;
        _a = new float[samples];
        _b = new float[samples];
    }
}

/// <summary>Picos de nivel (0..1, lineales) del deck A, el deck B y el master.</summary>
public readonly record struct MeterLevels(float A, float B, float Master);
