using System.Globalization;
using DjApp.Core.Library;
using Microsoft.Data.Sqlite;

namespace DjApp.Library;

/// <summary>
/// Guarda la biblioteca en un archivo SQLite: pistas (etiquetas, BPM, rejilla, tonalidad, cue, reproducciones),
/// crates y la cola de "siguientes". El archivo se crea solo; por defecto vive en
/// <c>%LOCALAPPDATA%\Nahastu\biblioteca.db</c>.
/// </summary>
public sealed class SqliteTrackStore : ITrackStore
{
    private const int SchemaVersion = 2;

    private readonly SqliteConnection _db;
    private readonly object _gate = new();

    public SqliteTrackStore(string path)
    {
        Path = System.IO.Path.GetFullPath(path);
        Directory.CreateDirectory(System.IO.Path.GetDirectoryName(Path)!);
        _db = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = Path, Pooling = false }.ToString());
        _db.Open();
        Execute("PRAGMA journal_mode = WAL; PRAGMA foreign_keys = ON; PRAGMA synchronous = NORMAL;");
        Migrate();
    }

    public string Path { get; }

    /// <summary>Dónde va la base de datos si no se elige otra.</summary>
    public static string DefaultPath =>
        System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Nahastu", "biblioteca.db");

    private void Migrate()
    {
        var version = Convert.ToInt32(Scalar("PRAGMA user_version"), CultureInfo.InvariantCulture);
        if (version > SchemaVersion)
            throw new InvalidOperationException($"La biblioteca la creó una versión más nueva de la app (esquema {version}).");
        if (version < 1)
        {
            Execute("""
                CREATE TABLE IF NOT EXISTS tracks (
                    path        TEXT PRIMARY KEY COLLATE NOCASE,
                    title       TEXT NOT NULL,
                    artist      TEXT,
                    album       TEXT,
                    genre       TEXT,
                    year        INTEGER,
                    comment     TEXT,
                    duration    REAL NOT NULL DEFAULT 0,
                    bpm         REAL,
                    grid_anchor REAL,
                    musical_key TEXT,
                    cue         REAL,
                    file_size   INTEGER NOT NULL DEFAULT 0,
                    modified    INTEGER NOT NULL DEFAULT 0,
                    added       INTEGER NOT NULL DEFAULT 0,
                    play_count  INTEGER NOT NULL DEFAULT 0,
                    last_played INTEGER,
                    missing     INTEGER NOT NULL DEFAULT 0
                );
                CREATE TABLE IF NOT EXISTS crates (
                    id   INTEGER PRIMARY KEY,
                    name TEXT NOT NULL UNIQUE COLLATE NOCASE
                );
                CREATE TABLE IF NOT EXISTS crate_tracks (
                    crate_id INTEGER NOT NULL REFERENCES crates(id) ON DELETE CASCADE,
                    position INTEGER NOT NULL,
                    path     TEXT NOT NULL COLLATE NOCASE,
                    PRIMARY KEY (crate_id, position)
                );
                CREATE TABLE IF NOT EXISTS queue (
                    position INTEGER PRIMARY KEY,
                    path     TEXT NOT NULL
                );
                PRAGMA user_version = 1;
                """);
        }
        if (version < 2)
        {
            FixTagBpms();
            Execute("PRAGMA user_version = 2;");
        }
    }

    /// <summary>
    /// Esquema 2: arregla los BPM de etiqueta que se guardaron mal (98040000 en vez de 98.04, por leerlos con la
    /// configuración regional). Solo toca pistas sin rejilla propia; lo que no se pueda arreglar queda vacío
    /// y se rellena al analizar la pista en un deck.
    /// </summary>
    private void FixTagBpms()
    {
        var bad = new List<(string Path, double Bpm)>();
        using (var cmd = _db.CreateCommand())
        {
            cmd.CommandText = $"SELECT path, bpm FROM tracks WHERE grid_anchor IS NULL AND bpm IS NOT NULL AND (bpm < {TagBpm.Min} OR bpm > {TagBpm.Max})";
            using var r = cmd.ExecuteReader();
            while (r.Read()) bad.Add((r.GetString(0), r.GetDouble(1)));
        }
        if (bad.Count == 0) return;
        using var tx = _db.BeginTransaction();
        foreach (var (path, bpm) in bad)
            Execute("UPDATE tracks SET bpm = $bpm WHERE path = $path", tx, ("$bpm", Db(TagBpm.Normalize(bpm))), ("$path", path));
        tx.Commit();
    }

    public IReadOnlyList<TrackInfo> LoadTracks()
    {
        lock (_gate)
        {
            using var cmd = _db.CreateCommand();
            cmd.CommandText = """
                SELECT path, title, artist, album, genre, year, comment, duration, bpm, grid_anchor, musical_key, cue,
                       file_size, modified, added, play_count, last_played, missing
                FROM tracks
                """;
            using var r = cmd.ExecuteReader();
            var list = new List<TrackInfo>();
            while (r.Read())
            {
                list.Add(new TrackInfo(r.GetString(0))
                {
                    Title = r.GetString(1),
                    Artist = Str(r, 2),
                    Album = Str(r, 3),
                    Genre = Str(r, 4),
                    Year = r.IsDBNull(5) ? null : r.GetInt32(5),
                    Comment = Str(r, 6),
                    Duration = TimeSpan.FromSeconds(r.GetDouble(7)),
                    Bpm = r.IsDBNull(8) ? null : r.GetDouble(8),
                    GridAnchor = r.IsDBNull(9) ? null : r.GetDouble(9),
                    Key = MusicalKey.Parse(Str(r, 10)),
                    CuePoint = r.IsDBNull(11) ? null : r.GetDouble(11),
                    FileSize = r.GetInt64(12),
                    Modified = Time(r.GetInt64(13)),
                    Added = Time(r.GetInt64(14)),
                    PlayCount = r.GetInt32(15),
                    LastPlayed = r.IsDBNull(16) ? null : Time(r.GetInt64(16)),
                    Missing = r.GetInt64(17) != 0,
                });
            }
            return list;
        }
    }

    public void SaveTracks(IReadOnlyCollection<TrackInfo> tracks)
    {
        if (tracks.Count == 0) return;
        lock (_gate)
        {
            using var tx = _db.BeginTransaction();
            using var cmd = _db.CreateCommand();
            cmd.Transaction = tx;
            cmd.CommandText = """
                INSERT INTO tracks (path, title, artist, album, genre, year, comment, duration, bpm, grid_anchor,
                                    musical_key, cue, file_size, modified, added, play_count, last_played, missing)
                VALUES ($path, $title, $artist, $album, $genre, $year, $comment, $duration, $bpm, $anchor,
                        $key, $cue, $size, $modified, $added, $plays, $last, $missing)
                ON CONFLICT(path) DO UPDATE SET
                    title = excluded.title, artist = excluded.artist, album = excluded.album, genre = excluded.genre,
                    year = excluded.year, comment = excluded.comment, duration = excluded.duration, bpm = excluded.bpm,
                    grid_anchor = excluded.grid_anchor, musical_key = excluded.musical_key, cue = excluded.cue,
                    file_size = excluded.file_size, modified = excluded.modified, added = excluded.added,
                    play_count = excluded.play_count, last_played = excluded.last_played, missing = excluded.missing
                """;
            var p = new Dictionary<string, SqliteParameter>();
            foreach (var name in new[] { "$path", "$title", "$artist", "$album", "$genre", "$year", "$comment", "$duration", "$bpm",
                         "$anchor", "$key", "$cue", "$size", "$modified", "$added", "$plays", "$last", "$missing" })
            {
                p[name] = cmd.Parameters.Add(new SqliteParameter { ParameterName = name });
            }
            cmd.Prepare();

            foreach (var t in tracks)
            {
                p["$path"].Value = t.Path;
                p["$title"].Value = t.Title;
                p["$artist"].Value = Db(t.Artist);
                p["$album"].Value = Db(t.Album);
                p["$genre"].Value = Db(t.Genre);
                p["$year"].Value = Db(t.Year);
                p["$comment"].Value = Db(t.Comment);
                p["$duration"].Value = t.Duration.TotalSeconds;
                p["$bpm"].Value = Db(t.Bpm);
                p["$anchor"].Value = Db(t.GridAnchor);
                p["$key"].Value = Db(t.Key?.Camelot);
                p["$cue"].Value = Db(t.CuePoint);
                p["$size"].Value = t.FileSize;
                p["$modified"].Value = t.Modified.Ticks;
                p["$added"].Value = t.Added.Ticks;
                p["$plays"].Value = t.PlayCount;
                p["$last"].Value = Db(t.LastPlayed?.Ticks);
                p["$missing"].Value = t.Missing ? 1 : 0;
                cmd.ExecuteNonQuery();
            }
            tx.Commit();
        }
    }

    public IReadOnlyList<Crate> LoadCrates()
    {
        lock (_gate)
        {
            var crates = new List<(long Id, string Name)>();
            using (var cmd = _db.CreateCommand())
            {
                cmd.CommandText = "SELECT id, name FROM crates ORDER BY name COLLATE NOCASE";
                using var r = cmd.ExecuteReader();
                while (r.Read()) crates.Add((r.GetInt64(0), r.GetString(1)));
            }
            return crates.Select(c => new Crate(c.Name, Paths("SELECT path FROM crate_tracks WHERE crate_id = $id ORDER BY position", c.Id))).ToList();
        }
    }

    public void SaveCrate(Crate crate)
    {
        lock (_gate)
        {
            using var tx = _db.BeginTransaction();
            Execute("INSERT INTO crates (name) VALUES ($name) ON CONFLICT(name) DO UPDATE SET name = excluded.name", tx, ("$name", crate.Name));
            var id = Convert.ToInt64(Scalar("SELECT id FROM crates WHERE name = $name", tx, ("$name", crate.Name)), CultureInfo.InvariantCulture);
            Execute("DELETE FROM crate_tracks WHERE crate_id = $id", tx, ("$id", id));
            for (var i = 0; i < crate.Paths.Count; i++)
            {
                Execute("INSERT INTO crate_tracks (crate_id, position, path) VALUES ($id, $pos, $path)", tx,
                    ("$id", id), ("$pos", i), ("$path", crate.Paths[i]));
            }
            tx.Commit();
        }
    }

    public void DeleteCrate(string name)
    {
        lock (_gate) Execute("DELETE FROM crates WHERE name = $name", null, ("$name", name));
    }

    public IReadOnlyList<string> LoadQueue()
    {
        lock (_gate) return Paths("SELECT path FROM queue ORDER BY position", null);
    }

    public void SaveQueue(IReadOnlyList<string> paths)
    {
        lock (_gate)
        {
            using var tx = _db.BeginTransaction();
            Execute("DELETE FROM queue", tx);
            for (var i = 0; i < paths.Count; i++)
            {
                Execute("INSERT INTO queue (position, path) VALUES ($pos, $path)", tx, ("$pos", i), ("$path", paths[i]));
            }
            tx.Commit();
        }
    }

    private List<string> Paths(string sql, long? id)
    {
        using var cmd = _db.CreateCommand();
        cmd.CommandText = sql;
        if (id is not null) cmd.Parameters.AddWithValue("$id", id.Value);
        using var r = cmd.ExecuteReader();
        var list = new List<string>();
        while (r.Read()) list.Add(r.GetString(0));
        return list;
    }

    private void Execute(string sql, SqliteTransaction? tx = null, params (string Name, object? Value)[] args)
    {
        using var cmd = _db.CreateCommand();
        cmd.CommandText = sql;
        cmd.Transaction = tx;
        foreach (var (name, value) in args) cmd.Parameters.AddWithValue(name, value ?? DBNull.Value);
        cmd.ExecuteNonQuery();
    }

    private object? Scalar(string sql, SqliteTransaction? tx = null, params (string Name, object? Value)[] args)
    {
        using var cmd = _db.CreateCommand();
        cmd.CommandText = sql;
        cmd.Transaction = tx;
        foreach (var (name, value) in args) cmd.Parameters.AddWithValue(name, value ?? DBNull.Value);
        return cmd.ExecuteScalar();
    }

    private static string? Str(SqliteDataReader r, int i) => r.IsDBNull(i) ? null : r.GetString(i);

    private static object Db<T>(T? value) => value is null ? DBNull.Value : value;

    private static DateTime Time(long ticks) => new(ticks, DateTimeKind.Utc);

    public void Dispose()
    {
        lock (_gate) _db.Dispose();
    }
}
