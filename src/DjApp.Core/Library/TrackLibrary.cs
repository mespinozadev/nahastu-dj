namespace DjApp.Core.Library;

public enum LibraryViewKind
{
    /// <summary>Todas las pistas.</summary>
    All,

    /// <summary>La cola de "siguientes": lo que piensas pinchar después, en orden.</summary>
    Queue,

    /// <summary>Pistas que casan en BPM y tonalidad con lo que está sonando.</summary>
    Suggested,

    /// <summary>Un crate (lista con nombre).</summary>
    Crate
}

public sealed record LibraryView(LibraryViewKind Kind, string? Crate = null)
{
    public static LibraryView All { get; } = new(LibraryViewKind.All);
    public static LibraryView Queue { get; } = new(LibraryViewKind.Queue);
    public static LibraryView Suggested { get; } = new(LibraryViewKind.Suggested);

    public string Label => Kind switch
    {
        LibraryViewKind.All => "Biblioteca",
        LibraryViewKind.Queue => "Siguientes",
        LibraryViewKind.Suggested => "Sugeridas",
        _ => $"Crate {Crate}"
    };
}

public enum LibrarySort
{
    Title,
    Artist,
    Bpm,
    Key,
    Genre,
    Added
}

/// <summary>Con qué comparar las sugerencias: normalmente la pista que suena en el master.</summary>
public sealed record SuggestionReference(string? Path, double? Bpm, MusicalKey? Key);

/// <summary>
/// La biblioteca musical: todas las pistas con sus etiquetas y análisis, la búsqueda y los filtros, el orden,
/// la cola de "siguientes", los crates y las sugerencias, con un cursor que mueve el encoder de la mesa.
/// Se usa desde varios hilos (MIDI, pantalla, escaneo): todo pasa por un candado. Los cambios se guardan en
/// la base de datos en segundo plano, sin frenar al que los hace.
/// La interfaz (fase 6) se entera de los cambios con <see cref="Changed"/>.
/// </summary>
public sealed class TrackLibrary : IDisposable
{
    public static readonly IReadOnlySet<string> Extensions =
        new HashSet<string>(StringComparer.OrdinalIgnoreCase) { ".mp3", ".wav", ".flac", ".m4a", ".aac", ".aiff", ".aif", ".wma" };

    /// <summary>Hasta qué diferencia de tempo se sugiere una pista (8 %, lo que cubre el pitch normal).</summary>
    public const double SuggestBpmTolerance = 0.08;

    private static readonly StringComparer PathComparer = StringComparer.OrdinalIgnoreCase;

    private readonly object _gate = new();
    private readonly ITrackStore? _store;
    private readonly string[] _roots;
    private readonly Dictionary<string, TrackInfo> _all = new(PathComparer);
    private readonly List<string> _queue = [];
    private readonly List<(string Name, List<string> Paths)> _crates = [];
    private readonly HashSet<string> _played = new(PathComparer);

    private LibraryView _view = LibraryView.All;
    private SearchQuery _query = SearchQuery.Empty;
    private LibrarySort _sort = LibrarySort.Title;
    private SuggestionReference? _reference;
    private List<TrackInfo> _visible = [];
    private int _total;
    private int _selected;
    private int _version;

    // Escritura en segundo plano
    private readonly HashSet<string> _dirtyTracks = new(PathComparer);
    private readonly HashSet<string> _dirtyCrates = new(StringComparer.CurrentCultureIgnoreCase);
    private readonly HashSet<string> _deletedCrates = new(StringComparer.CurrentCultureIgnoreCase);
    private bool _queueDirty;
    private bool _writeScheduled;
    private Task _writer = Task.CompletedTask;

    /// <summary>Biblioteca en memoria con esos archivos (sin base de datos).</summary>
    public TrackLibrary(IEnumerable<string> files)
    {
        _roots = [];
        foreach (var f in files.Where(IsAudioFile)) _all[f] = new TrackInfo(f);
        Rebuild();
    }

