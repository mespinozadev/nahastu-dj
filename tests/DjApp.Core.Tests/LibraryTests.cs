using DjApp.Core.Audio;
using DjApp.Core.Controls;
using DjApp.Core.Engine;
using DjApp.Core.Library;
using DjApp.Library;

namespace DjApp.Core.Tests;

public class MusicalKeyTests
{
    [Theory]
    [InlineData("8A", "Am")]
    [InlineData("08A", "Am")]
    [InlineData("8B", "C")]
    [InlineData("Am", "Am")]
    [InlineData("A minor", "Am")]
    [InlineData("Amin", "Am")]
    [InlineData("C#m", "C#m")]
    [InlineData("Dbm", "C#m")]
    [InlineData("Bbm", "Bbm")]
    [InlineData("F#", "F#")]
    [InlineData("Gb", "F#")]
    [InlineData("C major", "C")]
    [InlineData("Do menor", "Cm")]
    [InlineData("sol", "G")]
    [InlineData("1d", "C")]   // Open Key
    [InlineData("1m", "Am")]
    [InlineData("12B", "E")]
    public void Parses_the_usual_notations(string text, string expected)
    {
        Assert.Equal(expected, MusicalKey.Parse(text)!.Value.Name);
    }

    [Theory]
    [InlineData("")]
    [InlineData("o")]
    [InlineData("13A")]
    [InlineData("H")]
    [InlineData("salsa")]
    public void Rejects_what_is_not_a_key(string text) => Assert.Null(MusicalKey.Parse(text));

    [Fact]
    public void Camelot_wheel_round_trips()
    {
        for (var n = 1; n <= 12; n++)
        {
            foreach (var minor in new[] { false, true })
            {
                var key = MusicalKey.FromCamelot(n, minor);
                Assert.Equal(n, key.CamelotNumber);
                Assert.Equal(minor, key.Minor);
                Assert.Equal(key, MusicalKey.Parse(key.Name));
                Assert.Equal(key, MusicalKey.Parse(key.Camelot));
            }
        }
        Assert.Equal("4A", MusicalKey.Parse("Fm")!.Value.Camelot);
        Assert.Equal("5B", MusicalKey.Parse("Eb")!.Value.Camelot);
    }

    [Fact]
    public void Compatible_keys_are_neighbours_on_the_wheel()
    {
        var am = MusicalKey.Parse("8A")!.Value;
        Assert.True(am.IsCompatibleWith(MusicalKey.Parse("8B")!.Value));  // relativa
        Assert.True(am.IsCompatibleWith(MusicalKey.Parse("7A")!.Value));
        Assert.True(am.IsCompatibleWith(MusicalKey.Parse("9A")!.Value));
        Assert.False(am.IsCompatibleWith(MusicalKey.Parse("9B")!.Value));
        Assert.False(am.IsCompatibleWith(MusicalKey.Parse("3A")!.Value));
        Assert.True(MusicalKey.Parse("12A")!.Value.IsCompatibleWith(MusicalKey.Parse("1A")!.Value)); // la rueda da la vuelta
    }
}

public class SearchQueryTests
{
    private static readonly TrackInfo Cali = new("C:/Musica/Salsa/Cali pachanguero.mp3")
    {
        Title = "Cali Pachanguero", Artist = "Grupo Niche", Genre = "Salsa", Bpm = 95, Key = MusicalKey.Parse("8A"), Year = 1984
    };

    private static readonly TrackInfo Maria = new("C:/Musica/Bachata/maria.mp3")
    {
        Title = "María", Artist = "Romeo Santos", Genre = "Bachata", Bpm = 128, Key = MusicalKey.Parse("10B")
    };

