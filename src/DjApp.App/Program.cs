using System.Runtime.Versioning;
using Avalonia;
using DjApp.Audio;
using DjApp.Core.Audio;
using DjApp.Core.Controls;
using DjApp.Core.Engine;
using DjApp.Core.Library;
using DjApp.Library;
using DjApp.Midi.WinMm;
using DjApp.UI;
using DjApp.UI.ViewModels;
using DjApp.UI.Views;

namespace DjApp.App;

/// <summary>
/// Nahastu con ventana. Mismas opciones que DjApp.Player (<c>--music</c>, <c>--db</c>, <c>--audio</c>…) y además
/// <c>--view a|b|c</c> para arrancar en una vista concreta (si no, la última que usaste).
/// </summary>
public static class Program
{
    [STAThread]
    public static int Main(string[] args)
    {
        if (!OperatingSystem.IsWindows())
        {
            Console.Error.WriteLine("Nahastu usa el audio y el MIDI de Windows. Ejecútala en Windows.");
            return 1;
        }
        return Session.Run(AppOptions.Parse(args), args);
    }

    public static AppBuilder BuildAvaloniaApp() =>
        AppBuilder.Configure<NahastuApp>().UsePlatformDetect().WithInterFont();
}

[SupportedOSPlatform("windows")]
internal static class Session
{
    public static int Run(AppOptions options, string[] args)
    {
        Parts? parts = null;
        try
        {
            parts = Parts.Start(options);
            var p = parts;
            NahastuApp.CreateMainWindow = () => new MainWindow(p.ViewModel);
        }
        catch (Exception ex)
        {
            parts?.Dispose();
            parts = null;
            var message = ex.Message + "\n\n¿Está Serato abierto? Windows solo deja que un programa use la mesa y su tarjeta a la vez.";
            NahastuApp.CreateMainWindow = () => new ErrorWindow(message);
        }

        try
        {
            return Program.BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);
        }
        finally
        {
            parts?.Dispose();
        }
    }

    /// <summary>Todo lo que hace sonar la app, en el orden en que se arranca y al revés al cerrar.</summary>
    private sealed class Parts : IDisposable, ISessionInfo
    {
        private readonly List<IDisposable> _owned = [];

        private Parts() { }

        public MainViewModel ViewModel { get; private set; } = null!;
        private WasapiAudioOutput _output = null!;
        private WinMmMidiTransport _midi = null!;
        private LibraryScan _scan = null!;
        private bool _saving;

        public static Parts Start(AppOptions options)
        {
            var p = new Parts();
            try
            {
                p.Build(options);
                return p;
            }
            catch
            {
                p.Dispose();
                throw;
            }
        }

        private T Own<T>(T item) where T : IDisposable
        {
            _owned.Add(item);
            return item;
        }

        private void Build(AppOptions options)
        {
            var mapping = options.MapPath is { } path && File.Exists(path)
                ? ControllerMapping.Load(path)
                : PartyMixDefaults.Mapping;

            SqliteTrackStore? store = null;
            if (options.DbPath is not ("no" or "none"))
            {
                try
                {
                    store = Own(new SqliteTrackStore(options.DbPath ?? SqliteTrackStore.DefaultPath));
                }
                catch (Exception)
                {
                    store = null; // sin base de datos se puede pinchar igual; no se guarda nada
                }
            }
            _saving = store is not null;
            var library = Own(new TrackLibrary(store, options.MusicFolders));
            _scan = new LibraryScan(library, options.MusicFolders);

            _output = Own(new WasapiAudioOutput(options.AudioDevice, options.LatencyMs));
            var mixer = new Mixer(_output.SampleRate, rate => new SoundTouchStretcher(rate));
            foreach (var deck in new[] { mixer.DeckA, mixer.DeckB })
            {
                deck.PitchRange = options.PitchRange;
                deck.InvertPitch = options.InvertPitch;
                deck.Keylock = options.Keylock;
            }

            _midi = Own(new WinMmMidiTransport(options.MidiDevice ?? mapping.DeviceMatch));
            var controller = Own(new ControllerService(_midi, mapping));
            var engine = Own(new DjEngine(mixer, library, new NAudioTrackDecoder(), controller)
            {
                MinBpm = options.MinBpm,
                TagReader = new TagLibTagReader(), // para los archivos que se arrastran desde el Explorador
            });

            _output.Start(mixer);
            controller.Start();
            _scan.Start();

            var settings = UiSettings.Load(UiSettings.DefaultPath);
            if (UiSettings.ParseLayout(options.View) is { } layout) settings.Layout = layout;
            ViewModel = new MainViewModel(engine, this, settings, UiSettings.DefaultPath);
        }

        public string? ControllerName => _midi.ConnectedDeviceName;
        public string? ControllerError => _midi.LastError;
        public string AudioDescription =>
            $"{_output.DeviceName} · {_output.SampleRate} Hz" + (_output.Channels == 4 ? " · cascos" : " · sin cascos");
        public string LibraryStatus => _scan.Status + (_saving ? "" : " · sin guardar");

        public void Dispose()
        {
            _scan?.Stop();
            for (var i = _owned.Count - 1; i >= 0; i--)
            {
                try { _owned[i].Dispose(); } catch (Exception) { }
            }
            _owned.Clear();
        }
    }
}
