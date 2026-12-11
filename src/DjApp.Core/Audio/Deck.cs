namespace DjApp.Core.Audio;

public sealed record DeckStatus(
    string Name,
    string? Title,
    bool IsLoading,
    bool IsPlaying,
    bool IsScratchMode,
    TimeSpan Position,
    TimeSpan Duration,
    double PitchPercent,
    double Volume,
    bool Pfl,
    TimeSpan CuePoint);

/// <summary>
/// Un plato. Reproduce una pista en memoria con pitch (cambio de velocidad), cue al estilo CDJ y jog.
/// Los controles llegan desde el hilo MIDI y <see cref="Render"/> desde el hilo de audio:
/// un candado corto protege la posición y el estado.
/// </summary>
public sealed class Deck
{
    private const double MaxBend = 0.3;
    private const double BendPerTick = 0.004;
    private const double BendDecay = 0.85;
    private const double SearchSecondsPerTick = 0.02;
    private const double ScratchSecondsPerTick = 0.004;

    private readonly object _gate = new();
    private readonly int _sampleRate;
    private readonly ShelfFilter _bass;
    private readonly ShelfFilter _treble;

    private AudioTrack? _track;
    private double _position;  // en frames, con decimales
    private double _cue;
    private bool _playing;
    private bool _cuePreview;
    private bool _scratchMode;
    private double _bend;
    private double _pitchFader = 0.5;
    private volatile bool _loading;

    public Deck(string name, int sampleRate)
    {
        Name = name;
        _sampleRate = sampleRate;
        _bass = ShelfFilter.LowShelf(sampleRate);
        _treble = ShelfFilter.HighShelf(sampleRate);
    }

    public string Name { get; }

    /// <summary>Rango del fader de pitch: 0,08 = ±8 %.</summary>
    public double PitchRange { get; set; } = 0.08;

    /// <summary>Si subir el fader de pitch debe acelerar en vez de frenar.</summary>
    public bool InvertPitch { get; set; }

    /// <summary>Fader de canal, 0..1 (lo aplica el mezclador).</summary>
    public double Volume { get; set; } = 1.0;

    /// <summary>Perilla de ganancia 0..1; el centro es 0 dB.</summary>
    public double Gain { get; set; } = 0.5;

    public double TrebleKnob { get; set; } = 0.5;
    public double BassKnob { get; set; } = 0.5;

    /// <summary>Enviar este deck a los auriculares.</summary>
    public bool Pfl { get; set; }

    public bool IsLoaded { get { lock (_gate) return _track is not null; } }
    public bool IsPlaying { get { lock (_gate) return _playing; } }
    public bool IsLoading { get => _loading; set => _loading = value; }

    /// <summary>Velocidad de reproducción según el fader de pitch (1 = original).</summary>
    public double Rate
    {
        get
        {
            var offset = (_pitchFader - 0.5) * 2 * PitchRange;
            return 1 + (InvertPitch ? offset : -offset);
        }
    }

    public void SetPitchFader(double value) => _pitchFader = Math.Clamp(value, 0, 1);

    public void Load(AudioTrack track)
    {
        if (track.SampleRate != _sampleRate)
            throw new ArgumentException($"La pista está a {track.SampleRate} Hz y el motor a {_sampleRate} Hz.");
        lock (_gate)
        {
            _track = track;
            _position = 0;
            _cue = 0;
            _playing = false;
            _cuePreview = false;
            _bend = 0;
        }
    }

    public void PlayPause()
    {
        lock (_gate)
        {
            if (_track is null) return;
            if (_cuePreview)
            {
                _cuePreview = false; // como en un CDJ: play durante la previa del cue sigue sonando
                _playing = true;
                return;
            }
            _playing = !_playing;
        }
    }

