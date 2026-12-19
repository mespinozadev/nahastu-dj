using DjApp.Core.Audio;
using DjApp.Core.Engine;
using DjApp.Core.Library;
using DjApp.UI.ViewModels;

namespace DjApp.UI.Tests;

/// <summary>
/// Una sesión de mentira para probar la interfaz sin la mesa: pistas sintéticas con bombo a su BPM,
/// una biblioteca con etiquetas, y el mezclador avanzado a mano.
/// </summary>
internal sealed class Demo : IDisposable
{
    public const int Rate = 8000;
    public const string Root = "/musica";

    public static readonly (string File, string Title, string Artist, string Genre, double Bpm, string Key, int Seconds)[] Songs =
    [
        ("noche.mp3", "Noche en Barranquilla", "Los del Puerto", "Cumbia", 96, "8A", 260),
        ("ausencia.mp3", "Tu Ausencia en Mi Calle", "Orquesta Caribe Sur", "Cumbia", 94.5, "9A", 250),
        ("rio.mp3", "Cumbia del Río Grande", "Los del Puerto", "Cumbia", 95.8, "8A", 252),
        ("barrio.mp3", "Mi Barrio en Fiesta", "Sonora del Sur", "Cumbia", 97, "9A", 228),
        ("pollera.mp3", "La Pollera Azul", "Banda del Valle", "Cumbia", 94, "7A", 240),
        ("amanecer.mp3", "Amanecer en Santo Domingo", "Grupo Bahía", "Bachata", 128, "5B", 245),
        ("mambo.mp3", "Mambo de Medianoche", "La Orquesta Ñ", "Salsa", 91, "7A", 320),
        ("corazones.mp3", "Dos Corazones", "Trío Caribe", "Bachata", 124.5, "8B", 239),
        ("malecon.mp3", "Ritmo del Malecón", "Combo Azul", "Merengue", 150, "11A", 211),
    ];

    private sealed class SynthDecoder : ITrackDecoder
    {
        public Task<AudioTrack> DecodeAsync(string path, int sampleRate, CancellationToken ct = default)
        {
            var song = Songs.FirstOrDefault(s => path.EndsWith(s.File, StringComparison.Ordinal));
            return song.File is null
                ? Task.FromResult(Synth(path, System.IO.Path.GetFileNameWithoutExtension(path), 100, 30, sampleRate)) // archivo de fuera
                : Task.FromResult(Synth(path, song.Title, song.Bpm, song.Seconds, sampleRate));
        }
    }

    public Demo(bool analyze = false)
    {
        Library = new TrackLibrary(null, [Root]);
        Library.Upsert(Songs.Select(s => new TrackInfo(Path(s.File))
        {
            Title = s.Title,
            Artist = s.Artist,
            Genre = s.Genre,
            Bpm = s.Bpm,
            GridAnchor = 0.05,
            Key = MusicalKey.Parse(s.Key),
            Duration = TimeSpan.FromSeconds(s.Seconds),
        }));
        Mixer = new Mixer(Rate, _ => new PassThrough());
        Engine = new DjEngine(Mixer, Library, new SynthDecoder(),
            analyzer: analyze ? null : (_, _) => null,
            keyAnalyzer: (_, _) => null);
        Session = new StaticSessionInfo { ControllerName = "Party Mix", AudioDescription = "Party Mix · 44100 Hz · cascos", LibraryStatus = "al día" };
    }

    /// <summary>Keylock de mentira: deja pasar el audio tal cual (basta para la interfaz).</summary>
    private sealed class PassThrough : ITimeStretcher
    {
        private readonly Queue<float> _buffer = new();
        public double Tempo { get; set; } = 1;
        public int AvailableFrames => _buffer.Count / 2;
        public void Put(ReadOnlySpan<float> stereo, int frames)
        {
            foreach (var x in stereo[..(frames * 2)]) _buffer.Enqueue(x);
        }
        public int Receive(Span<float> stereo, int frames)
        {
            var n = Math.Min(frames, AvailableFrames);
            for (var i = 0; i < n * 2; i++) stereo[i] = _buffer.Dequeue();
            return n;
        }
        public void Clear() => _buffer.Clear();
    }

    public TrackLibrary Library { get; }
    public Mixer Mixer { get; }
    public DjEngine Engine { get; }
    public StaticSessionInfo Session { get; }

    public static string Path(string file) => $"{Root}/{file}";

    /// <summary>Hace sonar el mezclador esos segundos (como si la tarjeta pidiera audio).</summary>
    public void Advance(double seconds)
    {
        var frames = (int)(seconds * Rate);
        var buffer = new float[512 * 2];
        while (frames > 0)
        {
            var n = Math.Min(512, frames);
            Mixer.Render(buffer, n, 2);
            frames -= n;
        }
    }

    /// <summary>Pista con bombo en cada beat, caja en el 2 y el 4 y algo de ruido: parece música en la onda.</summary>
    public static AudioTrack Synth(string path, string title, double bpm, int seconds, int rate)
    {
        var frames = seconds * rate;
        var s = new float[frames * 2];
        var rng = new Random(title.GetHashCode(StringComparison.Ordinal) & 0xffff);
        var beat = 60.0 / bpm;
        for (var i = 0; i < frames; i++)
        {
            var t = (double)i / rate;
            var sinceBeat = (t - 0.05) % beat;
            if (sinceBeat < 0) sinceBeat += beat;
            var beatIndex = (int)Math.Floor((t - 0.05) / beat);
            var section = 0.55 + 0.45 * Math.Sin(t / 23.0);
            var kick = Math.Exp(-sinceBeat * 18) * Math.Sin(2 * Math.PI * 55 * sinceBeat) * 0.9;
            var snare = beatIndex % 2 == 1 ? Math.Exp(-sinceBeat * 30) * (rng.NextDouble() * 2 - 1) * 0.45 : 0;
            var hat = Math.Exp(-((sinceBeat * 2) % beat) * 60) * (rng.NextDouble() * 2 - 1) * 0.12;
            var v = (float)((kick + snare + hat) * section);
            s[i * 2] = v;
            s[i * 2 + 1] = v;
        }
        return new AudioTrack(title, path, s, rate);
    }

    public void Dispose()
    {
        Engine.Dispose();
        Library.Dispose();
    }
}
