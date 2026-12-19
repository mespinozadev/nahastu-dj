using DjApp.Core.Audio;
using DjApp.Core.Controls;
using DjApp.Core.Library;

namespace DjApp.Core.Engine;

/// <summary>
/// El cerebro de la app: recibe lo que haces en la mesa, lo aplica a los decks y al mezclador,
/// carga pistas de la biblioteca, calcula su BPM y mantiene encendidos los LEDs que tocan.
///
/// Fase 4 en la mesa:
/// SYNC (pulsar y soltar) = activar o quitar el sync con el otro deck ·
/// mantener SYNC y girar el jog = mover la rejilla de beats ·
/// pad 1 = keylock · pad 2 = BPM ÷2 · pad 3 = BPM ×2 · pad 4 = poner un beat aquí.
/// </summary>
public sealed class DjEngine : IDisposable
{
    /// <summary>Cuánto mueve la rejilla cada paso del jog con SYNC pulsado.</summary>
    public const double GridSecondsPerTick = 0.002;

    private readonly ControllerService? _controller;
    private readonly ITrackDecoder _decoder;
    private readonly Func<AudioTrack, CancellationToken, BeatGrid?> _analyzer;
    private readonly Dictionary<string, bool> _syncHeld = new(StringComparer.Ordinal);
    private readonly Dictionary<string, bool> _gridEdited = new(StringComparer.Ordinal);
    private readonly Dictionary<string, bool> _leds = new(StringComparer.Ordinal);
    private readonly Dictionary<string, CancellationTokenSource> _loads = new(StringComparer.Ordinal);
    private readonly object _gate = new();

    /// <param name="analyzer">Calcula la rejilla de una pista; por defecto <see cref="BeatDetector"/>.</param>
    public DjEngine(Mixer mixer, TrackLibrary library, ITrackDecoder decoder, ControllerService? controller = null,
        Func<AudioTrack, CancellationToken, BeatGrid?>? analyzer = null)
    {
        Mixer = mixer;
        Library = library;
        _decoder = decoder;
        _analyzer = analyzer ?? ((track, ct) => BeatDetector.Detect(track, MinBpm, ct));
        _controller = controller;
        if (_controller is not null) _controller.ControlChanged += Handle;
    }

    public Mixer Mixer { get; }
    public TrackLibrary Library { get; }

    /// <summary>BPM más bajo que se muestra; el más alto es el doble (80 → 80-160; una salsa a 180 sale a 90).</summary>
    public double MinBpm { get; set; } = BeatDetector.DefaultMinBpm;

    /// <summary>Último aviso para mostrar en pantalla (pista cargada, error al decodificar…).</summary>
    public string? Notice { get; private set; }

    public event Action<string>? NoticeChanged;

    public Deck DeckFor(string id) => id == "a" ? Mixer.DeckA : Mixer.DeckB;

    private static string Other(string id) => id == "a" ? "b" : "a";

    public void Handle(ControlEvent e)
    {
        var parts = e.ControlId.Split('.');
        if (parts is ["deck", var d, ..] && d is "a" or "b")
        {
            HandleDeck(d, string.Join('.', parts[2..]), e);
            return;
        }

        switch (e.ControlId)
        {
            case "mixer.crossfader": Mixer.Crossfader = e.Value; break;
            case "master.gain": Mixer.MasterGain = e.Value; break;
            case "master.head_gain": Mixer.HeadGain = e.Value; break;
            case "master.head_mix": Mixer.HeadMix = e.Value; break;
            case "browse.encoder": Library.Move(Math.Sign(e.Delta)); break;
        }
    }

    private void HandleDeck(string id, string control, ControlEvent e)
    {
        var deck = DeckFor(id);
        switch (control)
        {
            case "play" when e.Pressed:
                if (!deck.IsPlaying) deck.RequestAlign(); // en sync, arranca ya cuadrado con el otro deck
                deck.PlayPause();
                break;
            case "sync" when e.Pressed:
                _syncHeld[id] = true;
                _gridEdited[id] = false;
                break;
            case "sync":
                if (_syncHeld.Remove(id) && !_gridEdited.GetValueOrDefault(id)) ToggleSync(id);
                break;
            case "jog" when _syncHeld.GetValueOrDefault(id):
                if (deck.Grid is null) break;
                deck.ShiftGrid(e.Delta * GridSecondsPerTick);
                _gridEdited[id] = true;
                Notify($"Deck {deck.Name}: rejilla movida a {deck.Grid!.Anchor * 1000:0} ms");
                break;
            case "pad1" when e.Pressed: ToggleKeylock(id); break;
            case "pad2" when e.Pressed: ScaleBpm(id, 0.5); break;
            case "pad3" when e.Pressed: ScaleBpm(id, 2); break;
            case "pad4" when e.Pressed:
                deck.SetBeatHere();
                if (deck.Grid is not null) Notify($"Deck {deck.Name}: beat puesto en {deck.PositionSeconds:0.00} s");
                break;
            case "cue" when e.Pressed: deck.CuePressed(); break;
            case "cue": deck.CueReleased(); break;
            case "pfl" when e.Pressed: deck.Pfl = !deck.Pfl; break;
            case "scratch" when e.Pressed: deck.ToggleScratchMode(); break;
            case "load" when e.Pressed: _ = LoadSelectedAsync(id); break;
            case "jog": deck.Jog(e.Delta); break;
            case "pitch": deck.SetPitchFader(e.Value); break;
            case "volume": deck.Volume = e.Value; break;
            case "gain": deck.Gain = e.Value; break;
            case "treble": deck.TrebleKnob = e.Value; break;
            case "bass": deck.BassKnob = e.Value; break;
        }
        RefreshLeds();
    }

