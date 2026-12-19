using System.Windows.Input;
using Avalonia.Media;
using Avalonia.Media.Immutable;
using DjApp.Core.Audio;
using DjApp.Core.Controls;
using DjApp.Core.Engine;
using DjApp.Core.Library;

namespace DjApp.UI.ViewModels;

/// <summary>
/// Un deck en pantalla. Lee el estado del motor en cada <see cref="Tick"/> (unas 60 veces por segundo) y manda
/// a la mesa virtual lo que se pulsa con el ratón, igual que si llegara de la Party Mix.
/// </summary>
public sealed class DeckViewModel : ObservableObject
{
    /// <summary>Segundos que quedan para que la pista avise de que se acaba.</summary>
    public const double DefaultEndWarningSeconds = 30;

    private readonly DjEngine _engine;
    private readonly Deck _deck;
    private AudioTrack? _track;
    private AudioTrack? _waveformFor;
    private Task<Waveform>? _waveformTask;

    public DeckViewModel(DjEngine engine, string id)
    {
        _engine = engine;
        Id = id;
        _deck = engine.DeckFor(id);
        Name = _deck.Name;
        Palette = id == "a" ? DeckPalette.A : DeckPalette.B;
        _volume = _deck.Volume;
        _gain = _deck.Gain;
        _treble = _deck.TrebleKnob;
        _bass = _deck.BassKnob;

        PlayCommand = new RelayCommand(() => Press("play"));
        CueCommand = new RelayCommand(() => { Press("cue"); Release("cue"); });
        SyncCommand = new RelayCommand(() => _engine.ToggleSync(Id));
        KeylockCommand = new RelayCommand(() => _engine.ToggleKeylock(Id));
        HalfBpmCommand = new RelayCommand(() => Press("pad2"));
        DoubleBpmCommand = new RelayCommand(() => Press("pad3"));
        BeatHereCommand = new RelayCommand(() => Press("pad4"));
        PflCommand = new RelayCommand(() => _engine.TogglePfl(Id)); // alterna el estado del motor; el botón lo lee en cada Tick
        LoadCommand = new RelayCommand(() => _ = _engine.LoadSelectedAsync(Id));
        Pads =
        [
            new PadViewModel("1", "KEYLOCK", KeylockCommand),
            new PadViewModel("2", "BPM ÷2", HalfBpmCommand),
            new PadViewModel("3", "BPM ×2", DoubleBpmCommand),
            new PadViewModel("4", "BEAT AQUÍ", BeatHereCommand),
        ];
    }

    public string Id { get; }
    public string Name { get; }
    public DeckPalette Palette { get; }
    public IReadOnlyList<PadViewModel> Pads { get; }

    public ICommand PlayCommand { get; }
    public ICommand CueCommand { get; }
    public ICommand SyncCommand { get; }
    public ICommand KeylockCommand { get; }
    public ICommand HalfBpmCommand { get; }
    public ICommand DoubleBpmCommand { get; }
    public ICommand BeatHereCommand { get; }
    public ICommand PflCommand { get; }
    public ICommand LoadCommand { get; }

    public double EndWarningSeconds { get; set; } = DefaultEndWarningSeconds;

    // ---------- Pista ----------

    private string _title = "Sin pista";
    public string Title { get => _title; private set => Set(ref _title, value); }

    private string _artist = "";
    public string Artist { get => _artist; private set => Set(ref _artist, value); }

    private string _subtitle = "Arrastra una pista aquí o elígela y pulsa LOAD";
    /// <summary>"Artista · Género".</summary>
    public string Subtitle { get => _subtitle; private set => Set(ref _subtitle, value); }

    private string _genre = "";
    public string Genre { get => _genre; private set => Set(ref _genre, value); }

    private bool _isLoaded;
    public bool IsLoaded { get => _isLoaded; private set => Set(ref _isLoaded, value); }

