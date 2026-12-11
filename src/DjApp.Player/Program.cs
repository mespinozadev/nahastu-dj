using System.Runtime.Versioning;
using System.Text;
using DjApp.Audio;
using DjApp.Core.Audio;
using DjApp.Core.Controls;
using DjApp.Core.Engine;
using DjApp.Core.Library;
using DjApp.Library;
using DjApp.Midi.WinMm;

namespace DjApp.Player;

/// <summary>
/// Pinchar de verdad: dos decks que suenan, controlados desde la Party Mix, con BPM, sync y keylock (fase 4)
/// y la biblioteca musical con búsqueda, crates, cola de "siguientes" y sugerencias (fase 5).
/// La pantalla es de consola por ahora; la interfaz con formas de onda llega en la fase 6.
/// </summary>
public static class Program
{
    public static int Main(string[] args)
    {
        Console.OutputEncoding = Encoding.UTF8;
        if (!OperatingSystem.IsWindows())
        {
            Console.Error.WriteLine("DjApp usa el audio y el MIDI de Windows. Ejecútala en Windows.");
            return 1;
        }

        var options = Options.Parse(args);
        if (options.ShowHelp)
        {
            Console.WriteLine(Options.Help);
            return 0;
        }

        try
        {
            return options.ListDevices ? Player.ListDevices() : Player.Run(options);
        }
        catch (Exception ex)
        {
            Console.ResetColor();
            Console.CursorVisible = true;
            Console.Error.WriteLine($"\nError: {ex.Message}");
            return 1;
        }
    }
}

internal sealed record Options(
    IReadOnlyList<string> MusicFolders,
    string? DbPath,
    string AudioDevice,
    string? MidiDevice,
    string? MapPath,
    double PitchRange,
    bool InvertPitch,
    int LatencyMs,
    bool Keylock,
    double MinBpm,
    bool ListDevices,
    bool ShowHelp)
{
    public const string Help = """
        DjApp — dos decks controlados con la Party Mix, con BPM, sync y keylock

          dotnet run --project src/DjApp.Player -- [opciones]

          --music "carpeta"      Carpeta con tus MP3 (por defecto, tu carpeta Música). Se puede repetir
                                 para usar varias carpetas
          --db archivo.db        Base de datos de la biblioteca (por defecto %LOCALAPPDATA%\Nahastu\biblioteca.db);
                                 --db no = no guardar nada (como en la fase 4)
          --audio "texto"        Parte del nombre de la tarjeta de audio (por defecto "Party Mix";
                                 si no la encuentra, usa la salida por defecto de Windows)
          --midi "texto"         Parte del nombre MIDI de la mesa (por defecto "Party Mix")
          --map archivo.json     Mapeo propio hecho con MidiLab learn (por defecto, el de fábrica)
          --pitch-range 8        Rango del pitch en % (8, 16, 50…)
          --invert-pitch         Invierte el sentido del fader de pitch
          --latency 30           Latencia de audio en ms (más bajo = más rápido, más riesgo de cortes)
          --keylock              Arranca con el keylock puesto en los dos decks (el pitch no cambia el tono)
          --bpm-min 80           BPM más bajo que se muestra; el más alto es el doble (80 → 80-160)
          --devices              Lista tarjetas de audio y dispositivos MIDI y sale

        Biblioteca: gira el encoder para elegir · púlsalo para cambiar de vista (biblioteca, siguientes,
        sugeridas, crates) · mantenlo pulsado y gira para saltar de 10 en 10 · LOAD carga en el deck;
        si el deck está sonando, la pista va a "siguientes".

        En la mesa: SYNC = sincronizar con el otro deck (otra vez = quitar) · mantener SYNC y girar el jog =
        mover la rejilla · pad 1 = keylock · pad 2 = BPM ÷2 · pad 3 = BPM ×2 · pad 4 = poner un beat aquí.

        Cierra Serato antes: Windows solo deja que un programa use la mesa a la vez.
        """;

    public static Options Parse(string[] args)
    {
        string? Value(string name)
        {
            var i = Array.IndexOf(args, name);
            return i >= 0 && i + 1 < args.Length ? args[i + 1] : null;
        }

        var music = args.Select((a, i) => (a, i)).Where(x => x.a == "--music" && x.i + 1 < args.Length).Select(x => args[x.i + 1]).ToList();
        if (music.Count == 0) music.Add(Environment.GetFolderPath(Environment.SpecialFolder.MyMusic));

        return new Options(
            music,
            Value("--db"),
            Value("--audio") ?? PartyMixDefaults.DeviceMatch,
            Value("--midi"),
            Value("--map"),
            double.TryParse(Value("--pitch-range"), out var range) ? range / 100 : 0.08,
            args.Contains("--invert-pitch"),
            int.TryParse(Value("--latency"), out var latency) ? Math.Clamp(latency, 5, 200) : 30,
            args.Contains("--keylock"),
            double.TryParse(Value("--bpm-min"), System.Globalization.CultureInfo.InvariantCulture, out var minBpm) ? Math.Clamp(minBpm, 40, 150) : BeatDetector.DefaultMinBpm,
            args.Contains("--devices"),
            args.Contains("--help") || args.Contains("-h"));
    }
}