    /// <summary>
    /// Pulsar SYNC: el deck iguala el tempo del otro y cuadra el beat con él; la velocidad lo sigue mientras
    /// dure el sync. Pulsarlo otra vez (o mover el pitch) lo quita.
    /// </summary>
    public void ToggleSync(string id)
    {
        var deck = DeckFor(id);
        var other = DeckFor(Other(id));
        if (deck.IsSynced)
        {
            deck.Unsync();
            Notify($"Deck {deck.Name}: sync quitado. El pitch queda fijo hasta que el fader llegue a él.");
            return;
        }
        if (deck.Grid is null)
        {
            Notify(deck.IsAnalyzing ? $"Deck {deck.Name}: aún calculando el BPM…" : $"Deck {deck.Name} no tiene BPM: no se puede sincronizar.");
            return;
        }
        if (other.Grid is null)
        {
            Notify($"Deck {other.Name} no tiene BPM: carga una pista con ritmo para sincronizar.");
            return;
        }
        if (ReferenceEquals(other.Leader, deck)) other.Unsync(); // el que te seguía pasa a mandar
        deck.SyncTo(other);
        Notify($"Deck {deck.Name} en sync con {other.Name}: {other.EffectiveBpm:0.0} BPM");
        RefreshLeds();
    }

    public void ToggleKeylock(string id)
    {
        var deck = DeckFor(id);
        deck.Keylock = !deck.Keylock;
        Notify(deck.Keylock ? $"Deck {deck.Name}: keylock activado (el tono no cambia con el pitch)" :
            $"Deck {deck.Name}: keylock desactivado");
    }

    private void ScaleBpm(string id, double factor)
    {
        var deck = DeckFor(id);
        deck.ScaleBpm(factor);
        if (deck.Grid is { } g) Notify($"Deck {deck.Name}: BPM corregido a {g.Bpm:0.00}");
    }

    /// <summary>Carga en el deck la pista seleccionada en la biblioteca. Si el deck está sonando, no hace nada.</summary>
    public async Task LoadSelectedAsync(string deckId)
    {
        var path = Library.Selected;
        if (path is null)
        {
            Notify("La biblioteca está vacía: revisa la carpeta de música.");
            return;
        }
        await LoadAsync(deckId, path);
    }

    public async Task LoadAsync(string deckId, string path)
    {
        var deck = DeckFor(deckId);
        if (deck.IsPlaying)
        {
            Notify($"Deck {deck.Name} está sonando: páralo antes de cargar otra pista.");
            return;
        }

        CancellationTokenSource cts;
        lock (_gate)
        {
            if (_loads.Remove(deckId, out var previous)) previous.Cancel();
            cts = new CancellationTokenSource();
            _loads[deckId] = cts;
        }

        deck.IsLoading = true;
        Notify($"Cargando en deck {deck.Name}: {TrackLibrary.TitleOf(path)}…");
        try
        {
            var track = await _decoder.DecodeAsync(path, Mixer.SampleRate, cts.Token).ConfigureAwait(false);
            if (cts.IsCancellationRequested) return;
            deck.Load(track);
            deck.IsLoading = false;
            Notify($"Deck {deck.Name}: {track.Title} ({track.Duration:m\\:ss}) · calculando BPM…");
            await AnalyzeAsync(deck, track, cts.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex)
        {
            Notify($"No se pudo cargar {TrackLibrary.TitleOf(path)}: {ex.Message}");
        }
        finally
        {
            lock (_gate)
            {
                if (_loads.TryGetValue(deckId, out var current) && current == cts) _loads.Remove(deckId);
            }
            if (!cts.IsCancellationRequested) deck.IsLoading = false;
            cts.Dispose();
            RefreshLeds();
        }
    }

    private async Task AnalyzeAsync(Deck deck, AudioTrack track, CancellationToken ct)
    {
        deck.IsAnalyzing = true;
        try
        {
            var grid = await Task.Run(() => _analyzer(track, ct), ct).ConfigureAwait(false);
            if (ct.IsCancellationRequested || !ReferenceEquals(deck.Track, track)) return;
            deck.SetGrid(grid);
            Notify(grid is null
                ? $"Deck {deck.Name}: {track.Title} · sin BPM claro (sin sync en esta pista)"
                : $"Deck {deck.Name}: {track.Title} · {grid.Bpm:0.00} BPM");
        }
        finally
        {
            if (ReferenceEquals(deck.Track, track)) deck.IsAnalyzing = false;
        }
    }

    /// <summary>Pone los LEDs según el estado. Llamarlo también de vez en cuando (la pista puede acabar sola).</summary>
    public void RefreshLeds()
    {
        if (_controller is null) return;
        foreach (var id in new[] { "a", "b" })
        {
            var deck = DeckFor(id);
            var status = deck.Status();
            SetLed($"deck.{id}.play", status.IsPlaying);
            SetLed($"deck.{id}.cue", status.Title is not null && !status.IsPlaying);
            SetLed($"deck.{id}.pfl", status.Pfl);
            SetLed($"deck.{id}.scratch", status.IsScratchMode);
            SetLed($"deck.{id}.sync", status.IsSynced);
            SetLed($"deck.{id}.pad1", status.Keylock);
        }
    }

    private void SetLed(string id, bool on)
    {
        lock (_gate)
        {
            if (_leds.TryGetValue(id, out var current) && current == on) return;
            _leds[id] = on;
        }
        _controller!.SetLed(id, on);
    }

    private void Notify(string message)
    {
        Notice = message;
        NoticeChanged?.Invoke(message);
    }

    public void Dispose()
    {
        if (_controller is not null)
        {
            _controller.ControlChanged -= Handle;
            _controller.AllLedsOff();
        }
        lock (_gate)
        {
            foreach (var cts in _loads.Values) cts.Cancel();
            _loads.Clear();
        }
    }
}
