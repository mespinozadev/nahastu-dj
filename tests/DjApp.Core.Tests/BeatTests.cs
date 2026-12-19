using DjApp.Core.Audio;

namespace DjApp.Core.Tests;

internal static class Rhythm
{
    /// <summary>
    /// Ritmo sintético: bombo grave en cada beat y, si se pide, un charles más flojo a contratiempo,
    /// con algo de ruido de fondo. Estéreo intercalado.
    /// </summary>
    public static float[] Track(double bpm, double firstBeat, double seconds, int rate, bool offbeats = true, int seed = 1)
    {
        var frames = (int)(seconds * rate);
        var s = new float[frames * 2];
        var random = new Random(seed);
        for (var i = 0; i < frames; i++)
        {
            var noise = (float)(random.NextDouble() - 0.5) * 0.02f;
            s[i * 2] = noise;
            s[i * 2 + 1] = noise;
        }

        var beat = 60.0 / bpm;
        for (var t = firstBeat; t < seconds; t += beat)
        {
            Hit(s, rate, t, 0.12, 0.8, 60);              // bombo
            if (offbeats) Hit(s, rate, t + beat / 2, 0.03, 0.25, 0, random); // charles
        }
        return s;
    }

    private static void Hit(float[] s, int rate, double at, double length, double gain, double freq, Random? noise = null)
    {
        var start = (int)Math.Round(at * rate);
        var n = (int)(length * rate);
        for (var i = 0; i < n && start + i < s.Length / 2; i++)
        {
            var env = Math.Exp(-5.0 * i / n);
            var v = noise is null
                ? Math.Sin(2 * Math.PI * freq * i / rate)
                : noise.NextDouble() * 2 - 1;
            var x = (float)(v * env * gain);
            s[(start + i) * 2] += x;
            s[(start + i) * 2 + 1] += x;
        }
    }

    public static AudioTrack AsTrack(float[] s, int rate, string title = "Ritmo") => new(title, $"{title}.wav", s, rate);

    /// <summary>Distancia en segundos entre dos fases de beat (tiene en cuenta que la fase da la vuelta).</summary>
    public static double PhaseError(BeatGrid grid, double expectedBeat)
    {
        var d = grid.SinceBeat(expectedBeat);
        return Math.Min(d, grid.BeatLength - d);
    }
}

public class BeatDetectorTests
{
    private const int Rate = 22050;

    [Theory]
    [InlineData(124.0, 0.35)]
    [InlineData(95.5, 1.1)]   // cumbia
    [InlineData(132.0, 0.0)]  // bachata
    [InlineData(88.25, 0.7)]
    public void Finds_bpm_and_where_the_beats_fall(double bpm, double firstBeat)
    {
        var grid = BeatDetector.Detect(Rhythm.Track(bpm, firstBeat, 45, Rate), Rate);
        Assert.NotNull(grid);
        Assert.InRange(grid.Bpm, bpm - 0.05, bpm + 0.05);
        Assert.True(Rhythm.PhaseError(grid, firstBeat) < 0.006, $"fase desviada {grid.SinceBeat(firstBeat):F4} s de {grid.BeatLength:F3}");
    }

    [Fact]
    public void Fast_tempos_fold_into_the_range()
    {
        var grid = BeatDetector.Detect(Rhythm.Track(180, 0.2, 40, Rate, offbeats: false), Rate);
        Assert.NotNull(grid);
        Assert.InRange(grid.Bpm, 89.95, 90.05); // salsa a 180 se muestra a 90
        Assert.True(Rhythm.PhaseError(grid, 0.2) < 0.012);
    }

    [Fact]
    public void Range_can_be_moved()
    {
        var grid = BeatDetector.Detect(Rhythm.Track(180, 0.2, 40, Rate, offbeats: false), Rate, minBpm: 100);
        Assert.NotNull(grid);
        Assert.InRange(grid.Bpm, 179.9, 180.1);
    }

    [Fact]
    public void Silence_and_short_clips_have_no_grid()
    {
        Assert.Null(BeatDetector.Detect(new float[Rate * 2 * 30], Rate));
        Assert.Null(BeatDetector.Detect(Rhythm.Track(120, 0, 2, Rate), Rate));
    }

    [Fact]
    public void Can_be_cancelled()
    {
        using var cts = new CancellationTokenSource();
        cts.Cancel();
        Assert.ThrowsAny<OperationCanceledException>(() => BeatDetector.Detect(Rhythm.Track(120, 0, 30, Rate), Rate, cancellationToken: cts.Token));
    }
}

public class BeatGridTests
{
    [Fact]
    public void Beat_position_and_phase()
    {
        var g = new BeatGrid(120, 0.25); // un beat cada 0,5 s
        Assert.Equal(0.5, g.BeatLength, 9);
        Assert.Equal(2.0, g.BeatAt(1.25), 9);
        Assert.Equal(0.1, g.SinceBeat(1.35), 9);
        Assert.Equal(0.4, g.SinceBeat(0.15), 9); // antes del ancla también funciona
    }

    [Fact]
    public void Editing_the_grid()
    {
        var g = new BeatGrid(90, 1.0);
        Assert.Equal(1.01, g.Shifted(0.01).Anchor, 9);
        Assert.Equal(180, g.Scaled(2).Bpm, 9);
        Assert.Equal(1.0, g.Scaled(0.5).Anchor, 9);
        Assert.Equal(3.3, g.AnchoredAt(3.3).Anchor, 9);
    }
}