    [Theory]
    [InlineData("cali", true, false)]
    [InlineData("MARIA", false, true)]       // sin tildes ni mayúsculas
    [InlineData("niche cali", true, false)]
    [InlineData("niche maria", false, false)] // todas las palabras
    [InlineData("genero:salsa", true, false)]
    [InlineData("género:bach", false, true)]
    [InlineData("artista:\"grupo niche\"", true, false)]
    [InlineData("bpm:95", true, false)]
    [InlineData("bpm:120-130", false, true)]
    [InlineData("bpm:190", true, false)]      // el doble cuenta
    [InlineData("tono:8A", true, false)]
    [InlineData("tono:9A+", true, false)]     // compatibles con 9A
    [InlineData("tono:Am", true, false)]
    [InlineData("año:1984", true, false)]
    [InlineData("pachanguero bpm:90-100 tono:8A", true, false)]
    [InlineData("", true, true)]
    public void Filters(string query, bool cali, bool maria)
    {
        var q = SearchQuery.Parse(query);
        Assert.Equal(cali, q.Matches(Cali));
        Assert.Equal(maria, q.Matches(Maria));
    }
}

public class TrackLibraryFeatureTests
{
    private static TrackInfo T(string name, double? bpm = null, string? key = null, string? genre = null, string? artist = null) =>
        new($"/musica/{name}.mp3") { Bpm = bpm, Key = MusicalKey.Parse(key), Genre = genre, Artist = artist };

    private static TrackLibrary Library(params TrackInfo[] tracks)
    {
        var lib = new TrackLibrary(null, []);
        lib.Upsert(tracks);
        return lib;
    }

    [Fact]
    public void Search_filters_and_keeps_the_cursor_on_the_same_track()
    {
        var lib = Library(T("Cumbia", 95, genre: "Cumbia"), T("Salsa", 95, genre: "Salsa"), T("Bachata", 128, genre: "Bachata"));
        lib.Move(1);
        Assert.Equal("Cumbia", lib.SelectedTrack!.Title);
        lib.Search("bpm:95");
        Assert.Equal(["Cumbia", "Salsa"], lib.Tracks.Select(t => t.Title));
        lib.Select("/musica/Salsa.mp3");
        lib.Upsert([T("Merengue", 95)]); // llega del escaneo: el cursor no se mueve de la salsa
        Assert.Equal("Salsa", lib.SelectedTrack!.Title);
        lib.Search("");
        Assert.Equal(4, lib.Tracks.Count);
    }

    [Fact]
    public void Sorts_by_bpm_and_key()
    {
        var lib = Library(T("a", 128, "10B"), T("b", 90, "8A"), T("c", null, null), T("d", 100, "8B"));
        lib.SetSort(LibrarySort.Bpm);
        Assert.Equal(["b", "d", "a", "c"], lib.Tracks.Select(t => t.Title));
        lib.SetSort(LibrarySort.Key);
        Assert.Equal(["b", "d", "a", "c"], lib.Tracks.Select(t => t.Title));
    }

    [Fact]
    public void Queue_keeps_its_order_and_can_be_rearranged()
    {
        var lib = Library(T("a"), T("b"), T("c"));
        Assert.True(lib.Enqueue("/musica/c.mp3"));
        Assert.True(lib.Enqueue("/musica/a.mp3"));
        Assert.False(lib.Enqueue("/musica/a.mp3"));
        Assert.Equal(["c", "a"], lib.Queue.Select(t => t.Title));
        lib.SetView(LibraryView.Queue);
        Assert.Equal(["c", "a"], lib.Tracks.Select(t => t.Title));
        lib.Select("/musica/a.mp3");
        lib.MoveInQueue("/musica/a.mp3", -1);
        Assert.Equal(["a", "c"], lib.Tracks.Select(t => t.Title));
        Assert.Equal(0, lib.SelectedIndex); // el cursor sigue a la pista movida
        Assert.True(lib.RemoveSelectedFromView());
        Assert.Equal(["c"], lib.Queue.Select(t => t.Title));
    }

    [Fact]
    public void Views_cycle_through_queue_suggestions_and_crates()
    {
        var lib = Library(T("a"), T("b"));
        lib.AddToCrate("Boda sábado", "/musica/b.mp3");
        Assert.Equal(LibraryViewKind.Queue, lib.NextView().Kind);
        Assert.Equal(LibraryViewKind.Suggested, lib.NextView().Kind);
        var crate = lib.NextView();
        Assert.Equal("Boda sábado", crate.Crate);
        Assert.Equal(["b"], lib.Tracks.Select(t => t.Title));
        Assert.Equal(LibraryViewKind.All, lib.NextView().Kind);
        lib.DeleteCrate("boda SÁBADO");
        Assert.Empty(lib.CrateNames);
    }

