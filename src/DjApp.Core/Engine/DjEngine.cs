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
///
/// Fase 5 (biblioteca): girar el encoder = elegir pista · pulsarlo = cambiar de vista (biblioteca, siguientes,
/// sugeridas, crates) · mantenerlo pulsado y girar = saltar de 10 en 10 · LOAD en un deck parado = cargar ·
/// LOAD en un deck que suena = mandar la pista a "siguientes". El BPM, la rejilla, la tonalidad y el cue se
/// guardan en la biblioteca: la segunda vez que cargas una pista no se vuelve a analizar.
/// </summary>
public sealed class DjEngine : IDisposable
{
    /// <summary>Cuánto mueve la rejilla cada paso del jog con SYNC pulsado.</summary>
    public const double GridSecondsPerTick = 0.002;

    private readonly ControllerService? _controller;
    private readonly ITrackDecoder _decoder;
    private readonly Func<AudioTrack, CancellationToken, BeatGrid?> _analyzer;
    private readonly Func<AudioTrack, CancellationToken, MusicalKey?> _keyAnalyzer;
    private readonly Dictionary<string, bool> _playCounted = new(StringComparer.Ordinal);
    private bool _browseHeld;
    private bool _browseTurned;
    private string? _lastPlayed;
    private readonly Dictionary<string, bool> _syncHeld = new(StringComparer.Ordinal);
    private readonly Dictionary<string, bool> _gridEdited = new(StringComparer.Ordinal);
    private readonly Dictionary<string, bool> _leds = new(StringComparer.Ordinal);
    private readonly Dictionary<string, CancellationTokenSource> _loads = new(StringComparer.Ordinal);
    private readonly object _gate = new();

    /// <param name="analyzer">Calcula la rejilla de una pista; por defecto <see cref="BeatDetector"/>.</param>
    /// <param name="keyAnalyzer">Calcula la tonalidad; por defecto <see cref="KeyDetector"/>.</param>
    public DjEngine(Mixer mixer, TrackLibrary library, ITrackDecoder decoder, ControllerService? controller = null,
        Func<AudioTrack, CancellationToken, BeatGrid?>? analyzer = null,
        Func<AudioTrack, CancellationToken, MusicalKey?>? keyAnalyzer = null)
    {
        Mixer = mixer;
        Library = library;
        Library.ReferenceProvider = SuggestionReference;
        _decoder = decoder;
        _analyzer = analyzer ?? ((track, ct) => BeatDetector.Detect(track, MinBpm, ct));
        _keyAnalyzer = keyAnalyzer ?? KeyDetector.Detect;
        _controller = controller;
        if (_controller is not null) _controller.ControlChanged += Handle;
    }

    public Mixer Mixer { get; }
    public TrackLibrary Library { get; }

