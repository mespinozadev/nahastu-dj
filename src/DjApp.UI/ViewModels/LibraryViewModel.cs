using System.Windows.Input;
using DjApp.Core.Engine;
using DjApp.Core.Library;

namespace DjApp.UI.ViewModels;

/// <summary>
/// La biblioteca en pantalla: la tabla de pistas con el cursor del encoder, la búsqueda, las vistas
/// (biblioteca, siguientes, sugeridas, crates), la cola y las sugerencias para el modo escenario.
/// Solo se rehace cuando la biblioteca cambia.
/// </summary>
public sealed class LibraryViewModel : ObservableObject
{
    /// <summary>Cuántas sugerencias enseña el modo escenario.</summary>
    public const int StageSuggestions = 3;

    private readonly DjEngine _engine;
    private int _version = -1;
    private List<TrackInfo> _shown = [];
    private SuggestionReference? _reference;
    private bool _syncingSelection;

    public LibraryViewModel(DjEngine engine)
    {
        _engine = engine;
        CycleSortCommand = new RelayCommand(() => Library.CycleSort());
        SortCommand = new RelayCommand(p =>
        {
            if (p is string s && Enum.TryParse<LibrarySort>(s, out var sort)) Library.SetSort(sort);
        });
        ClearSearchCommand = new RelayCommand(() => SearchText = "");
        EnqueueCommand = new RelayCommand(() =>
        {
            if (Library.Selected is { } path) Library.Enqueue(path);
        });
        PickCommand = new RelayCommand(p =>
        {
            if (p is TrackRowViewModel row) Library.Select(row.Path);
        });
    }

    private TrackLibrary Library => _engine.Library;

    public ICommand CycleSortCommand { get; }
    public ICommand SortCommand { get; }
    public ICommand ClearSearchCommand { get; }
    public ICommand EnqueueCommand { get; }

    /// <summary>Elige una pista (de las sugerencias del modo escenario) para cargarla con LOAD.</summary>
    public ICommand PickCommand { get; }

    private IReadOnlyList<TrackRowViewModel> _rows = [];
    public IReadOnlyList<TrackRowViewModel> Rows { get => _rows; private set => Set(ref _rows, value); }

    private int _selectedIndex = -1;
    /// <summary>La pista elegida (el cursor del encoder). Al pinchar una fila con el ratón se mueve el cursor.</summary>
    public int SelectedIndex
    {
        get => _selectedIndex;
        set
        {
            if (!Set(ref _selectedIndex, value) || _syncingSelection) return;
            if (value >= 0 && value < _rows.Count) Library.Select(_rows[value].Path);
        }
    }

    private string _searchText = "";
    /// <summary>Búsqueda al vuelo (admite <c>bpm:90-100</c>, <c>genero:salsa</c>, <c>tono:8A+</c>…).</summary>
    public string SearchText
    {
        get => _searchText;
        set
        {
            if (Set(ref _searchText, value ?? "")) Library.Search(_searchText);
        }
    }

    private IReadOnlyList<ViewTabViewModel> _views = [];
    public IReadOnlyList<ViewTabViewModel> Views { get => _views; private set => Set(ref _views, value); }

    private string _header = "";
    /// <summary>"Biblioteca · 1.248 pistas · orden: título".</summary>
    public string Header { get => _header; private set => Set(ref _header, value); }

    private string _viewLabel = "Biblioteca";
    public string ViewLabel { get => _viewLabel; private set => Set(ref _viewLabel, value); }

    private string _sortLabel = "título";
    public string SortLabel { get => _sortLabel; private set => Set(ref _sortLabel, value); }

    private string _emptyText = "";
    /// <summary>Qué decir cuando la vista está vacía (o "" si hay pistas).</summary>
    public string EmptyText { get => _emptyText; private set => Set(ref _emptyText, value); }

    private bool _isEmpty;
    public bool IsEmpty { get => _isEmpty; private set => Set(ref _isEmpty, value); }

    private IReadOnlyList<string> _queue = [];
    /// <summary>La cola de "siguientes", ya numerada.</summary>
    public IReadOnlyList<string> Queue { get => _queue; private set => Set(ref _queue, value); }

    private string _queueHeader = "SIGUIENTES (0)";
    public string QueueHeader { get => _queueHeader; private set => Set(ref _queueHeader, value); }

    private IReadOnlyList<TrackRowViewModel> _suggestions = [];
    /// <summary>Las mejores pistas para lo que suena (modo escenario).</summary>
    public IReadOnlyList<TrackRowViewModel> Suggestions { get => _suggestions; private set => Set(ref _suggestions, value); }

    private string _suggestionHeader = "";
    /// <summary>"SIGUIENTE · COMPATIBLE CON B".</summary>
    public string SuggestionHeader { get => _suggestionHeader; private set => Set(ref _suggestionHeader, value); }

    private string _selectedTitle = "";
    public string SelectedTitle { get => _selectedTitle; private set => Set(ref _selectedTitle, value); }