    /// <summary>
    /// Biblioteca guardada en <paramref name="store"/>. Solo se muestran las pistas de <paramref name="roots"/>
    /// (las carpetas de música); las de otras carpetas se conservan en la base de datos.
    /// </summary>
    public TrackLibrary(ITrackStore? store, IEnumerable<string> roots)
    {
        _store = store;
        _roots = roots.Select(NormalizeRoot).ToArray();
        if (store is not null)
        {
            foreach (var t in store.LoadTracks()) _all[t.Path] = t;
            _queue.AddRange(store.LoadQueue());
            foreach (var c in store.LoadCrates()) _crates.Add((c.Name, c.Paths.ToList()));
        }
        Rebuild();
    }

    /// <summary>Lista los archivos de audio de una carpeta, sin etiquetas ni base de datos.</summary>
    public static TrackLibrary Scan(string folder) => new(LibraryScanner.AudioFiles(folder));

    public static bool IsAudioFile(string path) => Extensions.Contains(Path.GetExtension(path));

    public static string TitleOf(string path) => TrackInfo.TitleFromPath(path);

    /// <summary>Algo cambió (pistas, vista, búsqueda, cursor…). Puede llegar desde cualquier hilo.</summary>
    public event Action? Changed;

    /// <summary>Sube con cada cambio: una pantalla puede redibujar solo cuando cambia.</summary>
    public int Version { get { lock (_gate) return _version; } }

    /// <summary>Rutas de las pistas que se ven ahora (vista, búsqueda y orden aplicados).</summary>
    public IReadOnlyList<string> Items { get { lock (_gate) return _visible.Select(t => t.Path).ToList(); } }

    /// <summary>Pistas que se ven ahora, con sus datos.</summary>
    public IReadOnlyList<TrackInfo> Tracks { get { lock (_gate) return _visible.ToList(); } }

    /// <summary>Pistas en la biblioteca (sin filtros).</summary>
    public int TotalCount { get { lock (_gate) return _total; } }

    public int SelectedIndex { get { lock (_gate) return _selected; } }

    public string? Selected { get { lock (_gate) return SelectedLocked()?.Path; } }

    public TrackInfo? SelectedTrack { get { lock (_gate) return SelectedLocked(); } }

    public LibraryView View { get { lock (_gate) return _view; } }

    public SearchQuery Query { get { lock (_gate) return _query; } }

    public LibrarySort Sort { get { lock (_gate) return _sort; } }

    /// <summary>Con qué se calcularon las sugerencias la última vez.</summary>
    public SuggestionReference? Reference { get { lock (_gate) return _reference; } }

    /// <summary>
    /// Lo pone el motor: devuelve la pista que suena en el master, para calcular las sugerencias.
    /// Se llama al entrar en la vista de sugeridas y con <see cref="RefreshSuggestions"/>.
    /// </summary>
    public Func<SuggestionReference?>? ReferenceProvider { get; set; }

    public IReadOnlyList<TrackInfo> Queue
    {
        get { lock (_gate) return _queue.Select(p => _all.GetValueOrDefault(p)).OfType<TrackInfo>().Where(IsVisible).ToList(); }
    }

    public IReadOnlyList<string> CrateNames { get { lock (_gate) return _crates.Select(c => c.Name).ToList(); } }

    /// <summary>Último error al guardar en la base de datos, si lo hubo.</summary>
    public string? LastError { get; private set; }

    public TrackInfo? Find(string path)
    {
        lock (_gate) return _all.GetValueOrDefault(path);
    }

    public IReadOnlyList<TrackInfo> CrateTracks(string name)
    {
        lock (_gate)
        {
            var crate = _crates.FirstOrDefault(c => SameName(c.Name, name));
            return crate.Paths is null ? [] : crate.Paths.Select(p => _all.GetValueOrDefault(p)).OfType<TrackInfo>().Where(IsVisible).ToList();
        }
    }

    /// <summary>¿Ya sonó en esta sesión? (para marcarla en otro color, como hace Serato).</summary>
    public bool WasPlayed(string path)
    {
        lock (_gate) return _played.Contains(path);
    }

    // ---------- Cursor, vista, búsqueda y orden ----------

    public void Move(int delta) => Mutate(() =>
    {
        if (_visible.Count == 0) return false;
        var next = Math.Clamp(_selected + delta, 0, _visible.Count - 1);
        if (next == _selected) return false;
        _selected = next;
        return true;
    }, rebuild: false);

    public void Select(string path) => Mutate(() =>
    {
        var i = _visible.FindIndex(t => PathComparer.Equals(t.Path, path));
        if (i < 0) return false;
        _selected = i;
        return true;
    }, rebuild: false);

