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
    TimeSpan CuePoint,
    double? Bpm = null,
    double? EffectiveBpm = null,
    double? Beat = null,
    bool IsAnalyzing = false,
    bool IsSynced = false,
    bool Keylock = false,
    bool PitchHeld = false);

/// <summary>
/// Un plato. Reproduce una pista en memoria con pitch (cambio de velocidad), cue al estilo CDJ, jog,
/// rejilla de beats, sync con el otro deck y keylock (velocidad sin cambiar el tono).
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
    private readonly ITimeStretcher? _stretcher;
    private const int FeedChunk = 512;

    private AudioTrack? _track;
    private double _position;  // en frames, con decimales
    private double _cue;
    private bool _playing;
    private bool _cuePreview;
    private bool _scratchMode;
    private double _bend;
    private double _pitchFader = 0.5;
    private volatile bool _loading;
    private volatile bool _analyzing;
    private volatile BeatGrid? _grid;

    // Sync: si hay líder, la velocidad la marca él. Al soltar el sync, la velocidad se queda fija
    // ("retenida") hasta que el fader de pitch pasa por ella, para que no pegue un salto.
    private volatile Deck? _leader;
    private double _syncRate = double.NaN;
    private double _heldRate = double.NaN;
    private bool _alignPending;

    // Keylock
    private volatile bool _keylock;
    private bool _stretching;
    private double _feed; // siguiente frame de la pista que entra al keylock

    public Deck(string name, int sampleRate, ITimeStretcher? stretcher = null)
    {
        Name = name;
        _sampleRate = sampleRate;
        _bass = ShelfFilter.LowShelf(sampleRate);
        _treble = ShelfFilter.HighShelf(sampleRate);
        _stretcher = stretcher;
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

    /// <summary>
    /// Enviar este deck a los auriculares. Empieza encendido, como los botones PFL de la Party Mix al arrancar.
    /// </summary>
    public bool Pfl { get; set; } = true;

    public bool IsLoaded { get { lock (_gate) return _track is not null; } }
    public bool IsPlaying { get { lock (_gate) return _playing; } }
    public bool IsLoading { get => _loading; set => _loading = value; }

    /// <summary>Calculando el BPM de la pista recién cargada.</summary>
    public bool IsAnalyzing { get => _analyzing; set => _analyzing = value; }

    /// <summary>Pista cargada (null si no hay).</summary>
    public AudioTrack? Track { get { lock (_gate) return _track; } }

    /// <summary>Rejilla de beats de la pista cargada; null hasta que se analiza o si no tiene ritmo claro.</summary>
    public BeatGrid? Grid => _grid;

    /// <summary>Cambiar velocidad sin cambiar el tono. Necesita un <see cref="ITimeStretcher"/>; sin él no hace nada.</summary>
    public bool Keylock
    {
        get => _keylock && _stretcher is not null;
        set => _keylock = value;
    }

    public bool IsSynced => _leader is not null;

    /// <summary>Deck cuyo tempo sigue este, si está en sync.</summary>
    public Deck? Leader => _leader;

    /// <summary>Velocidad que marca el fader de pitch (1 = original).</summary>
    public double FaderRate => FaderRateAt(_pitchFader);

    /// <summary>Velocidad de reproducción real: la del sync, la retenida tras soltarlo o la del fader.</summary>
    public double Rate
    {
        get
        {
            var sync = _syncRate;
            if (_leader is not null && !double.IsNaN(sync)) return sync;
            var held = _heldRate;
            return double.IsNaN(held) ? FaderRate : held;
        }
    }

    /// <summary>BPM al que suena ahora (BPM de la pista × velocidad).</summary>
    public double? EffectiveBpm => _grid is { } g ? g.Bpm * Rate : null;

    private double FaderRateAt(double fader)
    {
        var offset = (fader - 0.5) * 2 * PitchRange;
        return 1 + (InvertPitch ? offset : -offset);
    }

    /// <summary>
    /// Mueve el fader de pitch. Si el deck estaba en sync, el sync se suelta; la velocidad no salta,
    /// se queda donde estaba hasta que el fader la alcanza (como la "recogida" de Serato).
    /// </summary>
    public void SetPitchFader(double value)
    {
        lock (_gate)
        {
            var before = FaderRate;
            _pitchFader = Math.Clamp(value, 0, 1);
            if (_leader is not null) ReleaseSyncLocked();
            if (double.IsNaN(_heldRate)) return;
            var now = FaderRate;
            if ((before - _heldRate) * (now - _heldRate) <= 0 || Math.Abs(now - _heldRate) < 0.001) _heldRate = double.NaN;
        }
    }

    /// <summary>Pone o quita la rejilla (al terminar el análisis o al editarla a mano).</summary>
    public void SetGrid(BeatGrid? grid) => _grid = grid;

    /// <summary>Mueve la rejilla unos segundos (positivo = más tarde).</summary>
    public void ShiftGrid(double seconds)
    {
        if (_grid is { } g) _grid = g.Shifted(seconds);
    }

    /// <summary>BPM ×2 o ÷2 cuando la detección cogió el doble o la mitad.</summary>
    public void ScaleBpm(double factor)
    {
        if (_grid is { } g) _grid = g.Scaled(factor);
    }

    /// <summary>Pone un beat de la rejilla justo donde está sonando ahora.</summary>
    public void SetBeatHere()
    {
        if (_grid is { } g) _grid = g.AnchoredAt(PositionSeconds);
    }

    public double PositionSeconds { get { lock (_gate) return _position / _sampleRate; } }

    /// <summary>Punto de cue en segundos.</summary>
    public double CueSeconds { get { lock (_gate) return _cue / _sampleRate; } }

    /// <summary>
    /// Pone el cue guardado de la pista. Si el deck está parado, salta a él (como Serato al cargar una pista
    /// que ya tenía cue).
    /// </summary>
    public void SetCue(double seconds)
    {
        lock (_gate)
        {
            if (_track is null) return;
            _cue = Math.Clamp(seconds * _sampleRate, 0, _track.FrameCount - 1);
            if (!_playing) SeekLocked(_cue);
        }
    }

    /// <summary>
    /// Sigue el tempo de <paramref name="leader"/> y, en el siguiente bloque de audio, alinea el beat con él.
    /// Si este deck no tiene BPM, o el líder tampoco, devuelve false y no cambia nada.
    /// </summary>
    public bool SyncTo(Deck leader)
    {
        if (ReferenceEquals(leader, this)) throw new ArgumentException("Un deck no puede seguirse a sí mismo.", nameof(leader));
        if (SyncRateFor(leader) is not { } rate) return false;
        lock (_gate)
        {
            _leader = leader;
            _syncRate = rate;
            _heldRate = double.NaN;
            _alignPending = true;
        }
        return true;
    }

    /// <summary>Quita el sync; la velocidad queda retenida hasta que el fader de pitch la alcance.</summary>
    public void Unsync()
    {
        lock (_gate)
        {
            if (_leader is not null) ReleaseSyncLocked();
        }
    }

    /// <summary>Vuelve a alinear el beat con el líder en el siguiente bloque (al dar play estando en sync).</summary>
    public void RequestAlign()
    {
        lock (_gate)
        {
            if (_leader is not null) _alignPending = true;
        }
    }

    private void ReleaseSyncLocked()
    {
        _heldRate = Rate;
        _leader = null;
        _syncRate = double.NaN;
        _alignPending = false;
        if (Math.Abs(FaderRate - _heldRate) < 0.001) _heldRate = double.NaN;
    }

    /// <summary>
    /// Velocidad para sonar al mismo BPM que <paramref name="leader"/>. Si las pistas van a la mitad o al doble
    /// una de la otra (90 contra 180), se cuadra con el múltiplo más cercano en vez de duplicar la velocidad.
    /// </summary>
    public double? SyncRateFor(Deck leader)
    {
        if (_grid is not { } own || leader.EffectiveBpm is not { } target) return null;
        var ratio = target / own.Bpm;
        while (ratio >= Math.Sqrt(2)) ratio /= 2;
        while (ratio < 1 / Math.Sqrt(2)) ratio *= 2;
        return ratio;
    }

    /// <summary>
    /// Lo llama el mezclador al principio de cada bloque, con los dos decks quietos entre bloques:
    /// actualiza la velocidad del sync (por si el líder movió su pitch) y hace la alineación pendiente.
    /// </summary>
    public void SyncTick()
    {
        if (_leader is not { } leader) return;
        if (SyncRateFor(leader) is { } syncRate) _syncRate = syncRate;

        bool align;
        lock (_gate) align = _alignPending;
        if (!align || leader.Grid is not { } lg || _grid is not { } g) return;

        // Tiempo real (con el pitch aplicado) desde el último beat de cada deck.
        var leaderRate = leader.Rate;
        var sinceLeader = lg.SinceBeat(leader.PositionSeconds) / leaderRate;
        lock (_gate)
        {
            _alignPending = false;
            if (_track is null) return;
            var rate = Rate;
            var pos = _position / _sampleRate;
            var sinceOwn = g.SinceBeat(pos) / rate;
            // Si un deck va a la mitad de tempo que el otro, basta con cuadrar el beat más corto.
            var unit = Math.Min(lg.BeatLength / leaderRate, g.BeatLength / rate);
            var diff = (sinceLeader % unit) - (sinceOwn % unit);
            if (diff >= unit / 2) diff -= unit;
            if (diff < -unit / 2) diff += unit;
            var target = pos + diff * rate;
            if (target < 0) target += unit * rate;
            SeekLocked(target * _sampleRate);
        }
    }

    private void SeekLocked(double frame)
    {
        if (_track is null) return;
        _position = Math.Clamp(frame, 0, _track.FrameCount - 1);
        _stretching = false; // el keylock vuelve a empezar desde la nueva posición
    }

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
            _grid = null;
            _stretching = false;
            if (_leader is not null) ReleaseSyncLocked();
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
                SeekLocked(_cue);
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
            SeekLocked(_cue);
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
            SeekLocked(_position + delta * seconds * _sampleRate);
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

        var rate = Rate * (1 + _bend);
        // En modo scratch el keylock se aparta, como en Serato: el scratch tiene que sonar a disco.
        if (_keylock && _stretcher is not null && !_scratchMode)
        {
            RenderStretched(track, block, frames, rate);
        }
        else
        {
            _stretching = false;
            RenderResampled(track, block, frames, rate);
        }

        _bend *= BendDecay;
        if (Math.Abs(_bend) < 1e-4) _bend = 0;
        return true;
    }

    /// <summary>Keylock: la pista entra al estirador en orden y sale al tempo pedido con el tono original.</summary>
    private void RenderStretched(AudioTrack track, Span<float> block, int frames, double tempo)
    {
        var st = _stretcher!;
        if (!_stretching)
        {
            st.Clear();
            _feed = Math.Floor(_position);
            _stretching = true;
        }
        st.Tempo = tempo;

        var last = track.FrameCount - 1;
        while (st.AvailableFrames < frames && _feed < last)
        {
            var start = (int)_feed;
            var n = Math.Min(FeedChunk, last - start);
            st.Put(track.Samples.AsSpan(start * 2, n * 2), n);
            _feed = start + n;
        }

        var got = st.Receive(block, frames);
        if (got < frames)
        {
            block[(got * 2)..].Clear();
            if (_feed >= last)
            {
                _playing = false;
                _cuePreview = false;
                _position = last;
                _stretching = false;
                return;
            }
        }
        // La posición avanza al ritmo del tempo; es la que se oye (el estirador no adelanta ni atrasa la pista).
        _position = Math.Min(_position + tempo * got, last);
    }

    private void RenderResampled(AudioTrack track, Span<float> block, int frames, double rate)
    {
        var samples = track.Samples;
        var last = track.FrameCount - 1;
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
    }

    /// <summary>Perilla de ganancia 0..1 a factor lineal: 0 = silencio, centro = 1 (0 dB), tope = 2 (+6 dB).</summary>
    public static double GainToLinear(double knob) => Math.Clamp(knob, 0, 1) * 2;

    public DeckStatus Status()
    {
        lock (_gate)
        {
            var rate = _track?.SampleRate ?? _sampleRate;
            var grid = _grid;
            var seconds = _position / rate;
            return new DeckStatus(
                Name,
                _track?.Title,
                _loading,
                _playing,
                _scratchMode,
                TimeSpan.FromSeconds(seconds),
                _track?.Duration ?? TimeSpan.Zero,
                (Rate - 1) * 100,
                Volume,
                Pfl,
                TimeSpan.FromSeconds(_cue / rate),
                grid?.Bpm,
                EffectiveBpm,
                grid?.BeatAt(seconds),
                _analyzing,
                _leader is not null,
                Keylock,
                _leader is null && !double.IsNaN(_heldRate));
        }
    }
}