[SupportedOSPlatform("windows")]
internal static class Player
{
    public static int ListDevices()
    {
        Console.WriteLine("Tarjetas de audio:");
        foreach (var d in WasapiAudioOutput.RenderDevices()) Console.WriteLine($"  {d}");
        Console.WriteLine("Entradas MIDI:");
        foreach (var d in WinMmDevices.Inputs()) Console.WriteLine($"  {d.Name}");
        Console.WriteLine("Salidas MIDI:");
        foreach (var d in WinMmDevices.Outputs()) Console.WriteLine($"  {d.Name}");
        return 0;
    }

    public static int Run(Options options)
    {
        var mapping = options.MapPath is { } path && File.Exists(path)
            ? ControllerMapping.Load(path)
            : PartyMixDefaults.Mapping;

        using var store = options.DbPath is "no" or "none" ? null : OpenStore(options.DbPath ?? SqliteTrackStore.DefaultPath);
        using var library = new TrackLibrary(store, options.MusicFolders);
        var scan = new LibraryScan(library, options.MusicFolders);

        using var output = new WasapiAudioOutput(options.AudioDevice, options.LatencyMs);
        var mixer = new Mixer(output.SampleRate, rate => new SoundTouchStretcher(rate));
        foreach (var deck in new[] { mixer.DeckA, mixer.DeckB })
        {
            deck.PitchRange = options.PitchRange;
            deck.InvertPitch = options.InvertPitch;
            deck.Keylock = options.Keylock;
        }

        using var midi = new WinMmMidiTransport(options.MidiDevice ?? mapping.DeviceMatch);
        using var controller = new ControllerService(midi, mapping);
        using var engine = new DjEngine(mixer, library, new NAudioTrackDecoder(), controller) { MinBpm = options.MinBpm };

        output.Start(mixer);
        controller.Start();
        scan.Start();

        var keyboard = new Keyboard(engine);
        var screen = new Screen(engine, output, midi, mapping, scan, keyboard, store);
        Console.CursorVisible = false;
        Console.Clear();
        try
        {
            while (true)
            {
                if (Console.KeyAvailable && !keyboard.Handle(Console.ReadKey(intercept: true))) break;
                engine.RefreshLeds();
                screen.Draw();
                Thread.Sleep(50);
            }
        }
        finally
        {
            scan.Stop();
            Console.CursorVisible = true;
            Console.Clear();
        }

        Console.WriteLine("Hasta la próxima.");
        return 0;
    }

    private static SqliteTrackStore? OpenStore(string path)
    {
        try
        {
            return new SqliteTrackStore(path);
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"No se pudo abrir la biblioteca en {path}: {ex.Message}. Sigo sin guardar nada.");
            Thread.Sleep(2000);
            return null;
        }
    }
}

/// <summary>Escanea las carpetas de música en segundo plano mientras ya puedes pinchar con lo que estaba guardado.</summary>
internal sealed class LibraryScan(TrackLibrary library, IReadOnlyList<string> folders)
{
    private readonly CancellationTokenSource _cts = new();
    private Task? _task;

    public string Status { get; private set; } = "";
    public bool Running => _task is { IsCompleted: false };

    public void Start() => _task = Task.Run(() =>
    {
        var reader = new TagLibTagReader();
        int files = 0, added = 0, updated = 0, missing = 0;
        foreach (var folder in folders)
        {
            if (!Directory.Exists(folder))
            {
                Status = $"No existe la carpeta {folder}";
                continue;
            }
            try
            {
                var r = LibraryScanner.Scan(library, folder, reader, new SyncProgress(p => Status = $"escaneando {p.Seen}/{p.Total}…"), _cts.Token);
                files += r.Files;
                added += r.Added;
                updated += r.Updated;
                missing += r.Missing;
            }
            catch (OperationCanceledException)
            {
                return;
            }
            catch (Exception ex)
            {
                Status = $"error al escanear {folder}: {ex.Message}";
                return;
            }
        }
        Status = added + updated + missing == 0 ? "al día" :
            $"{added} nuevas · {updated} actualizadas" + (missing > 0 ? $" · {missing} ya no están" : "");
    });