    private string _status = "Vacío";
    /// <summary>Sonando, parado, cargando, calculando BPM…</summary>
    public string Status { get => _status; private set => Set(ref _status, value); }

    // ---------- Tempo ----------

    private string _bpm = "—";
    /// <summary>BPM al que suena ahora (con pitch y sync).</summary>
    public string Bpm { get => _bpm; private set => Set(ref _bpm, value); }

    private string _key = "—";
    /// <summary>Tonalidad en Camelot (8A).</summary>
    public string Key { get => _key; private set => Set(ref _key, value); }

    private string _bpmCaption = "BPM";
    /// <summary>"BPM · 8A (orig. 94.5)".</summary>
    public string BpmCaption { get => _bpmCaption; private set => Set(ref _bpmCaption, value); }

    private string _pitch = "0.0 %";
    public string Pitch { get => _pitch; private set => Set(ref _pitch, value); }

    private string _pitchRange = "";
    public string PitchRange { get => _pitchRange; private set => Set(ref _pitchRange, value); }

    private double _rate = 1;
    /// <summary>Velocidad (1 = original): la onda se estira con ella para que los beats cuadren en pantalla.</summary>
    public double Rate { get => _rate; private set => Set(ref _rate, value); }

    private BeatGrid? _grid;
    public BeatGrid? Grid { get => _grid; private set => Set(ref _grid, value); }

    private int _beatInBar = -1;
    /// <summary>En qué beat del compás va (0-3), o −1 si no hay rejilla.</summary>
    public int BeatInBar { get => _beatInBar; private set => Set(ref _beatInBar, value); }

    // ---------- Tiempo ----------

    private double _position;
    public double Position { get => _position; private set => Set(ref _position, value); }

    private double _duration;
    public double Duration { get => _duration; private set => Set(ref _duration, value); }

    private double _cuePoint;
    public double CuePoint { get => _cuePoint; private set => Set(ref _cuePoint, value); }

    private string _elapsed = "0:00";
    public string Elapsed { get => _elapsed; private set => Set(ref _elapsed, value); }

    private string _remaining = "−0:00";
    public string Remaining { get => _remaining; private set => Set(ref _remaining, value); }

    private bool _isEnding;
    /// <summary>Sonando y quedan menos de <see cref="EndWarningSeconds"/>: hay que preparar la siguiente.</summary>
    public bool IsEnding { get => _isEnding; private set => Set(ref _isEnding, value); }

    private bool _endBlink;
    /// <summary>Parpadea dos veces por segundo mientras <see cref="IsEnding"/>.</summary>
    public bool EndBlink { get => _endBlink; private set => Set(ref _endBlink, value); }

    private Waveform? _waveform;
    public Waveform? Waveform { get => _waveform; private set => Set(ref _waveform, value); }

    // ---------- Estado de los botones ----------

    private bool _isPlaying;
    public bool IsPlaying { get => _isPlaying; private set => Set(ref _isPlaying, value); }

    private bool _isSynced;
    public bool IsSynced { get => _isSynced; private set => Set(ref _isSynced, value); }

    private bool _keylock;
    public bool Keylock { get => _keylock; private set => Set(ref _keylock, value); }

    private bool _pfl;
    public bool Pfl { get => _pfl; private set => Set(ref _pfl, value); }

    private bool _isScratch;
    public bool IsScratch { get => _isScratch; private set => Set(ref _isScratch, value); }

    private string _badges = "";
    /// <summary>"SYNC · KEYLOCK": lo que está activo, en corto.</summary>
    public string Badges { get => _badges; private set => Set(ref _badges, value); }

    // ---------- Mezclador ----------

    // Se pueden mover con el ratón: mandan al motor el mismo evento que el fader o la perilla de la mesa.
    // En cada Tick se vuelven a leer del motor, así que la mesa manda en cuanto mueves el suyo.

    private double _volume;
    /// <summary>Fader de volumen del canal (0..1).</summary>
    public double Volume { get => _volume; set => Move(ref _volume, value, "volume"); }