    public void Tick()
    {
        var reference = _engine.SuggestionReference();
        var version = Library.Version;
        var referenceChanged = !SameReference(reference, _reference);
        if (version == _version && !referenceChanged) return;
        _version = version;
        _reference = reference;

        var tracks = Library.Tracks;
        var sameList = tracks.Count == _shown.Count && tracks.Select((t, i) => ReferenceEquals(t, _shown[i])).All(x => x);
        if (!sameList)
        {
            _shown = tracks.ToList();
            Rows = _shown.Select(t => new TrackRowViewModel(t)).ToList();
        }
        foreach (var row in _rows) row.Refresh(reference, Library.WasPlayed(row.Path));

        _syncingSelection = true;
        SelectedIndex = _rows.Count == 0 ? -1 : Math.Clamp(Library.SelectedIndex, 0, _rows.Count - 1);
        _syncingSelection = false;
        SelectedTitle = Library.SelectedTrack is { } sel ? sel.Artist is null ? sel.Title : $"{sel.Title} — {sel.Artist}" : "";

        var view = Library.View;
        var query = Library.Query;
        ViewLabel = view.Label;
        SortLabel = TrackLibrary.SortLabel(Library.Sort);
        Views = Library.Views.Select(v => new ViewTabViewModel(v, TabLabel(v), v == view, new RelayCommand(() => Library.SetView(v)))).ToList();

        var header = $"{view.Label} · {Count(tracks.Count)}";
        if (tracks.Count != Library.TotalCount && view.Kind == LibraryViewKind.All) header += $" de {Library.TotalCount:N0}";
        header += tracks.Count == 1 ? " pista" : " pistas";
        if (view.Kind is LibraryViewKind.All or LibraryViewKind.Crate) header += $" · orden: {SortLabel}";
        if (view.Kind == LibraryViewKind.Suggested && Library.Reference is { } r)
        {
            header += $" · para {Format.Bpm(r.Bpm)} BPM {r.Key?.Camelot}";
        }
        Header = header;

        IsEmpty = tracks.Count == 0;
        EmptyText = !IsEmpty ? "" : view.Kind switch
        {
            LibraryViewKind.Queue => "Vacía. Pulsa LOAD con el deck sonando (o +) para añadir pistas.",
            LibraryViewKind.Suggested => "Nada que sugerir: carga una pista con BPM en un deck.",
            _ when !query.IsEmpty => "Nada coincide con la búsqueda.",
            _ when Library.TotalCount == 0 => "No hay música todavía. Arranca con --music \"carpeta\".",
            _ => "Vacío."
        };

        var queue = Library.Queue;
        Queue = queue.Select((t, i) => $"{i + 1} · {(t.Artist is null ? t.Title : $"{t.Title} — {t.Artist}")}").ToList();
        QueueHeader = $"SIGUIENTES ({queue.Count})";

        Suggestions = Library.Suggest(reference, StageSuggestions).Select(t =>
        {
            var row = new TrackRowViewModel(t);
            row.Refresh(reference, Library.WasPlayed(t.Path));
            return row;
        }).ToList();
        var from = reference?.Path is { } p
            ? (_engine.Mixer.DeckA.Track?.Path == p ? "A" : _engine.Mixer.DeckB.Track?.Path == p ? "B" : null)
            : null;
        SuggestionHeader = reference is null
            ? "SIGUIENTE · carga una pista para ver sugerencias"
            : from is null ? "SIGUIENTE · COMPATIBLE" : $"SIGUIENTE · COMPATIBLE CON {from}";
    }

    private string TabLabel(LibraryView v) => v.Kind switch
    {
        LibraryViewKind.All => "Todas",
        LibraryViewKind.Queue => "Siguientes",
        LibraryViewKind.Suggested => "Sugeridas",
        _ => v.Crate ?? ""
    };

    private static string Count(int n) => n.ToString("N0", System.Globalization.CultureInfo.GetCultureInfo("es-ES"));

    private static bool SameReference(SuggestionReference? a, SuggestionReference? b) =>
        a?.Path == b?.Path && a?.Key == b?.Key &&
        Math.Round(a?.Bpm ?? 0, 1) == Math.Round(b?.Bpm ?? 0, 1);
}

/// <summary>Una fila de la tabla de pistas.</summary>
public sealed class TrackRowViewModel(TrackInfo track) : ObservableObject
{
    public TrackInfo Track { get; } = track;
    public string Path => Track.Path;
    public string Title => Track.Title;
    public string Artist => Track.Artist ?? "";
    public string Genre => Track.Genre ?? "";
    public string Bpm => Format.Bpm(Track.Bpm);
    public string Key => Track.Key?.Camelot ?? "—";
    public string Duration => Track.Duration > TimeSpan.Zero ? Format.Time(Track.Duration) : "—";
    public string Subtitle => string.Join(" · ", new[] { Track.Artist, Track.Genre }.Where(x => !string.IsNullOrWhiteSpace(x)));

    private bool _keyMatches;
    /// <summary>La tonalidad casa con lo que suena (misma o vecina en la rueda Camelot).</summary>
    public bool KeyMatches { get => _keyMatches; private set => Set(ref _keyMatches, value); }

    private bool _bpmMatches;
    /// <summary>El tempo está a menos de un 8 % de lo que suena (contando doble y mitad).</summary>
    public bool BpmMatches { get => _bpmMatches; private set => Set(ref _bpmMatches, value); }

    private bool _wasPlayed;
    /// <summary>Ya sonó en esta sesión (sale en gris, como en Serato).</summary>
    public bool WasPlayed { get => _wasPlayed; private set => Set(ref _wasPlayed, value); }

    public void Refresh(SuggestionReference? reference, bool played)
    {
        KeyMatches = reference?.Key is { } rk && Track.Key is { } k && k.IsCompatibleWith(rk);
        BpmMatches = reference?.Bpm is { } rb && Track.Bpm is { } b &&
                     TrackLibrary.TempoDistance(b, rb) is { } d && d <= TrackLibrary.SuggestBpmTolerance;
        WasPlayed = played;
    }
}

/// <summary>Una pestaña de vista (Todas, Siguientes, Sugeridas o un crate).</summary>
public sealed record ViewTabViewModel(LibraryView View, string Label, bool IsCurrent, ICommand Command);