    [Fact]
    public void Suggestions_prefer_close_tempo_and_compatible_key()
    {
        var lib = Library(
            T("misma", 96, "8A"),
            T("relativa", 97, "8B"),
            T("choca", 95, "3B"),
            T("lejos", 128, "8A"),
            T("doble", 190, "9A"),
            T("sin bpm", null, "8A"),
            T("sonando", 95, "8A"));
        lib.ReferenceProvider = () => new SuggestionReference("/musica/sonando.mp3", 95, MusicalKey.Parse("8A"));
        lib.SetView(LibraryView.Suggested);
        // "doble" (190 = 2 × 95) cuadra exacto y su tono es vecino; "choca" va última por el tono.
        Assert.Equal(["doble", "misma", "relativa", "choca"], lib.Tracks.Select(t => t.Title));

        lib.MarkPlayed("/musica/misma.mp3"); // ya sonó: al final
        lib.RefreshSuggestions();
        Assert.Equal("doble", lib.Suggest(lib.Reference)[0].Title);
        Assert.Equal("misma", lib.Suggest(lib.Reference)[^1].Title);
    }

    private static readonly string Root = Path.Combine(Path.GetTempPath(), "musica");

    private static string In(params string[] parts) => Path.Combine([Root, .. parts]);

    [Fact]
    public void Missing_files_are_hidden_but_remembered()
    {
        var lib = new TrackLibrary(null, [Root]);
        lib.Upsert([new TrackInfo(In("a.mp3")) { Bpm = 100 }, new TrackInfo(In("b.mp3")) { Bpm = 110 }]);
        Assert.Equal(1, lib.MarkMissing(Root, new HashSet<string> { In("a.mp3") }));
        Assert.Equal(["a"], lib.Tracks.Select(t => t.Title));
        Assert.Equal(110, lib.Find(In("b.mp3"))!.Bpm);
    }

    [Fact]
    public void Only_tracks_inside_the_music_folders_are_shown()
    {
        var lib = new TrackLibrary(null, [In("salsa")]);
        lib.Upsert([new TrackInfo(In("salsa", "a.mp3")), new TrackInfo(In("salsa-vieja", "b.mp3")), new TrackInfo(In("c.mp3"))]);
        Assert.Equal(["a"], lib.Tracks.Select(t => t.Title));
    }
}

public sealed class TempFolder : IDisposable
{
    public TempFolder() => Directory.CreateDirectory(Path);