    public void Stop()
    {
        _cts.Cancel();
        try { _task?.Wait(TimeSpan.FromSeconds(2)); } catch (AggregateException) { }
    }

    /// <summary>Progress que avisa en el mismo hilo (Progress&lt;T&gt; usaría el pool sin necesidad).</summary>
    private sealed class SyncProgress(Action<ScanProgress> report) : IProgress<ScanProgress>
    {
        public void Report(ScanProgress value) => report(value);
    }
}

/// <summary>
/// Teclado, por si quieres probar sin la mesa, y para lo que la mesa no tiene: buscar, crates y orden.
/// </summary>
internal sealed class Keyboard(DjEngine engine)
{
    private readonly StringBuilder _text = new();

    /// <summary>Lo que se está escribiendo ("Buscar" o "Crate"), o null si no se escribe nada.</summary>
    public string? Prompt { get; private set; }
    public string Text => _text.ToString();

    private TrackLibrary Library => engine.Library;

    /// <summary>Devuelve false para salir.</summary>
    public bool Handle(ConsoleKeyInfo key)
    {
        if (Prompt is not null)
        {
            Typing(key);
            return true;
        }

        switch (key.Key)
        {
            case ConsoleKey.Escape: return false;
            case ConsoleKey.UpArrow: Library.Move(-1); break;
            case ConsoleKey.DownArrow: Library.Move(1); break;
            case ConsoleKey.PageUp: Library.Move(-10); break;
            case ConsoleKey.PageDown: Library.Move(10); break;
            case ConsoleKey.Home: Library.Move(int.MinValue / 2); break;
            case ConsoleKey.End: Library.Move(int.MaxValue / 2); break;
            case ConsoleKey.LeftArrow: _ = engine.LoadSelectedAsync("a"); break;
            case ConsoleKey.RightArrow: _ = engine.LoadSelectedAsync("b"); break;
            case ConsoleKey.D1: engine.Handle(ControlEvent.Button("deck.a.play", true)); break;
            case ConsoleKey.D2: engine.Handle(ControlEvent.Button("deck.b.play", true)); break;
            case ConsoleKey.Q: engine.ToggleSync("a"); break;
            case ConsoleKey.W: engine.ToggleSync("b"); break;
            case ConsoleKey.K: engine.ToggleKeylock("a"); break;
            case ConsoleKey.L: engine.ToggleKeylock("b"); break;
            case ConsoleKey.Tab: Library.NextView(); break;
            case ConsoleKey.S: Library.CycleSort(); break;
            case ConsoleKey.Delete: Library.RemoveSelectedFromView(); break;
            case ConsoleKey.C:
                Begin("Añadir a crate (nombre)", "");
                break;
            case ConsoleKey.F3:
                Begin("Buscar", Library.Query.Text);
                break;
            default:
                if (key.KeyChar == '/') Begin("Buscar", Library.Query.Text);
                else if (key.KeyChar == '+' && Library.Selected is { } path)
                {
                    Library.Enqueue(path);
                }
                else if (key.KeyChar == '<' && Library.Selected is { } up) Library.MoveInQueue(up, -1);
                else if (key.KeyChar == '>' && Library.Selected is { } down) Library.MoveInQueue(down, 1);
                break;
        }
        return true;
    }

    private void Begin(string prompt, string initial)
    {
        Prompt = prompt;
        _text.Clear().Append(initial);
    }

    private void Typing(ConsoleKeyInfo key)
    {
        var search = Prompt == "Buscar";
        switch (key.Key)
        {
            case ConsoleKey.Enter:
                if (!search && Library.Selected is { } path && _text.Length > 0) Library.AddToCrate(_text.ToString(), path);
                Prompt = null;
                return;
            case ConsoleKey.Escape:
                if (search) Library.Search(null);
                Prompt = null;
                return;
            case ConsoleKey.Backspace:
                if (_text.Length > 0) _text.Length--;
                break;
            case ConsoleKey.UpArrow: Library.Move(-1); return;
            case ConsoleKey.DownArrow: Library.Move(1); return;
            default:
                if (!char.IsControl(key.KeyChar)) _text.Append(key.KeyChar);
                break;
        }
        if (search) Library.Search(_text.ToString()); // búsqueda al vuelo mientras escribes
    }
}

