using DjApp.Core.Audio;

namespace DjApp.Core.Library;

/// <summary>
/// Lo que la biblioteca sabe de una pista: etiquetas del archivo, lo que calculó la app (BPM, rejilla,
/// tonalidad), el punto de cue y cuándo se pinchó. Se guarda en la base de datos para no recalcularlo.
/// </summary>
public sealed record TrackInfo(string Path)
{
    public string Title { get; init; } = TitleFromPath(Path);
    public string? Artist { get; init; }
    public string? Album { get; init; }
    public string? Genre { get; init; }
    public int? Year { get; init; }
    public string? Comment { get; init; }
    public TimeSpan Duration { get; init; }

    /// <summary>BPM de la rejilla calculada o, si aún no se analizó, el de la etiqueta del archivo.</summary>
    public double? Bpm { get; init; }

    /// <summary>Segundo de la pista donde cae un beat. Solo existe si la rejilla la calculó (o la ajustaste) la app.</summary>
    public double? GridAnchor { get; init; }

    public MusicalKey? Key { get; init; }

    /// <summary>Punto de cue guardado, en segundos.</summary>
    public double? CuePoint { get; init; }

    public long FileSize { get; init; }
    public DateTime Modified { get; init; }
    public DateTime Added { get; init; }
    public int PlayCount { get; init; }
    public DateTime? LastPlayed { get; init; }

    /// <summary>El archivo ya no estaba en el último escaneo. Se guardan sus datos por si vuelve (un disco sin conectar).</summary>
    public bool Missing { get; init; }

    /// <summary>Rejilla guardada, lista para usar sin volver a analizar la pista.</summary>
    public BeatGrid? Grid => Bpm is { } bpm && GridAnchor is { } anchor ? new BeatGrid(bpm, anchor) : null;

    public static string TitleFromPath(string path) => System.IO.Path.GetFileNameWithoutExtension(path);

    /// <summary>Aplica las etiquetas leídas del archivo sin perder lo que calculó la app.</summary>
    public TrackInfo WithTags(TrackTags tags) => this with
    {
        Title = string.IsNullOrWhiteSpace(tags.Title) ? TitleFromPath(Path) : tags.Title.Trim(),
        Artist = Clean(tags.Artist),
        Album = Clean(tags.Album),
        Genre = Clean(tags.Genre),
        Year = tags.Year is > 0 ? tags.Year : null,
        Comment = Clean(tags.Comment),
        Duration = tags.Duration > TimeSpan.Zero ? tags.Duration : Duration,
        // El BPM de la etiqueta solo vale mientras la app no tenga su propia rejilla, y solo si es creíble
        // (las etiquetas traen cosas como 98040000). Si no lo es, se queda vacío hasta que se analice en un deck.
        Bpm = GridAnchor is not null ? Bpm : TagBpm.Normalize(tags.Bpm),
        Key = MusicalKey.Parse(tags.Key) ?? Key,
    };

    private static string? Clean(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();
}

/// <summary>Etiquetas leídas del archivo (ID3, Vorbis, MP4…). Todo es opcional.</summary>
public sealed record TrackTags(
    string? Title = null,
    string? Artist = null,
    string? Album = null,
    string? Genre = null,
    int? Year = null,
    string? Comment = null,
    TimeSpan Duration = default,
    double? Bpm = null,
    string? Key = null);

/// <summary>Lee las etiquetas de un archivo de audio.</summary>
public interface ITagReader
{
    TrackTags Read(string path);
}

/// <summary>Una lista de pistas con nombre (un "crate" de Serato), en el orden en que las añadiste.</summary>
public sealed record Crate(string Name, IReadOnlyList<string> Paths);

/// <summary>
/// Dónde se guarda la biblioteca entre sesiones (SQLite en <c>DjApp.Library</c>).
/// La biblioteca la llama siempre desde un único hilo de escritura.
/// </summary>
public interface ITrackStore : IDisposable
{
    /// <summary>Todas las pistas guardadas, también las que faltan (<see cref="TrackInfo.Missing"/>).</summary>
    IReadOnlyList<TrackInfo> LoadTracks();

    /// <summary>Crea o actualiza las pistas (por ruta).</summary>
    void SaveTracks(IReadOnlyCollection<TrackInfo> tracks);

    IReadOnlyList<Crate> LoadCrates();

    /// <summary>Crea el crate o reemplaza su contenido.</summary>
    void SaveCrate(Crate crate);

    void DeleteCrate(string name);

    IReadOnlyList<string> LoadQueue();

    void SaveQueue(IReadOnlyList<string> paths);
}