    public string Path { get; } = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "djapp-tests-" + Guid.NewGuid().ToString("N"));

    public string File(string name, string content = "audio")
    {
        var full = System.IO.Path.Combine(Path, name);
        Directory.CreateDirectory(System.IO.Path.GetDirectoryName(full)!);
        System.IO.File.WriteAllText(full, content);
        return full;
    }

    public void Dispose()
    {
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        try { Directory.Delete(Path, recursive: true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
    }
}

public class SqliteTrackStoreTests
{
    [Fact]
    public async Task Everything_survives_closing_the_app()
    {
        using var dir = new TempFolder();
        var db = Path.Combine(dir.Path, "sub", "biblioteca.db");
        var a = Path.Combine(dir.Path, "a.mp3");
        var b = Path.Combine(dir.Path, "b.mp3");

        using (var store = new SqliteTrackStore(db))
        using (var lib = new TrackLibrary(store, [dir.Path]))
        {
            lib.Upsert([
                new TrackInfo(a) { Title = "Cali Pachanguero", Artist = "Grupo Niche", Genre = "Salsa", Year = 1984, Duration = TimeSpan.FromSeconds(301.5) },
                new TrackInfo(b) { Title = "Otra" }]);
            lib.SaveAnalysis(a, new BeatGrid(95.25, 0.123), MusicalKey.Parse("8A"));
            lib.SaveCue(a, 12.5);
            lib.MarkPlayed(a);
            lib.Enqueue(b);
            lib.Enqueue(a);
            lib.AddToCrate("Salsa brava", a);
            lib.AddToCrate("Salsa brava", b);
            lib.AddToCrate("Borrar", b);
            lib.DeleteCrate("Borrar");
            lib.RemoveFromCrate("Salsa brava", b);
            await lib.FlushAsync();
            Assert.Null(lib.LastError);
        }

        using (var store = new SqliteTrackStore(db))
        using (var lib = new TrackLibrary(store, [dir.Path]))
        {
            var t = lib.Find(a)!;
            Assert.Equal("Cali Pachanguero", t.Title);
            Assert.Equal("Grupo Niche", t.Artist);
            Assert.Equal(1984, t.Year);
            Assert.Equal(301.5, t.Duration.TotalSeconds);
            Assert.Equal(new BeatGrid(95.25, 0.123), t.Grid);
            Assert.Equal("8A", t.Key?.Camelot);
            Assert.Equal(12.5, t.CuePoint);
            Assert.Equal(1, t.PlayCount);
            Assert.NotNull(t.LastPlayed);
            Assert.Equal(["Otra", "Cali Pachanguero"], lib.Queue.Select(q => q.Title));
            Assert.Equal(["Salsa brava"], lib.CrateNames);
            Assert.Equal([a], lib.CrateTracks("salsa brava").Select(c => c.Path));
            Assert.False(lib.WasPlayed(a)); // "pinchada en esta sesión" no se guarda
        }
    }

    [Fact]
    public void Missing_flag_is_stored()
    {
        using var dir = new TempFolder();
        var db = Path.Combine(dir.Path, "b.db");
        using (var store = new SqliteTrackStore(db))
        {
            store.SaveTracks([new TrackInfo("/x/a.mp3") { Missing = true, Bpm = 100 }]);
        }
        using (var store = new SqliteTrackStore(db))
        {
            var t = Assert.Single(store.LoadTracks());
            Assert.True(t.Missing);
            Assert.Equal(100, t.Bpm);
        }
    }
}

public class TagBpmTests
{
    [Theory]
    [InlineData("98.04", 98.04)]
    [InlineData("98,04", 98.04)]
    [InlineData("98.040000", 98.04)]
    [InlineData(" 128 BPM", 128.0)]
    [InlineData("116.100000", 116.1)]
    [InlineData("0128", 128.0)]
    public void Parses_tag_text_with_any_decimal_separator(string text, double expected) =>
        Assert.Equal(expected, TagBpm.Parse(text));

    [Theory]
    [InlineData("")]
    [InlineData("abc")]
    [InlineData("0")]
    [InlineData("12")]
    [InlineData("1.234.567")]
    public void Rejects_what_is_not_a_bpm(string text) => Assert.Null(TagBpm.Parse(text));

    [Theory]
    [InlineData(98040000.0, 98.04)]   // lo que salía en la tabla
    [InlineData(116100000.0, 116.1)]
    [InlineData(115130000.0, 115.13)]
    [InlineData(103490000.0, 103.49)]
    [InlineData(9804.0, 98.04)]
    [InlineData(1160.0, 116.0)]
    [InlineData(174.0, 174.0)]
    [InlineData(250.0, 250.0)]
    public void Rescales_absurd_values(double raw, double expected) => Assert.Equal(expected, TagBpm.Normalize(raw));

    [Theory]
    [InlineData(0.0)]
    [InlineData(-5.0)]
    [InlineData(39.9)]
    [InlineData(double.NaN)]
    public void Drops_values_too_low(double raw) => Assert.Null(TagBpm.Normalize(raw));

    [Fact]
    public void Absurd_tag_bpm_never_reaches_the_library()
    {
        var t = new TrackInfo("/m/a.mp3").WithTags(new TrackTags(Bpm: 98040000));
        Assert.Equal(98.04, t.Bpm);
        Assert.Null(new TrackInfo("/m/b.mp3").WithTags(new TrackTags(Bpm: 3)).Bpm);
        // Con rejilla propia la etiqueta no cuenta.
        var analysed = new TrackInfo("/m/c.mp3") { Bpm = 95.5, GridAnchor = 0.1 }.WithTags(new TrackTags(Bpm: 98040000));
        Assert.Equal(95.5, analysed.Bpm);
    }

    [Fact]
    public void Opening_an_old_database_fixes_the_stored_tag_bpms()
    {
        using var dir = new TempFolder();
        var db = Path.Combine(dir.Path, "vieja.db");
        using (var store = new SqliteTrackStore(db))
        {
            store.SaveTracks([
                new TrackInfo("/m/mal.mp3") { Bpm = 98040000 },
                new TrackInfo("/m/basura.mp3") { Bpm = 7 },
                new TrackInfo("/m/bien.mp3") { Bpm = 101.8 },
                new TrackInfo("/m/analizada.mp3") { Bpm = 300, GridAnchor = 0.2 }]);
        }
        // Simula una biblioteca guardada por la versión anterior (esquema 1).
        using (var conn = new Microsoft.Data.Sqlite.SqliteConnection($"Data Source={db};Pooling=False"))
        {
            conn.Open();
            using var cmd = conn.CreateCommand();
            cmd.CommandText = "UPDATE tracks SET bpm = 98040000 WHERE path = '/m/mal.mp3'; PRAGMA user_version = 1;";
            cmd.ExecuteNonQuery();
        }

        using (var store = new SqliteTrackStore(db))
        {
            var bpm = store.LoadTracks().ToDictionary(t => t.Path, t => t.Bpm);
            Assert.Equal(98.04, bpm["/m/mal.mp3"]);
            Assert.Null(bpm["/m/basura.mp3"]);
            Assert.Equal(101.8, bpm["/m/bien.mp3"]);
            Assert.Equal(300, bpm["/m/analizada.mp3"]); // la rejilla de la app no se toca
        }
    }
}

public class LibraryScannerTests
{
    private sealed class FakeTags : ITagReader
    {
        public int Reads;

        public TrackTags Read(string path)
        {
            Reads++;
            if (path.Contains("roto")) throw new InvalidDataException("etiquetas rotas");
            return new TrackTags(Title: "T " + Path.GetFileNameWithoutExtension(path), Artist: "Artista", Genre: "Salsa", Bpm: 180, Key: "Am",
                Duration: TimeSpan.FromMinutes(4));
        }
    }

    [Fact]
    public void Reads_tags_once_and_keeps_the_analysis_when_tags_change()
    {
        using var dir = new TempFolder();
        var a = dir.File("salsa/a.mp3");
        dir.File("salsa/roto.mp3");
        dir.File("salsa/portada.jpg");
        var tags = new FakeTags();
        var lib = new TrackLibrary(null, [dir.Path]);

        var first = LibraryScanner.Scan(lib, dir.Path, tags);
        Assert.Equal(new ScanResult(2, 2, 0, 0, 1), first);
        var t = lib.Find(a)!;
        Assert.Equal("T a", t.Title);
        Assert.Equal(180, t.Bpm); // de la etiqueta, hasta que la app lo analice
        Assert.Equal("Am", t.Key?.Name);
        Assert.Equal("roto", lib.Find(Path.Combine(dir.Path, "salsa", "roto.mp3"))!.Title);

        // Segundo escaneo sin cambios: no se abre ningún archivo.
        tags.Reads = 0;
        Assert.Equal(0, LibraryScanner.Scan(lib, dir.Path, tags).Updated);
        Assert.Equal(0, tags.Reads);

        // La app analiza y luego cambian las etiquetas: la rejilla se queda.
        lib.SaveAnalysis(a, new BeatGrid(90, 0.25), null);
        File.SetLastWriteTimeUtc(a, DateTime.UtcNow.AddMinutes(1));
        Assert.Equal(1, LibraryScanner.Scan(lib, dir.Path, tags).Updated);
        Assert.Equal(new BeatGrid(90, 0.25), lib.Find(a)!.Grid);
    }

    [Fact]
    public void Deleted_files_disappear_and_come_back_with_their_data()
    {
        using var dir = new TempFolder();
        var a = dir.File("a.mp3");
        var lib = new TrackLibrary(null, [dir.Path]);
        LibraryScanner.Scan(lib, dir.Path, null);
        lib.SaveCue(a, 5);

        var moved = a + ".bak";
        File.Move(a, moved);
        Assert.Equal(1, LibraryScanner.Scan(lib, dir.Path, null).Missing);
        Assert.Empty(lib.Tracks);

        File.Move(moved, a);
        LibraryScanner.Scan(lib, dir.Path, null);
        Assert.Equal(5, Assert.Single(lib.Tracks).CuePoint);
    }
}

public class TagLibTagReaderTests
{
    [Fact]
    public void Reads_tags_from_a_real_file()
    {
        using var dir = new TempFolder();
        var path = Path.Combine(dir.Path, "tono.wav");
        WriteWav(path, seconds: 1);
        using (var file = TagLib.File.Create(path))
        {
            var tag = file.GetTag(TagLib.TagTypes.Id3v2, create: true);
            tag.Title = "La Rebelión";
            tag.Performers = ["Joe Arroyo"];
            tag.Genres = ["Salsa"];
            tag.Year = 1986;
            tag.BeatsPerMinute = 96;
            tag.InitialKey = "Am";
            file.Save();
        }

        var tags = new TagLibTagReader().Read(path);
        Assert.Equal("La Rebelión", tags.Title);
        Assert.Equal("Joe Arroyo", tags.Artist);
        Assert.Equal("Salsa", tags.Genre);
        Assert.Equal(1986, tags.Year);
        Assert.Equal(96, tags.Bpm);
        Assert.Equal("Am", tags.Key);
        Assert.Equal(1, tags.Duration.TotalSeconds, 1);
    }

    [Theory]
    [InlineData("98.040000", 98.04)]
    [InlineData("116.1", 116.1)]
    [InlineData("98040000", 98.04)]
    public void Reads_decimal_bpm_regardless_of_the_windows_region(string tbpm, double expected)
    {
        using var dir = new TempFolder();
        var path = Path.Combine(dir.Path, "tono.wav");
        WriteWav(path, seconds: 1);
        using (var file = TagLib.File.Create(path))
        {
            var id3 = (TagLib.Id3v2.Tag)file.GetTag(TagLib.TagTypes.Id3v2, create: true);
            id3.SetTextFrame("TBPM", tbpm);
            file.Save();
        }

        var culture = System.Globalization.CultureInfo.CurrentCulture;
        try
        {
            // En español el punto es separador de miles: así es como salía 98040000.
            System.Globalization.CultureInfo.CurrentCulture = new System.Globalization.CultureInfo("es-ES");
            Assert.Equal(expected, new TagLibTagReader().Read(path).Bpm);
        }
        finally
        {
            System.Globalization.CultureInfo.CurrentCulture = culture;
        }
    }

    private static void WriteWav(string path, int seconds)
    {
        const int rate = 8000;
        var samples = rate * seconds;
        using var w = new BinaryWriter(File.Create(path));
        w.Write("RIFF"u8);
        w.Write(36 + samples * 2);
        w.Write("WAVE"u8);
        w.Write("fmt "u8);
        w.Write(16);
        w.Write((short)1);
        w.Write((short)1);
        w.Write(rate);
        w.Write(rate * 2);
        w.Write((short)2);
        w.Write((short)16);
        w.Write("data"u8);
        w.Write(samples * 2);
        for (var i = 0; i < samples; i++) w.Write((short)(Math.Sin(2 * Math.PI * 440 * i / rate) * 8000));
    }
}

public class KeyDetectorTests
{
    private const int Rate = 22050;

    /// <summary>Acordes con notas de piano simplificadas (seno + armónicos), cada uno 2 s.</summary>
    private static float[] Chords(params int[][] chords)
    {
        var per = Rate * 2;
        var s = new float[chords.Length * per * 2];
        for (var c = 0; c < chords.Length; c++)
        {
            foreach (var midi in chords[c])
            {
                var f = 440 * Math.Pow(2, (midi - 69) / 12.0);
                for (var i = 0; i < per; i++)
                {
                    var t = (double)i / Rate;
                    var v = (Math.Sin(2 * Math.PI * f * t) + 0.4 * Math.Sin(4 * Math.PI * f * t) + 0.2 * Math.Sin(6 * Math.PI * f * t)) * 0.1;
                    s[(c * per + i) * 2] += (float)v;
                    s[(c * per + i) * 2 + 1] += (float)v;
                }
            }
        }
        return s;
    }

    [Fact]
    public void Finds_a_minor_in_a_minor_progression()
    {
        // Am - Dm - E - Am, con el bajo en la tónica
        var audio = Chords([45, 57, 60, 64], [50, 62, 65, 69], [52, 64, 68, 71], [45, 57, 60, 64], [45, 57, 60, 64]);
        Assert.Equal("Am", KeyDetector.Detect(audio, Rate)!.Value.Name);
    }

    [Fact]
    public void Finds_g_major_in_a_major_progression()
    {
        // G - C - D - G
        var audio = Chords([43, 55, 59, 62], [48, 60, 64, 67], [50, 62, 66, 69], [43, 55, 59, 62], [43, 55, 59, 62]);
        Assert.Equal("G", KeyDetector.Detect(audio, Rate)!.Value.Name);
    }

    [Fact]
    public void Silence_and_short_tracks_have_no_key()
    {
        Assert.Null(KeyDetector.Detect(new float[Rate * 2 * 5], Rate));
        Assert.Null(KeyDetector.Detect(new float[100], Rate));
    }

    [Fact]
    public void Fft_finds_a_pure_tone()
    {
        var re = new double[64];
        var im = new double[64];
        for (var i = 0; i < 64; i++) re[i] = Math.Cos(2 * Math.PI * 5 * i / 64);
        Fft.Transform(re, im);
        Assert.Equal(32, re[5], 6);
        Assert.Equal(0, re[6], 6);
    }
}

public class DjEngineLibraryTests
{
    private sealed class FakeDecoder : ITrackDecoder
    {
        public Task<AudioTrack> DecodeAsync(string path, int sampleRate, CancellationToken ct = default) =>
            Task.FromResult(TestAudio.Ramp(10_000, Path.GetFileNameWithoutExtension(path)) is var t
                ? new AudioTrack(t.Title, path, t.Samples, t.SampleRate)
                : null!);
    }

    private sealed class Counting
    {
        public int Grids;
        public int Keys;

        public BeatGrid? Grid(AudioTrack t, CancellationToken ct)
        {
            Grids++;
            return new BeatGrid(t.Title == "Cumbia" ? 95 : 100, 0.1);
        }

        public MusicalKey? Key(AudioTrack t, CancellationToken ct)
        {
            Keys++;
            return MusicalKey.Parse(t.Title == "Cumbia" ? "8A" : "9A");
        }
    }

    private static (DjEngine Engine, Counting Count) Engine(TrackLibrary? lib = null)
    {
        lib ??= new TrackLibrary(["/m/Cumbia.mp3", "/m/Salsa.mp3", "/m/Son.mp3"]);
        var count = new Counting();
        return (new DjEngine(new Mixer(TestAudio.Rate), lib, new FakeDecoder(), analyzer: count.Grid, keyAnalyzer: count.Key), count);
    }

    private static void Tap(DjEngine e, string id)
    {
        e.Handle(ControlEvent.Button(id, true));
        e.Handle(ControlEvent.Button(id, false));
    }

    [Fact]
    public async Task Analysis_is_saved_and_not_repeated()
    {
        var (e, count) = Engine();
        using var _ = e;
        await e.LoadAsync("a", "/m/Cumbia.mp3");
        Assert.Equal(95, e.Library.Find("/m/Cumbia.mp3")!.Bpm);
        Assert.Equal("8A", e.KeyOf("a")?.Camelot);

        await e.LoadAsync("a", "/m/Cumbia.mp3");
        Assert.Equal(1, count.Grids);
        Assert.Equal(1, count.Keys);
        Assert.Equal(95, e.Mixer.DeckA.Grid!.Bpm);
        Assert.Contains("guardado", e.Notice);
    }

    [Fact]
    public async Task Grid_fixes_and_cue_are_remembered()
    {
        var (e, _) = Engine();
        using var __ = e;
        await e.LoadAsync("a", "/m/Cumbia.mp3");
        Tap(e, "deck.a.pad2"); // BPM ÷2
        e.Handle(ControlEvent.Encoder("deck.a.jog", 100)); // parado: avanza 2 s
        Tap(e, "deck.a.cue");
        Assert.Equal(47.5, e.Library.Find("/m/Cumbia.mp3")!.Bpm);
        Assert.Equal(2.0, e.Library.Find("/m/Cumbia.mp3")!.CuePoint!.Value, 3);

        await e.LoadAsync("a", "/m/Salsa.mp3");
        await e.LoadAsync("a", "/m/Cumbia.mp3");
        Assert.Equal(47.5, e.Mixer.DeckA.Grid!.Bpm);
        Assert.Equal(2.0, e.Mixer.DeckA.CueSeconds, 3);
        Assert.Equal(2.0, e.Mixer.DeckA.PositionSeconds, 3); // carga parada en el cue
    }

    [Fact]
    public async Task Load_on_a_playing_deck_queues_the_track_and_loading_it_dequeues()
    {
        var (e, _) = Engine();
        using var __ = e;
        await e.LoadSelectedAsync("a");
        Tap(e, "deck.a.play");
        e.Library.Move(1);
        Tap(e, "deck.a.load");
        Assert.Equal(["Salsa"], e.Library.Queue.Select(t => t.Title));
        Assert.Contains("Siguientes", e.Notice);

        await e.LoadAsync("b", "/m/Salsa.mp3");
        Assert.Empty(e.Library.Queue);
    }

    [Fact]
    public async Task Playing_counts_once_and_feeds_the_suggestions()
    {
        var (e, _) = Engine();
        using var __ = e;
        await e.LoadAsync("b", "/m/Salsa.mp3");
        await e.LoadAsync("a", "/m/Son.mp3");     // 100 BPM, 9A
        await e.LoadAsync("a", "/m/Cumbia.mp3");  // 95 BPM, 8A
        Tap(e, "deck.a.play");
        Tap(e, "deck.a.play");
        Tap(e, "deck.a.play");
        Assert.Equal(1, e.Library.Find("/m/Cumbia.mp3")!.PlayCount);
        Assert.True(e.Library.WasPlayed("/m/Cumbia.mp3"));

        e.Library.SetView(LibraryView.Suggested);
        Assert.Equal("/m/Cumbia.mp3", e.Library.Reference!.Path);
        Assert.Equal(["Salsa", "Son"], e.Library.Tracks.Select(t => t.Title));
    }

    [Fact]
    public void Encoder_push_changes_view_and_push_turn_jumps()
    {
        var lib = new TrackLibrary(Enumerable.Range(0, 30).Select(i => $"/m/{i:00}.mp3"));
        var (e, _) = Engine(lib);
        using var __ = e;
        Tap(e, "browse.push");
        Assert.Equal(LibraryViewKind.Queue, lib.View.Kind);
        Assert.Contains("Siguientes", e.Notice);
        lib.SetView(LibraryView.All);

        e.Handle(ControlEvent.Button("browse.push", true));
        e.Handle(ControlEvent.Encoder("browse.encoder", 1));
        e.Handle(ControlEvent.Encoder("browse.encoder", 1));
        e.Handle(ControlEvent.Button("browse.push", false));
        Assert.Equal(20, lib.SelectedIndex);
        Assert.Equal(LibraryViewKind.All, lib.View.Kind); // girar con él pulsado no cambia de vista
    }
}