[SupportedOSPlatform("windows")]
internal sealed class Screen(DjEngine engine, WasapiAudioOutput output, WinMmMidiTransport midi, ControllerMapping mapping,
    LibraryScan scan, Keyboard keyboard, SqliteTrackStore? store)
{
    private int _lastHeight;

    public void Draw()
    {
        var width = SafeWidth();
        var lines = new List<(string Text, ConsoleColor Color)>();
        void Add(string text, ConsoleColor color = ConsoleColor.Gray) => lines.Add((text, color));

        var mesa = midi.ConnectedDeviceName is { } name ? $"conectada ({name})" : $"buscando… {midi.LastError}";
        Add($"DjApp · fase 5 (biblioteca)", ConsoleColor.White);
        Add($"Mesa: {mesa}", midi.ConnectedDeviceName is null ? ConsoleColor.Yellow : ConsoleColor.DarkGreen);
        Add($"Audio: {output.DeviceName} · {output.Channels} canales · {output.SampleRate} Hz" +
            (output.Channels == 4 ? " · auriculares activos" : " · sin salida de auriculares"), ConsoleColor.DarkGray);
        Add($"Mapeo: {mapping.Name}", ConsoleColor.DarkGray);
        Add("");

        foreach (var (id, deck) in new[] { ("a", engine.Mixer.DeckA), ("b", engine.Mixer.DeckB) })
        {
            var s = deck.Status();
            var info = deck.Track is { } t ? engine.Library.Find(t.Path) : null;
            var title = info is null ? s.Title : info.Artist is null ? info.Title : $"{info.Title} — {info.Artist}";
            var state = s.IsLoading ? "cargando" : s.IsPlaying ? "▶ sonando" : s.Title is null ? "vacío" : "■ parado";
            Add($"Deck {s.Name}  {state,-10} {title ?? "—"}", s.IsPlaying ? ConsoleColor.Green : ConsoleColor.White);
            var flags = (s.Pfl ? " [AURIS]" : "") + (s.IsScratchMode ? " [SCRATCH]" : "");
            Add($"  {Time(s.Position)} / {Time(s.Duration)}  ·  pitch {s.PitchPercent:+0.0;-0.0;0.0} %  ·  vol {Mixer.KnobToLinear(s.Volume):P0}  ·  cue {Time(s.CuePoint)}{flags}");
            var bpm = s.IsAnalyzing ? "BPM calculando…" : s.EffectiveBpm is { } eff ? $"BPM {eff:0.0} (pista {s.Bpm:0.00})" : s.Title is null ? "BPM —" : "BPM sin detectar";
            var key = engine.KeyOf(id) is { } k ? $"  ·  tono {k.Camelot} ({k.Name})" : "";
            var tempo = (s.IsSynced ? " [SYNC]" : "") + (s.Keylock ? " [KEYLOCK]" : "") +
                        (s.PitchHeld ? " [pitch retenido: mueve el fader hasta su sitio]" : "");
            Add($"  {bpm}{key}  {Beats(s.Beat)}{tempo}", s.IsSynced ? ConsoleColor.Cyan : ConsoleColor.Gray);
            Add($"  {Bar(s.Duration.TotalSeconds > 0 ? s.Position.TotalSeconds / s.Duration.TotalSeconds : 0, Math.Min(60, width - 4))}", ConsoleColor.DarkCyan);
            Add("");
        }

        var xf = engine.Mixer.Crossfader;
        var slots = 21;
        var at = (int)Math.Round(xf * (slots - 1));
        var fader = new string('─', at) + "●" + new string('─', slots - 1 - at);
        Add($"Crossfader  A {fader} B    Master {Mixer.KnobToLinear(engine.Mixer.MasterGain):P0}");
        Add("");

        DrawLibrary(Add, width);

        Add("");
        if (keyboard.Prompt is { } prompt)
        {
            Add($"{prompt}: {keyboard.Text}▌   (Enter = aceptar · Esc = " + (prompt == "Buscar" ? "quitar la búsqueda)" : "cancelar)"), ConsoleColor.White);
        }
        else
        {
            Add(engine.Library.LastError ?? engine.Notice ?? "Gira el encoder para elegir y pulsa LOAD en el deck.", ConsoleColor.Yellow);
        }
        Add("Teclado: ↑↓ elegir · ←/→ cargar en A/B · 1/2 play · Q/W sync · K/L keylock · Esc salir", ConsoleColor.DarkGray);
        Add("         / buscar · Tab vista · S orden · + a siguientes · < > mover en la cola · C a un crate · Supr quitar", ConsoleColor.DarkGray);
        Add("Mesa: encoder elige · encoder pulsado cambia de vista · LOAD con el deck sonando = a siguientes", ConsoleColor.DarkGray);

        Console.SetCursorPosition(0, 0);
        foreach (var (text, color) in lines)
        {
            Console.ForegroundColor = color;
            var fitted = text.Length >= width ? text[..(width - 1)] : text.PadRight(width - 1);
            Console.WriteLine(fitted);
        }
        for (var i = lines.Count; i < _lastHeight; i++) Console.WriteLine(new string(' ', width - 1));
        _lastHeight = lines.Count;
        Console.ResetColor();
    }

    private void DrawLibrary(Action<string, ConsoleColor> add, int width)
    {
        var lib = engine.Library;
        var view = lib.View;
        var tracks = lib.Tracks;
        var query = lib.Query;

        var header = $"{view.Label} · {tracks.Count}" + (tracks.Count != lib.TotalCount && view.Kind == LibraryViewKind.All ? $" de {lib.TotalCount}" : "") + " pistas";
        if (!query.IsEmpty) header += $" · buscando «{query.Text}»";
        if (view.Kind is LibraryViewKind.All or LibraryViewKind.Crate) header += $" · orden: {TrackLibrary.SortLabel(lib.Sort)}";
        if (view.Kind == LibraryViewKind.Suggested && lib.Reference is { } r)
        {
            header += $" · para {(r.Bpm is { } b ? $"{b:0.0} BPM" : "?")} {r.Key?.Camelot}";
        }
        if (view.Kind == LibraryViewKind.All && lib.Queue.Count > 0) header += $" · {lib.Queue.Count} en siguientes";
        var status = scan.Status + (store is null ? " · sin guardar (--db no)" : "");
        add(header + (status.Length > 0 ? $" · {status}" : ""), ConsoleColor.White);

        var tabs = string.Join("  ", lib.Views.Select(v => v == view ? $"[{v.Label}]" : v.Label));
        add($"  {tabs}", ConsoleColor.DarkGray);

        if (tracks.Count == 0)
        {
            add(view.Kind switch
            {
                LibraryViewKind.Queue => "  Vacía. Pulsa + (o LOAD con el deck sonando) para añadir pistas.",
                LibraryViewKind.Suggested => "  Nada que sugerir: carga una pista con BPM en un deck.",
                _ when !query.IsEmpty => "  Nada coincide con la búsqueda.",
                _ when lib.TotalCount == 0 => scan.Running ? "  Escaneando tu música…" : "  No hay audio en esa carpeta. Arranca con --music \"ruta\".",
                _ => "  Vacío."
            }, ConsoleColor.Yellow);
            return;
        }

        // Columnas: título — artista | BPM | tono | género | duración
        const int fixedCols = 3 + 7 + 5 + 14 + 6;
        var textWidth = Math.Max(20, width - 1 - fixedCols);
        const int visible = 11;
        var sel = lib.SelectedIndex;
        var start = Math.Clamp(sel - visible / 2, 0, Math.Max(0, tracks.Count - visible));
        for (var i = start; i < Math.Min(tracks.Count, start + visible); i++)
        {
            var t = tracks[i];
            var name = t.Artist is null ? t.Title : $"{t.Title} — {t.Artist}";
            var row = $"{(i == sel ? " ▸ " : "   ")}{Fit(name, textWidth)}{(t.Bpm is { } bpm ? $"{bpm,6:0.0} " : "     — ")}" +
                      $"{t.Key?.Camelot ?? "—",4} {Fit(t.Genre ?? "", 13)} {(t.Duration > TimeSpan.Zero ? Time(t.Duration) : "—"),5}";
            var played = lib.WasPlayed(t.Path);
            add(row, i == sel ? ConsoleColor.Cyan : played ? ConsoleColor.DarkGray : ConsoleColor.Gray);
        }
    }

    private static string Fit(string text, int width) =>
        text.Length > width ? text[..(width - 1)] + "…" : text.PadRight(width);

    private static int SafeWidth()
    {
        try { return Math.Max(40, Console.WindowWidth); }
        catch (IOException) { return 100; }
    }

    /// <summary>Cuatro luces que marcan en qué beat del compás va la pista: sirven para ver si los decks cuadran.</summary>
    private static string Beats(double? beat)
    {
        if (beat is not { } b) return "";
        var index = (int)(((Math.Floor(b) % 4) + 4) % 4);
        return string.Concat(Enumerable.Range(0, 4).Select(i => i == index ? "●" : "○"));
    }

    private static string Time(TimeSpan t) => $"{(int)t.TotalMinutes}:{t.Seconds:00}";

    private static string Bar(double fraction, int width)
    {
        var filled = (int)Math.Round(Math.Clamp(fraction, 0, 1) * width);
        return new string('█', filled) + new string('░', width - filled);
    }
}
