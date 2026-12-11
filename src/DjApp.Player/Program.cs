using System.Runtime.Versioning;
using System.Text;
using DjApp.Audio;
using DjApp.Core.Audio;
using DjApp.Core.Controls;
using DjApp.Core.Engine;
using DjApp.Core.Library;
using DjApp.Midi.WinMm;

namespace DjApp.Player;

/// <summary>
/// Pinchar de verdad: dos decks que suenan, controlados desde la Party Mix, con BPM, sync y keylock (fase 4).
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
    string MusicFolder,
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

          --music "carpeta"      Carpeta con tus MP3 (por defecto, tu carpeta Música)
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

        return new Options(
            Value("--music") ?? Environment.GetFolderPath(Environment.SpecialFolder.MyMusic),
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

        Console.WriteLine($"Escaneando {options.MusicFolder}…");
        var library = TrackLibrary.Scan(options.MusicFolder);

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

        var screen = new Screen(engine, output, midi, mapping, options.MusicFolder);
        Console.CursorVisible = false;
        Console.Clear();
        try
        {
            while (true)
            {
                if (Console.KeyAvailable && !HandleKey(Console.ReadKey(intercept: true), engine)) break;
                engine.RefreshLeds();
                screen.Draw();
                Thread.Sleep(50);
            }
        }
        finally
        {
            Console.CursorVisible = true;
            Console.Clear();
        }

        Console.WriteLine("Hasta la próxima.");
        return 0;
    }

    /// <summary>Teclado por si quieres probar sin la mesa. Devuelve false para salir.</summary>
    private static bool HandleKey(ConsoleKeyInfo key, DjEngine engine)
    {
        switch (key.Key)
        {
            case ConsoleKey.Escape: return false;
            case ConsoleKey.UpArrow: engine.Library.Move(-1); break;
            case ConsoleKey.DownArrow: engine.Library.Move(1); break;
            case ConsoleKey.PageUp: engine.Library.Move(-10); break;
            case ConsoleKey.PageDown: engine.Library.Move(10); break;
            case ConsoleKey.LeftArrow: _ = engine.LoadSelectedAsync("a"); break;
            case ConsoleKey.RightArrow: _ = engine.LoadSelectedAsync("b"); break;
            case ConsoleKey.D1: engine.Handle(ControlEvent.Button("deck.a.play", true)); break;
            case ConsoleKey.D2: engine.Handle(ControlEvent.Button("deck.b.play", true)); break;
            case ConsoleKey.Q: engine.ToggleSync("a"); break;
            case ConsoleKey.W: engine.ToggleSync("b"); break;
            case ConsoleKey.K: engine.ToggleKeylock("a"); break;
            case ConsoleKey.L: engine.ToggleKeylock("b"); break;
        }
        return true;
    }
}

[SupportedOSPlatform("windows")]
internal sealed class Screen(DjEngine engine, WasapiAudioOutput output, WinMmMidiTransport midi, ControllerMapping mapping, string folder)
{
    private int _lastHeight;

    public void Draw()
    {
        var width = SafeWidth();
        var lines = new List<(string Text, ConsoleColor Color)>();
        void Add(string text, ConsoleColor color = ConsoleColor.Gray) => lines.Add((text, color));

        var mesa = midi.ConnectedDeviceName is { } name ? $"conectada ({name})" : $"buscando… {midi.LastError}";
        Add($"DjApp · fase 4 (BPM, sync, keylock)", ConsoleColor.White);
        Add($"Mesa: {mesa}", midi.ConnectedDeviceName is null ? ConsoleColor.Yellow : ConsoleColor.DarkGreen);
        Add($"Audio: {output.DeviceName} · {output.Channels} canales · {output.SampleRate} Hz" +
            (output.Channels == 4 ? " · auriculares activos" : " · sin salida de auriculares"), ConsoleColor.DarkGray);
        Add($"Mapeo: {mapping.Name}", ConsoleColor.DarkGray);
        Add("");

        foreach (var deck in new[] { engine.Mixer.DeckA, engine.Mixer.DeckB })
        {
            var s = deck.Status();
            var state = s.IsLoading ? "cargando" : s.IsPlaying ? "▶ sonando" : s.Title is null ? "vacío" : "■ parado";
            Add($"Deck {s.Name}  {state,-10} {s.Title ?? "—"}", s.IsPlaying ? ConsoleColor.Green : ConsoleColor.White);
            var flags = (s.Pfl ? " [AURIS]" : "") + (s.IsScratchMode ? " [SCRATCH]" : "");
            Add($"  {Time(s.Position)} / {Time(s.Duration)}  ·  pitch {s.PitchPercent:+0.0;-0.0;0.0} %  ·  vol {Mixer.KnobToLinear(s.Volume):P0}  ·  cue {Time(s.CuePoint)}{flags}");
            var bpm = s.IsAnalyzing ? "BPM calculando…" : s.EffectiveBpm is { } eff ? $"BPM {eff:0.0} (pista {s.Bpm:0.00})" : s.Title is null ? "BPM —" : "BPM sin detectar";
            var tempo = (s.IsSynced ? " [SYNC]" : "") + (s.Keylock ? " [KEYLOCK]" : "") +
                        (s.PitchHeld ? " [pitch retenido: mueve el fader hasta su sitio]" : "");
            Add($"  {bpm}  {Beats(s.Beat)}{tempo}", s.IsSynced ? ConsoleColor.Cyan : ConsoleColor.Gray);
            Add($"  {Bar(s.Duration.TotalSeconds > 0 ? s.Position.TotalSeconds / s.Duration.TotalSeconds : 0, Math.Min(60, width - 4))}", ConsoleColor.DarkCyan);
            Add("");
        }

        var xf = engine.Mixer.Crossfader;
        var slots = 21;
        var at = (int)Math.Round(xf * (slots - 1));
        var fader = new string('─', at) + "●" + new string('─', slots - 1 - at);
        Add($"Crossfader  A {fader} B    Master {Mixer.KnobToLinear(engine.Mixer.MasterGain):P0}");
        Add("");

        var lib = engine.Library;
        Add($"Biblioteca · {lib.Items.Count} pistas · {folder}", ConsoleColor.White);
        if (lib.Items.Count == 0)
        {
            Add("  No hay audio en esa carpeta. Arranca con --music \"ruta\".", ConsoleColor.Yellow);
        }
        else
        {
            const int visible = 9;
            var sel = lib.SelectedIndex;
            var start = Math.Clamp(sel - visible / 2, 0, Math.Max(0, lib.Items.Count - visible));
            for (var i = start; i < Math.Min(lib.Items.Count, start + visible); i++)
            {
                var title = TrackLibrary.TitleOf(lib.Items[i]);
                Add(i == sel ? $" ▸ {title}" : $"   {title}", i == sel ? ConsoleColor.Cyan : ConsoleColor.Gray);
            }
        }
        Add("");
        Add(engine.Notice ?? "Gira el encoder para elegir y pulsa LOAD en el deck.", ConsoleColor.Yellow);
        Add("Teclado: ↑↓ elegir · ← cargar en A · → cargar en B · 1/2 play · Q/W sync A/B · K/L keylock A/B · Esc salir", ConsoleColor.DarkGray);
        Add("Mesa: SYNC sincroniza · SYNC + jog mueve la rejilla · pads: 1 keylock, 2 BPM÷2, 3 BPM×2, 4 beat aquí", ConsoleColor.DarkGray);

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