    private double _gain = 0.5;
    public double Gain { get => _gain; set => Move(ref _gain, value, "gain"); }

    private double _treble = 0.5;
    public double Treble { get => _treble; set => Move(ref _treble, value, "treble"); }

    private double _bass = 0.5;
    public double Bass { get => _bass; set => Move(ref _bass, value, "bass"); }

    private double _level;
    /// <summary>Medidor de nivel del canal (0..1, ya en escala de dB).</summary>
    public double Level { get => _level; private set => Set(ref _level, value); }

    /// <summary>Lee el motor. <paramref name="peak"/> es el pico del canal desde la última vez.</summary>
    public void Tick(double seconds, double peak, TimeSpan clock)
    {
        var s = _deck.Status();
        var track = _deck.Track;
        if (!ReferenceEquals(track, _track))
        {
            _track = track;
            StartWaveform(track);
        }
        PickUpWaveform();

        var info = track is null ? null : _engine.Library.Find(track.Path);
        IsLoaded = track is not null;
        Title = info?.Title ?? s.Title ?? (s.IsLoading ? "Cargando…" : "Sin pista");
        Artist = info?.Artist ?? "";
        Genre = info?.Genre ?? "";
        Subtitle = track is null
            ? "Arrastra una pista aquí o elígela y pulsa LOAD"
            : string.Join(" · ", new[] { info?.Artist, info?.Genre }.Where(x => !string.IsNullOrWhiteSpace(x)));

        var key = _engine.KeyOf(Id);
        Key = key?.Camelot ?? "—";
        Bpm = Format.Bpm(s.EffectiveBpm);
        var rate = 1 + s.PitchPercent / 100;
        Rate = rate;
        var caption = "BPM" + (key is { } k ? $" · {k.Camelot}" : "");
        if (s.Bpm is { } orig && Math.Abs(rate - 1) > 0.0005) caption += $" (orig. {Format.Bpm(orig)})";
        if (s.IsAnalyzing) caption = "calculando BPM…";
        else if (track is not null && s.Bpm is null) caption = "sin BPM";
        BpmCaption = caption;
        Pitch = Format.Pitch(s.PitchPercent);
        PitchRange = s.PitchHeld ? "pitch retenido" : $"pitch ±{_deck.PitchRange * 100:0}";
        Grid = _deck.Grid;
        BeatInBar = s.Beat is { } b ? (int)(((Math.Floor(b) % 4) + 4) % 4) : -1;

        Position = s.Position.TotalSeconds;
        Duration = s.Duration.TotalSeconds;
        CuePoint = s.CuePoint.TotalSeconds;
        Elapsed = Format.Time(s.Position);
        var left = s.Duration - s.Position;
        // El tiempo que queda pasa más rápido o más lento con el pitch.
        var leftReal = TimeSpan.FromSeconds(Math.Max(0, left.TotalSeconds) / Math.Max(0.01, rate));
        Remaining = Format.Remaining(leftReal);
        IsEnding = s.IsPlaying && s.Duration > TimeSpan.Zero && leftReal.TotalSeconds <= EndWarningSeconds;
        EndBlink = IsEnding && (long)(clock.TotalSeconds * 4) % 2 == 0;

        IsPlaying = s.IsPlaying;
        IsSynced = s.IsSynced;
        Keylock = s.Keylock;
        Pfl = s.Pfl;
        IsScratch = s.IsScratchMode;
        Badges = string.Join(" · ", new[] { s.IsSynced ? "SYNC" : null, s.Keylock ? "KEYLOCK" : null, s.IsScratchMode ? "SCRATCH" : null }.OfType<string>());
        Status = s.IsLoading ? "Cargando…" : track is null ? "Vacío" : s.IsAnalyzing ? "Calculando BPM…" : s.IsPlaying ? "Sonando" : "Parado";
        Pads[0].IsOn = s.Keylock;

        Set(ref _volume, _deck.Volume, nameof(Volume));
        Set(ref _gain, _deck.Gain, nameof(Gain));
        Set(ref _treble, _deck.TrebleKnob, nameof(Treble));
        Set(ref _bass, _deck.BassKnob, nameof(Bass));
        Level = MeterMath.Smooth(Level, peak, seconds);
    }

