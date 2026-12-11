using System.Runtime.Versioning;
using DjApp.Core.Controls;
using DjApp.Core.Midi;
using DjApp.Midi.WinMm;

namespace DjApp.MidiLab;

/// <summary>
/// Banco de pruebas de la fase 1: detectar la mesa, ver qué manda cada control,
/// generar el mapeo con el modo aprender y probar los LEDs.
/// </summary>
public static class Program
{
    private const string DefaultDevice = "Party Mix";
    private const string DefaultMap = "mappings/numark-party-mix.json";

    public static int Main(string[] args)
    {
        Console.OutputEncoding = System.Text.Encoding.UTF8;

        if (!OperatingSystem.IsWindows())
        {
            Console.Error.WriteLine("Esta versión de la capa MIDI usa la API de Windows (winmm). Ejecútala en Windows.");
            return 1;
        }

        var command = args.FirstOrDefault()?.ToLowerInvariant();
        var device = Option(args, "--device") ?? DefaultDevice;
        var map = Option(args, "--map") ?? DefaultMap;

        try
        {
            return command switch
            {
                "list" => Commands.List(),
                "monitor" => Commands.Monitor(device, map),
                "learn" => Commands.Learn(device, Option(args, "--out") ?? map),
                "leds" => Commands.Leds(device, map),
                _ => Help()
            };
        }
        catch (Exception ex)
        {
            Console.ForegroundColor = ConsoleColor.Red;
            Console.Error.WriteLine($"Error: {ex.Message}");
            Console.ResetColor();
            return 1;
        }
    }

    private static string? Option(string[] args, string name)
    {
        var i = Array.IndexOf(args, name);
        return i >= 0 && i + 1 < args.Length ? args[i + 1] : null;
    }

    private static int Help()
    {
        Console.WriteLine("""
            DjApp MidiLab — fase 1: conexión con la mesa

              list                        Lista los dispositivos MIDI de entrada y salida
              monitor [--map archivo]     Muestra en vivo lo que mandas desde la mesa
              leds    [--map archivo]     Enciende uno a uno los LEDs de la mesa
              learn   [--out archivo]     Modo aprender (solo si el mapeo de fábrica no cuadra con tu mesa)

            Sin --map se usa el mapeo de fábrica de la Party Mix.

            Opciones comunes:
              --device "texto"            Parte del nombre de la mesa (por defecto "Party Mix")
              --map / --out archivo       Mapeo JSON propio (por defecto mappings/numark-party-mix.json si existe)

            Cierra Serato antes: Windows solo deja que un programa abra la mesa a la vez.
            """);
        return 0;
    }
}

[SupportedOSPlatform("windows")]
internal static class Commands
{
    public static int List()
    {
        Console.WriteLine("Entradas MIDI:");
        foreach (var d in WinMmDevices.Inputs()) Console.WriteLine($"  [{d.Id}] {d.Name}");
        Console.WriteLine("Salidas MIDI:");
        foreach (var d in WinMmDevices.Outputs()) Console.WriteLine($"  [{d.Id}] {d.Name}");
        return 0;
    }

    public static int Monitor(string device, string mapPath)
    {
        using var transport = new WinMmMidiTransport(device);
        var mapping = LoadOrDefault(mapPath);
        using var service = new ControllerService(transport, mapping);
        service.ControlChanged += e => Write(ConsoleColor.Green, $"  → {e}");
        Console.WriteLine($"Usando mapeo: {mapping.Name}");

        transport.MessageReceived += m => Write(ConsoleColor.Gray, m.ToString());
        HookConnection(transport, device);
        transport.Start();

        Console.WriteLine("Mueve controles de la mesa. Ctrl+C para salir.\n");
        WaitForCtrlC();
        return 0;
    }