    /// <summary>Busca al vuelo (ver <see cref="SearchQuery"/>). Cadena vacía = quitar la búsqueda.</summary>
    public void Search(string? text) => Mutate(() =>
    {
        _query = SearchQuery.Parse(text);
        _selected = 0;
        return true;
    });

    public void SetSort(LibrarySort sort) => Mutate(() =>
    {
        _sort = sort;
        return true;
    });

    public LibrarySort CycleSort()
    {
        LibrarySort next;
        lock (_gate) next = (LibrarySort)(((int)_sort + 1) % Enum.GetValues<LibrarySort>().Length);
        SetSort(next);
        return next;
    }

    /// <summary>Vistas disponibles en orden: biblioteca, siguientes, sugeridas y cada crate.</summary>
    public IReadOnlyList<LibraryView> Views
    {
        get
        {
            lock (_gate)
            {
                return [LibraryView.All, LibraryView.Queue, LibraryView.Suggested,
                    .. _crates.Select(c => new LibraryView(LibraryViewKind.Crate, c.Name))];
            }
        }
    }

    public void SetView(LibraryView view)
    {
        var reference = view.Kind == LibraryViewKind.Suggested ? ReferenceProvider?.Invoke() : null;
        Mutate(() =>
        {
            if (view.Kind == LibraryViewKind.Crate && !_crates.Any(c => SameName(c.Name, view.Crate!))) return false;
            if (view.Kind == LibraryViewKind.Suggested) _reference = reference ?? _reference;
            _view = view;
            _selected = 0;
            return true;
        });
    }

    /// <summary>Pasa a la siguiente vista (el encoder pulsado, o Tab).</summary>
    public LibraryView NextView()
    {
        var views = Views;
        var current = View;
        var i = views.ToList().FindIndex(v => v.Kind == current.Kind && SameName(v.Crate ?? "", current.Crate ?? ""));
        var next = views[(i + 1) % views.Count];
        SetView(next);
        return next;
    }

    /// <summary>Recalcula las sugerencias con lo que suena ahora (al dar play o cargar otra pista).</summary>
    public void RefreshSuggestions()
    {
        var reference = ReferenceProvider?.Invoke();
        Mutate(() =>
        {
            if (reference == _reference) return false;
            _reference = reference;
            return _view.Kind == LibraryViewKind.Suggested;
        });
    }

    /// <summary>
    /// Pistas que casan con la referencia, de mejor a peor: tempo a menos de un 8 % (contando el doble y la mitad)
    /// y, entre esas, primero las de tonalidad compatible. Las que ya sonaron en la sesión van al final.
    /// </summary>
    public IReadOnlyList<TrackInfo> Suggest(SuggestionReference? reference, int max = int.MaxValue)
    {
        lock (_gate) return SuggestLocked(reference).Take(max).ToList();
    }

    private IEnumerable<TrackInfo> SuggestLocked(SuggestionReference? reference)
    {
        if (reference?.Bpm is not { } refBpm) return [];
        return _all.Values
            .Where(t => IsVisible(t) && !PathComparer.Equals(t.Path, reference.Path))
            .Select(t => (Track: t, Score: Score(t, refBpm, reference.Key)))
            .Where(x => x.Score is not null)
            .OrderBy(x => x.Score)
            .ThenBy(x => x.Track.Title, StringComparer.CurrentCultureIgnoreCase)
            .Select(x => x.Track);
    }

    private double? Score(TrackInfo t, double refBpm, MusicalKey? refKey)
    {
        if (t.Bpm is not { } bpm || TempoDistance(bpm, refBpm) is not { } tempo || tempo > SuggestBpmTolerance) return null;
        var key = refKey is { } rk && t.Key is { } k ? k.DistanceTo(rk) switch { 0 => 0, 1 => 1, var d => 3 + d } : 2.5;
        return tempo * 100 + key + (_played.Contains(t.Path) ? 20 : 0);
    }

    /// <summary>Diferencia relativa de tempo, contando el doble y la mitad (90 y 180 van juntos).</summary>
    public static double? TempoDistance(double bpm, double reference)
    {
        if (bpm <= 0 || reference <= 0) return null;
        return new[] { bpm, bpm * 2, bpm / 2 }.Min(b => Math.Abs(b - reference) / reference);
    }