    private void StartWaveform(AudioTrack? track)
    {
        if (track is null)
        {
            _waveformTask = null;
            _waveformFor = null;
            Waveform = null;
            return;
        }
        _waveformFor = track;
        _waveformTask = Task.Run(() => Waveform.From(track));
    }

    private void PickUpWaveform()
    {
        if (_waveformTask is not { IsCompleted: true } task) return;
        _waveformTask = null;
        if (task.IsCompletedSuccessfully && ReferenceEquals(_waveformFor, _track)) Waveform = task.Result;
    }

    /// <summary>Espera a que termine la onda (para pruebas).</summary>
    public Task WaveformReady => _waveformTask ?? Task.CompletedTask;

    /// <summary>
    /// Suelta pistas sobre el deck (desde la biblioteca o desde el Explorador): carga la primera de audio.
    /// Devuelve si se cargó.
    /// </summary>
    public Task<bool> DropAsync(IEnumerable<string> paths)
    {
        var list = paths.Where(p => !string.IsNullOrWhiteSpace(p)).ToList();
        if (list.Count == 0) return Task.FromResult(false);
        var path = list.FirstOrDefault(TrackLibrary.IsAudioFile) ?? list[0];
        return _engine.LoadFileAsync(Id, path);
    }

    /// <summary>Muestra un aviso en la línea de abajo.</summary>
    public void Report(string message) => _engine.Report(message);

    /// <summary>¿Se puede soltar aquí ahora? (un deck que suena no se pisa).</summary>
    public bool AcceptsDrop => !_deck.IsPlaying;

    private void Press(string control) => _engine.Handle(ControlEvent.Button($"deck.{Id}.{control}", true));
    private void Move(ref double field, double value, string control, [System.Runtime.CompilerServices.CallerMemberName] string? name = null)
    {
        value = Math.Clamp(value, 0, 1);
        Set(ref field, value, name);
        _engine.Handle(ControlEvent.Fader($"deck.{Id}.{control}", value)); // siempre: el motor puede ir por delante de lo último leído
    }

    private void Release(string control) => _engine.Handle(ControlEvent.Button($"deck.{Id}.{control}", false));
}

/// <summary>Un pad de la mesa, con lo que hace ahora.</summary>
public sealed class PadViewModel(string number, string label, ICommand command) : ObservableObject
{
    public string Number { get; } = number;
    public string Label { get; } = label;
    public ICommand Command { get; } = command;

    private bool _isOn;
    public bool IsOn { get => _isOn; set => Set(ref _isOn, value); }
}

/// <summary>Colores de cada deck: A azul, B naranja.</summary>
public sealed class DeckPalette(Color accent, Color dim, Color text, Color surface)
{
    public static DeckPalette A { get; } = new(Color.Parse("#3AA8FF"), Color.Parse("#2A6E9E"), Color.Parse("#8CCBFF"), Color.Parse("#13293A"));
    public static DeckPalette B { get; } = new(Color.Parse("#FF8A3D"), Color.Parse("#A05A2A"), Color.Parse("#FFB988"), Color.Parse("#3A2312"));

    public Color Accent { get; } = accent;
    public Color Dim { get; } = dim;
    public Color Text { get; } = text;
    public Color Surface { get; } = surface;

    public IBrush AccentBrush { get; } = new ImmutableSolidColorBrush(accent);
    public IBrush DimBrush { get; } = new ImmutableSolidColorBrush(dim);
    public IBrush TextBrush { get; } = new ImmutableSolidColorBrush(text);
    public IBrush SurfaceBrush { get; } = new ImmutableSolidColorBrush(surface);
}
