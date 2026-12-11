using DjApp.Core.Audio;
using DjApp.Core.Controls;
using DjApp.Core.Library;

namespace DjApp.Core.Engine;

/// <summary>
/// El cerebro de la app: recibe lo que haces en la mesa, lo aplica a los decks y al mezclador,
/// carga pistas de la biblioteca y mantiene encendidos los LEDs que tocan.
/// </summary>
public sealed class DjEngine : IDisposable
{
    private readonly ControllerService? _controller;
    private readonly ITrackDecoder _decoder;
    private readonly Dictionary<string, bool> _leds = new(StringComparer.Ordinal);
    private readonly Dictionary<string, CancellationTokenSource> _loads = new(StringComparer.Ordinal);
    private readonly object _gate = new();

    public DjEngine(Mixer mixer, TrackLibrary library, ITrackDecoder decoder, ControllerService? controller = null)
    {
        Mixer = mixer;
        Library = library;
        _decoder = decoder;
        _controller = controller;
        if (_controller is not null) _controller.ControlChanged += Handle;
    }

    public Mixer Mixer { get; }
    public TrackLibrary Library { get; }

    /// <summary>Último aviso para mostrar en pantalla (pista cargada, error al decodificar…).</summary>
    public string? Notice { get; private set; }

    public event Action<string>? NoticeChanged;

    public Deck DeckFor(string id) => id == "a" ? Mixer.DeckA : Mixer.DeckB;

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
            case "play" when e.Pressed: deck.PlayPause(); break;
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
            Notify($"Deck {deck.Name}: {track.Title} ({track.Duration:m\\:ss})");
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