    // ---------- Cola de siguientes ----------

    /// <summary>Añade la pista al final de "siguientes". Devuelve false si ya estaba.</summary>
    public bool Enqueue(string path) => MutateResult(() =>
    {
        if (!_all.ContainsKey(path) || _queue.Contains(path, PathComparer)) return false;
        _queue.Add(path);
        _queueDirty = true;
        return true;
    });

    public bool Dequeue(string path) => MutateResult(() =>
    {
        if (_queue.RemoveAll(p => PathComparer.Equals(p, path)) == 0) return false;
        _queueDirty = true;
        return true;
    });

    /// <summary>Sube (-1) o baja (+1) una pista en la cola.</summary>
    public bool MoveInQueue(string path, int delta) => MutateResult(() =>
    {
        var i = _queue.FindIndex(p => PathComparer.Equals(p, path));
        if (i < 0) return false;
        var j = Math.Clamp(i + delta, 0, _queue.Count - 1);
        if (i == j) return false;
        _queue.RemoveAt(i);
        _queue.Insert(j, path);
        _queueDirty = true;
        return true; // el cursor sigue a la pista que tenía seleccionada
    });

    // ---------- Crates ----------

    public bool CreateCrate(string name) => MutateResult(() => CreateCrateLocked(name) is not null);

    private List<string>? CreateCrateLocked(string name)
    {
        name = name.Trim();
        if (name.Length == 0) return null;
        var existing = _crates.FirstOrDefault(c => SameName(c.Name, name));
        if (existing.Paths is not null) return existing.Paths;
        var paths = new List<string>();
        _crates.Add((name, paths));
        _crates.Sort((a, b) => string.Compare(a.Name, b.Name, StringComparison.CurrentCultureIgnoreCase));
        _deletedCrates.Remove(name);
        _dirtyCrates.Add(name);
        return paths;
    }

    /// <summary>Añade la pista al crate (lo crea si no existe). Devuelve false si ya estaba.</summary>
    public bool AddToCrate(string name, string path) => MutateResult(() =>
    {
        if (!_all.ContainsKey(path) || CreateCrateLocked(name) is not { } paths) return false;
        if (paths.Contains(path, PathComparer)) return false;
        paths.Add(path);
        _dirtyCrates.Add(CrateName(name));
        return true;
    });

    public bool RemoveFromCrate(string name, string path) => MutateResult(() =>
    {
        var crate = _crates.FirstOrDefault(c => SameName(c.Name, name));
        if (crate.Paths is null || crate.Paths.RemoveAll(p => PathComparer.Equals(p, path)) == 0) return false;
        _dirtyCrates.Add(crate.Name);
        return true;
    });

    public bool DeleteCrate(string name) => MutateResult(() =>
    {
        var i = _crates.FindIndex(c => SameName(c.Name, name));
        if (i < 0) return false;
        var real = _crates[i].Name;
        _crates.RemoveAt(i);
        _dirtyCrates.Remove(real);
        _deletedCrates.Add(real);
        if (_view.Kind == LibraryViewKind.Crate && SameName(_view.Crate!, real)) _view = LibraryView.All;
        return true;
    });

    /// <summary>Quita la pista seleccionada de la cola o del crate que estás viendo (en las otras vistas no hace nada).</summary>
    public bool RemoveSelectedFromView()
    {
        string? path;
        LibraryView view;
        lock (_gate)
        {
            path = SelectedLocked()?.Path;
            view = _view;
        }
        if (path is null) return false;
        return view.Kind switch
        {
            LibraryViewKind.Queue => Dequeue(path),
            LibraryViewKind.Crate => RemoveFromCrate(view.Crate!, path),
            _ => false
        };
    }

    private string CrateName(string name) => _crates.First(c => SameName(c.Name, name.Trim())).Name;

    private static bool SameName(string a, string b) => string.Equals(a.Trim(), b.Trim(), StringComparison.CurrentCultureIgnoreCase);

    // ---------- Datos de las pistas ----------

    /// <summary>Crea o actualiza pistas (lo usa el escáner).</summary>
    public void Upsert(IEnumerable<TrackInfo> tracks) => Mutate(() =>
    {
        var any = false;
        foreach (var t in tracks)
        {
            _all[t.Path] = t;
            _dirtyTracks.Add(t.Path);
            any = true;
        }
        return any;
    });