    public static int Learn(string device, string outPath)
    {
        using var transport = new WinMmMidiTransport(device);
        var learner = new MappingLearner(ControlCatalog.PartyMix);
        var gate = new object();
        var connected = new ManualResetEventSlim(false);
        string deviceName = device;

        transport.Connected += name => { deviceName = name; connected.Set(); };
        transport.Disconnected += () => Write(ConsoleColor.Yellow, "\nMesa desconectada. Vuelve a enchufarla para seguir.");
        transport.MessageReceived += message =>
        {
            lock (gate)
            {
                var result = learner.Offer(message);
                if (result.Outcome == LearnOutcome.Captured)
                {
                    Write(ConsoleColor.Green, $"  ✓ {result.Binding!.Id} = {result.Binding.Key}");
                    Prompt(learner);
                }
            }
        };

        transport.Start();
        Console.WriteLine($"Buscando una mesa cuyo nombre contenga \"{device}\"...");
        while (!connected.Wait(TimeSpan.FromSeconds(3)))
        {
            Console.WriteLine(transport.LastError ?? "Todavía no aparece. ¿Está enchufada y Serato cerrado?");
        }

        Console.WriteLine($"Conectada: {deviceName}\n");
        Console.WriteLine("Toca cada control cuando se te pida. Enter = tu mesa no lo tiene (saltar). Esc = terminar y guardar.\n");
        lock (gate) Prompt(learner);

        while (true)
        {
            lock (gate)
            {
                if (learner.IsComplete) break;
            }

            if (!Console.KeyAvailable)
            {
                Thread.Sleep(20);
                continue;
            }

            var key = Console.ReadKey(intercept: true).Key;
            lock (gate)
            {
                if (key == ConsoleKey.Escape) break;
                if (key == ConsoleKey.Enter && !learner.IsComplete)
                {
                    Write(ConsoleColor.DarkGray, $"  – {learner.Current!.Id} saltado");
                    learner.Skip();
                    Prompt(learner);
                }
            }
        }

        ControllerMapping mapping;
        lock (gate) mapping = learner.BuildMapping("Numark Party Mix", device);
        mapping.Save(outPath);
        Write(ConsoleColor.Cyan, $"\nMapeo guardado en {Path.GetFullPath(outPath)} ({mapping.Controls.Count} controles).");
        Console.WriteLine("Siguiente paso: dotnet run -- leds   (para comprobar los LEDs)");
        return 0;
    }

    public static int Leds(string device, string mapPath)
    {
        using var transport = new WinMmMidiTransport(device);
        using var service = new ControllerService(transport, LoadOrDefault(mapPath));
        var connected = new ManualResetEventSlim(false);
        transport.Connected += _ => connected.Set();
        transport.Start();

        if (!connected.Wait(TimeSpan.FromSeconds(6)))
        {
            Console.Error.WriteLine(transport.LastError ?? "No se encontró la mesa.");
            return 1;
        }

        var ids = service.ControlsWithLed.ToList();
        Console.WriteLine($"Probando {ids.Count} LEDs uno a uno. Fíjate en cuáles no se encienden.\n");
        foreach (var id in ids)
        {
            Console.WriteLine($"  {id}");
            service.SetLed(id, true);
            Thread.Sleep(400);
            service.SetLed(id, false);
        }

        Console.WriteLine("\nTodos encendidos 2 segundos...");
        foreach (var id in ids) service.SetLed(id, true);
        Thread.Sleep(2000);
        service.AllLedsOff();
        Console.WriteLine("Listo.");
        return 0;
    }

    /// <summary>El mapeo propio si existe; si no, el de fábrica de la Party Mix.</summary>
    private static ControllerMapping LoadOrDefault(string path) =>
        File.Exists(path) ? ControllerMapping.Load(path) : PartyMixDefaults.Mapping;

    private static void Prompt(MappingLearner learner)
    {
        if (learner.Current is { } c)
        {
            var verbo = c.Kind switch
            {
                ControlKind.Button => "Pulsa",
                ControlKind.Fader => "Mueve",
                _ => "Gira"
            };
            Console.WriteLine($"[{learner.Position + 1}/{learner.Total}] {verbo}: {c.Label}");
        }
        else
        {
            Write(ConsoleColor.Cyan, "Todos los controles recorridos.");
        }
    }

    private static void HookConnection(WinMmMidiTransport transport, string device)
    {
        transport.Connected += name => Write(ConsoleColor.Cyan, $"Conectada: {name}");
        transport.Disconnected += () => Write(ConsoleColor.Yellow, "Mesa desconectada; esperando a que vuelva...");
        Console.WriteLine($"Buscando una mesa cuyo nombre contenga \"{device}\"...");
    }

    private static void WaitForCtrlC()
    {
        using var done = new ManualResetEventSlim(false);
        Console.CancelKeyPress += (_, e) => { e.Cancel = true; done.Set(); };
        done.Wait();
    }

    private static readonly object ConsoleGate = new();

    private static void Write(ConsoleColor color, string text)
    {
        lock (ConsoleGate)
        {
            Console.ForegroundColor = color;
            Console.WriteLine(text);
            Console.ResetColor();
        }
    }
}
