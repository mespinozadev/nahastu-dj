using System.Diagnostics;
using System.Windows.Input;
using DjApp.Core.Engine;

namespace DjApp.UI.ViewModels;

/// <summary>
/// Toda la pantalla: los dos decks, el mezclador, la biblioteca, la cabecera y qué vista se ve (A, B o C).
/// La ventana llama a <see cref="Tick"/> en cada fotograma; nada de esto toca el hilo de audio.
/// </summary>
public sealed class MainViewModel : ObservableObject
{
    private readonly DjEngine _engine;
    private readonly ISessionInfo _session;
    private readonly UiSettings _settings;
    private readonly string? _settingsPath;
    private readonly Stopwatch _clock = Stopwatch.StartNew();
    private TimeSpan _last;
    private int _frames;

    /// <param name="settingsPath">Dónde guardar la última vista; null = no guardar.</param>
    public MainViewModel(DjEngine engine, ISessionInfo session, UiSettings? settings = null, string? settingsPath = null)
    {
        _engine = engine;
        _session = session;
        _settings = settings ?? new UiSettings();
        _settingsPath = settingsPath;
        _layout = _settings.Layout;
        DeckA = new DeckViewModel(engine, "a");
        DeckB = new DeckViewModel(engine, "b");
        Mixer = new MixerViewModel(engine);
        Library = new LibraryViewModel(engine);
        SetLayoutCommand = new RelayCommand(p =>
        {
            if (p is UiLayout l) Layout = l;
            else if (UiSettings.ParseLayout(p as string) is { } parsed) Layout = parsed;
        });
        NextLayoutCommand = new RelayCommand(NextLayout);
        Layouts =
        [
            new LayoutOption(UiLayout.Cabina, "A", "Cabina clásica", "F1"),
            new LayoutOption(UiLayout.Ondas, "B", "Ondas verticales", "F2"),
            new LayoutOption(UiLayout.Escenario, "C", "Modo escenario", "F3"),
        ];
        UpdateLayoutFlags();
        _notice = engine.Notice ?? "Gira el encoder para elegir y pulsa LOAD en el deck.";
    }

    public DjEngine Engine => _engine;
    public DeckViewModel DeckA { get; }
    public DeckViewModel DeckB { get; }
    public MixerViewModel Mixer { get; }
    public LibraryViewModel Library { get; }
    public IReadOnlyList<LayoutOption> Layouts { get; }

    public ICommand SetLayoutCommand { get; }
    public ICommand NextLayoutCommand { get; }

    private UiLayout _layout;
    /// <summary>La vista que se ve. Al cambiarla se guarda para la próxima vez.</summary>
    public UiLayout Layout
    {
        get => _layout;
        set
        {
            if (!Set(ref _layout, value)) return;
            UpdateLayoutFlags();
            _settings.Layout = value;
            if (_settingsPath is not null) _settings.Save(_settingsPath);
        }
    }

    public void NextLayout() => Layout = (UiLayout)(((int)Layout + 1) % Enum.GetValues<UiLayout>().Length);

    private void UpdateLayoutFlags()
    {
        foreach (var option in Layouts) option.IsCurrent = option.Layout == _layout;
    }

    private string _controller = "";
    public string Controller { get => _controller; private set => Set(ref _controller, value); }

    private bool _controllerConnected;
    public bool ControllerConnected { get => _controllerConnected; private set => Set(ref _controllerConnected, value); }

    private string _audio = "";
    public string Audio { get => _audio; private set => Set(ref _audio, value); }

    private string _libraryStatus = "";
    public string LibraryStatus { get => _libraryStatus; private set => Set(ref _libraryStatus, value); }

    private string _clockText = "";
    /// <summary>Hora actual (HH:mm).</summary>
    public string ClockText { get => _clockText; private set => Set(ref _clockText, value); }

    private string _notice;
    /// <summary>Último aviso del motor (pista cargada, sync…).</summary>
    public string Notice { get => _notice; private set => Set(ref _notice, value); }

    /// <summary>Un fotograma: lee todo del motor. <paramref name="now"/> es la hora para el reloj.</summary>
    public void Tick(DateTime now)
    {
        var elapsed = _clock.Elapsed;
        var dt = Math.Clamp((elapsed - _last).TotalSeconds, 0, 0.25);
        _last = elapsed;

        var peaks = _engine.Mixer.TakePeaks();
        DeckA.Tick(dt, peaks.A, elapsed);
        DeckB.Tick(dt, peaks.B, elapsed);
        Mixer.Tick(dt, peaks.Master);
        Library.Tick();

        Controller = _session.ControllerName is { } name ? $"{name} conectada" : "Buscando la mesa…";
        ControllerConnected = _session.ControllerName is not null;
        Audio = _session.AudioDescription;
        LibraryStatus = _session.LibraryStatus;
        ClockText = now.ToString("HH:mm");
        Notice = _engine.Library.LastError ?? _engine.Notice ?? Notice;

        // Los LEDs de la mesa también se refrescan desde aquí (la pista puede acabar sola).
        if (++_frames % 3 == 0) _engine.RefreshLeds();
    }
}

/// <summary>Un botón del selector de vista.</summary>
public sealed class LayoutOption(UiLayout layout, string letter, string name, string shortcut) : ObservableObject
{
    public UiLayout Layout { get; } = layout;
    public string Letter { get; } = letter;
    public string Name { get; } = name;
    public string Shortcut { get; } = shortcut;
    public string Tooltip => $"{Letter} · {Name} ({Shortcut})";

    private bool _isCurrent;
    public bool IsCurrent { get => _isCurrent; set => Set(ref _isCurrent, value); }
}