    /// <summary>Cambia los datos de una pista. Si no existe (cargada desde fuera de la biblioteca), la crea.</summary>
    public TrackInfo Update(string path, Func<TrackInfo, TrackInfo> change)
    {
        TrackInfo updated = null!;
        Mutate(() =>
        {
            var current = _all.GetValueOrDefault(path) ?? new TrackInfo(path) { Added = DateTime.UtcNow };
            updated = change(current);
            if (updated == current) return false;
            _all[path] = updated;
            _dirtyTracks.Add(path);
            return true;
        });
        return updated;
    }

    /// <summary>Guarda el resultado del análisis (rejilla y tonalidad) para no repetirlo.</summary>
    public void SaveAnalysis(string path, Audio.BeatGrid? grid, MusicalKey? key) => Update(path, t => t with
    {
        Bpm = grid?.Bpm ?? (t.GridAnchor is null ? t.Bpm : null),
        GridAnchor = grid?.Anchor,
        Key = key ?? t.Key,
    });

    /// <summary>Guarda la rejilla ajustada a mano.</summary>
    public void SaveGrid(string path, Audio.BeatGrid? grid)
    {
        if (grid is null) return;
        Update(path, t => t with { Bpm = grid.Bpm, GridAnchor = grid.Anchor });
    }

    public void SaveCue(string path, double seconds) => Update(path, t => t with { CuePoint = Math.Max(0, seconds) });

    /// <summary>La pista empezó a sonar: cuenta una reproducción y la marca como pinchada en esta sesión.</summary>
    public void MarkPlayed(string path)
    {
        lock (_gate) _played.Add(path);
        Update(path, t => t with { PlayCount = t.PlayCount + 1, LastPlayed = DateTime.UtcNow });
    }