    /// <summary>
    /// Cue al estilo CDJ. Sonando: vuelve al punto de cue y pausa.
    /// Parado: marca el cue donde estás y lo previsualiza mientras lo mantienes pulsado.
    /// </summary>
    public void CuePressed()
    {
        lock (_gate)
        {
            if (_track is null) return;
            if (_playing && !_cuePreview)
            {
                _playing = false;
                _position = _cue;
                return;
            }
            _cue = _position;
            _cuePreview = true;
            _playing = true;
        }
    }

    public void CueReleased()
    {
        lock (_gate)
        {
            if (!_cuePreview) return;
            _cuePreview = false;
            _playing = false;
            _position = _cue;
        }
    }

    public void ToggleScratchMode()
    {
        lock (_gate) _scratchMode = !_scratchMode;
    }

    /// <summary>
    /// Jog. Sonando: acelera o frena un momento para cuadrar el beat.
    /// Parado o en modo scratch: mueve la posición de la pista.
    /// </summary>
    public void Jog(int delta)
    {
        lock (_gate)
        {
            if (_track is null || delta == 0) return;
            if (_playing && !_scratchMode)
            {
                _bend = Math.Clamp(_bend + delta * BendPerTick, -MaxBend, MaxBend);
                return;
            }
            var seconds = _scratchMode ? ScratchSecondsPerTick : SearchSecondsPerTick;
            _position = Math.Clamp(_position + delta * seconds * _sampleRate, 0, _track.FrameCount - 1);
        }
    }

    /// <summary>
    /// Escribe <paramref name="frames"/> frames estéreo en <paramref name="output"/> (L, R intercalado),
    /// con ganancia y EQ aplicados y antes del fader de canal. Silencio si está parado.
    /// </summary>
    public void Render(Span<float> output, int frames)
    {
        var block = output[..(frames * 2)];
        bool rendered;
        lock (_gate)
        {
            rendered = RenderLocked(block, frames);
        }

        if (!rendered)
        {
            block.Clear();
            return;
        }

        _bass.SetGainDb(ShelfFilter.KnobToDb(BassKnob));
        _treble.SetGainDb(ShelfFilter.KnobToDb(TrebleKnob));
        if (!_bass.IsFlat) _bass.Process(block);
        if (!_treble.IsFlat) _treble.Process(block);

        var trim = (float)GainToLinear(Gain);
        if (trim != 1f)
        {
            for (var i = 0; i < block.Length; i++) block[i] *= trim;
        }
    }

    private bool RenderLocked(Span<float> block, int frames)
    {
        if (_track is not { } track || !_playing) return false;

        var samples = track.Samples;
        var last = track.FrameCount - 1;
        var rate = Rate * (1 + _bend);
        var pos = _position;

        for (var f = 0; f < frames; f++)
        {
            var i = (int)pos;
            if (i >= last)
            {
                block[(f * 2)..].Clear();
                _playing = false;
                _cuePreview = false;
                pos = last;
                break;
            }
            var frac = (float)(pos - i);
            var s = i * 2;
            block[f * 2] = samples[s] + (samples[s + 2] - samples[s]) * frac;
            block[f * 2 + 1] = samples[s + 1] + (samples[s + 3] - samples[s + 1]) * frac;
            pos += rate;
        }

        _position = pos;
        _bend *= BendDecay;
        if (Math.Abs(_bend) < 1e-4) _bend = 0;
        return true;
    }

    /// <summary>Perilla de ganancia 0..1 a factor lineal: 0 = silencio, centro = 1 (0 dB), tope = 2 (+6 dB).</summary>
    public static double GainToLinear(double knob) => Math.Clamp(knob, 0, 1) * 2;

    public DeckStatus Status()
    {
        lock (_gate)
        {
            var rate = _track?.SampleRate ?? _sampleRate;
            return new DeckStatus(
                Name,
                _track?.Title,
                _loading,
                _playing,
                _scratchMode,
                TimeSpan.FromSeconds(_position / rate),
                _track?.Duration ?? TimeSpan.Zero,
                (Rate - 1) * 100,
                Volume,
                Pfl,
                TimeSpan.FromSeconds(_cue / rate));
        }
    }
}