    /// <summary>Lee las etiquetas de los archivos que llegan de fuera de la biblioteca (arrastrados al deck).</summary>
    public ITagReader? TagReader { get; set; }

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
            case "browse.encoder":
                Library.Move(Math.Sign(e.Delta) * (_browseHeld ? 10 : 1));
                _browseTurned |= _browseHeld;
                break;
            case "browse.push" when e.Pressed:
                _browseHeld = true;
                _browseTurned = false;
                break;
            case "browse.push":
                if (_browseHeld && !_browseTurned) Notify($"Vista: {Library.NextView().Label}");
                _browseHeld = false;
                break;
        }
    }

    private void HandleDeck(string id, string control, ControlEvent e)
    {
        var deck = DeckFor(id);
        switch (control)
        {
            case "play" when e.Pressed:
                var starting = !deck.IsPlaying;
                if (starting) deck.RequestAlign(); // en sync, arranca ya cuadrado con el otro deck
                deck.PlayPause();
                if (starting && deck.IsPlaying) Started(id, deck);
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
                SaveGrid(deck);
                Notify($"Deck {deck.Name}: rejilla movida a {deck.Grid!.Anchor * 1000:0} ms");
                break;
            case "pad1" when e.Pressed: ToggleKeylock(id); break;
            case "pad2" when e.Pressed: ScaleBpm(id, 0.5); break;
            case "pad3" when e.Pressed: ScaleBpm(id, 2); break;
            case "pad4" when e.Pressed:
                deck.SetBeatHere();
                SaveGrid(deck);
                if (deck.Grid is not null) Notify($"Deck {deck.Name}: beat puesto en {deck.PositionSeconds:0.00} s");
                break;
            case "cue" when e.Pressed:
                var cueBefore = deck.CueSeconds;
                deck.CuePressed();
                if (deck.Track is { } cued && Math.Abs(deck.CueSeconds - cueBefore) > 1e-6) Library.SaveCue(cued.Path, deck.CueSeconds);
                break;
            case "cue": deck.CueReleased(); break;
            // El PFL de la Party Mix es un interruptor que se queda enclavado: manda note on al encenderse y note off
            // al apagarse (Mixxx lo mapea igual). Por eso el mensaje dice el estado, no "alterna": si lo tratáramos
            // como pulsación, el botón y los cascos se desfasarían. El botón de la pantalla usa TogglePfl.
            case "pfl": deck.Pfl = e.Pressed; break;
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

    /// <summary>Botón PFL de la pantalla: alterna el estado real del deck (la única fuente de verdad).</summary>
    public void TogglePfl(string id) => SetPfl(id, !DeckFor(id).Pfl);

    public void SetPfl(string id, bool on)
    {
        DeckFor(id).Pfl = on;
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
        SaveGrid(deck);
        if (deck.Grid is { } g) Notify($"Deck {deck.Name}: BPM corregido a {g.Bpm:0.00}");
    }

    private void SaveGrid(Deck deck)
    {
        if (deck.Track is { } track && deck.Grid is { } grid) Library.SaveGrid(track.Path, grid);
    }

    /// <summary>El deck empezó a sonar: cuenta la reproducción (una vez por carga) y actualiza las sugerencias.</summary>
    private void Started(string id, Deck deck)
    {
        _lastPlayed = id;
        if (deck.Track is { } track && !_playCounted.GetValueOrDefault(id))
        {
            _playCounted[id] = true;
            Library.MarkPlayed(track.Path);
        }
        Library.RefreshSuggestions();
    }

    /// <summary>
    /// Con qué comparar las sugerencias: el deck que se oye (si suenan los dos, el que más se oye según volumen
    /// y crossfader); si no suena ninguno, el último que sonó o el que tenga pista.
    /// </summary>
    public SuggestionReference? SuggestionReference()
    {
        var a = Mixer.DeckA;
        var b = Mixer.DeckB;
        Deck? pick = (a.IsPlaying, b.IsPlaying) switch
        {
            (true, false) => a,
            (false, true) => b,
            (true, true) => a.Volume * (1 - Mixer.Crossfader) >= b.Volume * Mixer.Crossfader ? a : b,
            _ => _lastPlayed is { } last && DeckFor(last).IsLoaded ? DeckFor(last) : a.IsLoaded ? a : b.IsLoaded ? b : null
        };
        if (pick?.Track is not { } track) return null;
        var info = Library.Find(track.Path);
        return new SuggestionReference(track.Path, pick.EffectiveBpm ?? info?.Bpm, info?.Key);
    }

    /// <summary>Tonalidad de la pista cargada en el deck, si se conoce.</summary>
    public MusicalKey? KeyOf(string deckId) => DeckFor(deckId).Track is { } t ? Library.Find(t.Path)?.Key : null;

    /// <summary>
    /// Carga en el deck la pista seleccionada en la biblioteca. Si el deck está sonando, la manda a "siguientes"
    /// para no cortar la música.
    /// </summary>
    public async Task LoadSelectedAsync(string deckId)
    {
        var path = Library.Selected;
        if (path is null)
        {
            Notify(Library.TotalCount == 0 ? "La biblioteca está vacía: revisa la carpeta de música." : "No hay ninguna pista en esta vista.");
            return;
        }
        var deck = DeckFor(deckId);
        if (deck.IsPlaying)
        {
            var title = Library.Find(path)?.Title ?? TrackLibrary.TitleOf(path);
            Notify(Library.Enqueue(path)
                ? $"Deck {deck.Name} está sonando: «{title}» va a Siguientes ({Library.Queue.Count})."
                : $"Deck {deck.Name} está sonando y «{title}» ya está en Siguientes.");
            return;
        }
        await LoadAsync(deckId, path);
    }

    /// <summary>
    /// Carga un archivo soltado sobre el deck (arrastrado desde la biblioteca o desde el Explorador). Si viene de
    /// fuera de la biblioteca, se añade con sus etiquetas para que su BPM, tonalidad y cue también se guarden.
    /// Como con LOAD, un deck que está sonando no se pisa.
    /// </summary>
    public async Task<bool> LoadFileAsync(string deckId, string path)
    {
        if (!TrackLibrary.IsAudioFile(path))
        {
            Notify($"«{Path.GetFileName(path)}» no es un archivo de audio (MP3, WAV, FLAC, M4A…).");
            return false;
        }
        var deck = DeckFor(deckId);
        if (deck.IsPlaying)
        {
            Notify($"Deck {deck.Name} está sonando: páralo antes de soltar otra pista.");
            return false;
        }
        if (Library.Find(path) is null)
        {
            TrackTags? tags = null;
            if (TagReader is { } reader)
            {
                try
                {
                    tags = reader.Read(path);
                }
                catch (Exception)
                {
                    // sin etiquetas: el título sale del nombre del archivo
                }
            }
            var file = new FileInfo(path);
            Library.Update(path, t =>
            {
                var added = file.Exists ? t with { FileSize = file.Length, Modified = file.LastWriteTimeUtc } : t;
                return tags is null ? added : added.WithTags(tags);
            });
        }
        Library.Select(path);
        await LoadAsync(deckId, path).ConfigureAwait(false);
        return deck.Track?.Path == path;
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

        var info = Library.Find(path);
        var title = info?.Title ?? TrackLibrary.TitleOf(path);
        deck.IsLoading = true;
        Notify($"Cargando en deck {deck.Name}: {title}…");
        try
        {
            var track = await _decoder.DecodeAsync(path, Mixer.SampleRate, cts.Token).ConfigureAwait(false);
            if (cts.IsCancellationRequested) return;
            deck.Load(track);
            _playCounted[deckId] = false;
            if (info?.CuePoint is > 0 and var cue) deck.SetCue(cue);
            deck.IsLoading = false;
            Library.Dequeue(path); // ya no está "por pinchar"
            if (info?.Grid is { } saved)
            {
                deck.SetGrid(saved);
                Notify($"Deck {deck.Name}: {title} ({track.Duration:m\\:ss}) · {saved.Bpm:0.00} BPM (guardado)");
            }
            else
            {
                Notify($"Deck {deck.Name}: {title} ({track.Duration:m\\:ss}) · calculando BPM…");
            }
            Library.RefreshSuggestions();
            await AnalyzeAsync(deck, track, info, cts.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex)
        {
            // La pista que había sigue en el deck (Load solo se llama si la decodificación fue bien).
            var keeps = deck.Track is { } current ? $" Sigue cargada «{current.Title}»." : "";
            Notify($"Deck {deck.Name}: no se pudo cargar «{title}». {ex.Message}{keeps}");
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

    /// <summary>
    /// Calcula lo que falte (rejilla y tonalidad) y lo guarda en la biblioteca. Lo que ya estaba guardado
    /// no se recalcula.
    /// </summary>
    private async Task AnalyzeAsync(Deck deck, AudioTrack track, TrackInfo? info, CancellationToken ct)
    {
        var title = info?.Title ?? track.Title;
        var grid = info?.Grid;
        if (grid is null)
        {
            deck.IsAnalyzing = true;
            try
            {
                grid = await Task.Run(() => _analyzer(track, ct), ct).ConfigureAwait(false);
                if (ct.IsCancellationRequested || !ReferenceEquals(deck.Track, track)) return;
                deck.SetGrid(grid);
                Notify(grid is null
                    ? $"Deck {deck.Name}: {title} · sin BPM claro (sin sync en esta pista)"
                    : $"Deck {deck.Name}: {title} · {grid.Bpm:0.00} BPM");
            }
            finally
            {
                if (ReferenceEquals(deck.Track, track)) deck.IsAnalyzing = false;
            }
        }

        MusicalKey? key = null;
        if (info?.Key is null)
        {
            key = await Task.Run(() => _keyAnalyzer(track, ct), ct).ConfigureAwait(false);
            if (ct.IsCancellationRequested) return;
        }

        if (info?.Grid is null || key is not null)
        {
            Library.SaveAnalysis(info?.Path ?? track.Path, grid, key);
            Library.RefreshSuggestions();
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

    /// <summary>Muestra un aviso en pantalla (por ejemplo, algo que se soltó sobre un deck y no se reconoce).</summary>
    public void Report(string message) => Notify(message);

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