    /// <summary>
    /// Marca como desaparecidas las pistas de <paramref name="root"/> que el escaneo no encontró.
    /// Sus datos se quedan guardados por si el archivo vuelve.
    /// </summary>
    public int MarkMissing(string root, IReadOnlySet<string> found)
    {
        var count = 0;
        var prefix = NormalizeRoot(root);
        Mutate(() =>
        {
            foreach (var t in _all.Values.ToList())
            {
                if (t.Missing || !t.Path.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) || found.Contains(t.Path)) continue;
                _all[t.Path] = t with { Missing = true };
                _dirtyTracks.Add(t.Path);
                count++;
            }
            return count > 0;
        });
        return count;
    }

    // ---------- Interno ----------

    private bool IsVisible(TrackInfo t) =>
        !t.Missing && (_roots.Length == 0 || _roots.Any(r => t.Path.StartsWith(r, StringComparison.OrdinalIgnoreCase)));

    private static string NormalizeRoot(string root)
    {
        var full = Path.GetFullPath(root);
        return full.EndsWith(Path.DirectorySeparatorChar) ? full : full + Path.DirectorySeparatorChar;
    }

    private TrackInfo? SelectedLocked() => _visible.Count == 0 ? null : _visible[Math.Clamp(_selected, 0, _visible.Count - 1)];

    private void Mutate(Func<bool> change, bool rebuild = true) => MutateResult(change, rebuild);

    private bool MutateResult(Func<bool> change, bool rebuild = true)
    {
        bool changed;
        lock (_gate)
        {
            changed = change();
            if (changed)
            {
                if (rebuild) RebuildLocked();
                _version++;
                ScheduleWriteLocked();
            }
        }
        if (changed) Changed?.Invoke();
        return changed;
    }

    private void Rebuild()
    {
        lock (_gate) RebuildLocked();
    }

    private void RebuildLocked()
    {
        var keep = SelectedLocked()?.Path;

        IEnumerable<TrackInfo> source = _view.Kind switch
        {
            LibraryViewKind.Queue => _queue.Select(p => _all.GetValueOrDefault(p)).OfType<TrackInfo>().Where(IsVisible),
            LibraryViewKind.Suggested => SuggestLocked(_reference),
            LibraryViewKind.Crate => (_crates.FirstOrDefault(c => SameName(c.Name, _view.Crate!)).Paths ?? [])
                .Select(p => _all.GetValueOrDefault(p)).OfType<TrackInfo>().Where(IsVisible),
            _ => _all.Values.Where(IsVisible)
        };

        var filtered = source.Where(_query.Matches);
        // La cola y las sugeridas tienen su propio orden.
        if (_view.Kind is LibraryViewKind.All or LibraryViewKind.Crate) filtered = Sorted(filtered, _sort);
        _visible = filtered.ToList();
        _total = _all.Values.Count(IsVisible);

        var index = keep is null ? -1 : _visible.FindIndex(t => PathComparer.Equals(t.Path, keep));
        _selected = index >= 0 ? index : Math.Clamp(_selected, 0, Math.Max(0, _visible.Count - 1));
    }

    private static IEnumerable<TrackInfo> Sorted(IEnumerable<TrackInfo> tracks, LibrarySort sort)
    {
        var text = StringComparer.CurrentCultureIgnoreCase;
        IOrderedEnumerable<TrackInfo> ordered = sort switch
        {
            LibrarySort.Artist => tracks.OrderBy(t => t.Artist is null).ThenBy(t => t.Artist, text).ThenBy(t => t.Title, text),
            LibrarySort.Bpm => tracks.OrderBy(t => t.Bpm is null).ThenBy(t => t.Bpm).ThenBy(t => t.Title, text),
            LibrarySort.Key => tracks.OrderBy(t => t.Key is null).ThenBy(t => t.Key?.CamelotNumber).ThenBy(t => t.Key?.Minor == false)
                .ThenBy(t => t.Title, text),
            LibrarySort.Genre => tracks.OrderBy(t => t.Genre is null).ThenBy(t => t.Genre, text).ThenBy(t => t.Artist, text).ThenBy(t => t.Title, text),
            LibrarySort.Added => tracks.OrderByDescending(t => t.Added).ThenBy(t => t.Title, text),
            _ => tracks.OrderBy(t => t.Title, text)
        };
        return ordered.ThenBy(t => t.Path, StringComparer.OrdinalIgnoreCase);
    }

    public static string SortLabel(LibrarySort sort) => sort switch
    {
        LibrarySort.Artist => "artista",
        LibrarySort.Bpm => "BPM",
        LibrarySort.Key => "tonalidad",
        LibrarySort.Genre => "género",
        LibrarySort.Added => "recientes",
        _ => "título"
    };

    private void ScheduleWriteLocked()
    {
        if (_store is null || _writeScheduled) return;
        if (_dirtyTracks.Count == 0 && _dirtyCrates.Count == 0 && _deletedCrates.Count == 0 && !_queueDirty) return;
        _writeScheduled = true;
        _writer = _writer.ContinueWith(_ => WritePending(), CancellationToken.None, TaskContinuationOptions.None, TaskScheduler.Default);
    }

    private void WritePending()
    {
        List<TrackInfo> tracks;
        List<Crate> crates;
        List<string> deleted;
        List<string>? queue;
        lock (_gate)
        {
            _writeScheduled = false;
            tracks = _dirtyTracks.Select(p => _all[p]).ToList();
            crates = _crates.Where(c => _dirtyCrates.Contains(c.Name)).Select(c => new Crate(c.Name, c.Paths.ToList())).ToList();
            deleted = _deletedCrates.ToList();
            queue = _queueDirty ? _queue.ToList() : null;
            _dirtyTracks.Clear();
            _dirtyCrates.Clear();
            _deletedCrates.Clear();
            _queueDirty = false;
        }

        try
        {
            if (tracks.Count > 0) _store!.SaveTracks(tracks);
            foreach (var name in deleted) _store!.DeleteCrate(name);
            foreach (var crate in crates) _store!.SaveCrate(crate);
            if (queue is not null) _store!.SaveQueue(queue);
        }
        catch (Exception ex)
        {
            LastError = $"No se pudo guardar la biblioteca: {ex.Message}";
        }
    }

    /// <summary>Espera a que todo lo pendiente esté guardado en la base de datos.</summary>
    public Task FlushAsync()
    {
        lock (_gate) return _writer;
    }

    public void Dispose()
    {
        try
        {
            FlushAsync().Wait(TimeSpan.FromSeconds(5));
        }
        catch (AggregateException)
        {
        }
    }
}
