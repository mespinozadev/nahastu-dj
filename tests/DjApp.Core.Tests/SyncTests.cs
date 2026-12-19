using DjApp.Audio;
using DjApp.Core.Audio;
using DjApp.Core.Controls;
using DjApp.Core.Engine;
using DjApp.Core.Library;

namespace DjApp.Core.Tests;

public class SyncTests
{
    private static Deck Loaded(string name, double? bpm, double anchor = 0, int frames = 10_000)
    {
        var d = new Deck(name, TestAudio.Rate);
        d.Load(TestAudio.Ramp(frames, name));
        if (bpm is { } b) d.SetGrid(new BeatGrid(b, anchor));
        return d;
    }

    /// <summary>Con el deck parado, cada paso del jog avanza 0,02 s.</summary>
    private static void MoveTo(Deck d, double seconds) => d.Jog((int)Math.Round(seconds / 0.02));

    [Fact]
    public void Sync_matches_the_leader_tempo_and_follows_its_pitch()
    {
        var a = Loaded("A", 100);
        var b = Loaded("B", 125);
        Assert.True(b.SyncTo(a));
        Assert.Equal(0.8, b.Rate, 9);
        Assert.Equal(100, b.EffectiveBpm!.Value, 6);

        a.PitchRange = 0.5;
        a.InvertPitch = true;
        a.SetPitchFader(0.6); // +10 %
        b.SyncTick();
        Assert.Equal(110, b.EffectiveBpm!.Value, 6);
        Assert.True(b.IsSynced);
    }

    [Fact]
    public void Half_and_double_tempo_tracks_sync_to_the_nearest_multiple()
    {
        var a = Loaded("A", 90);
        var b = Loaded("B", 175); // salsa contra cumbia: no hace falta ir al 51 %
        b.SyncTo(a);
        Assert.Equal(180.0 / 175, b.Rate, 9);
    }

    [Fact]
    public void Sync_needs_a_grid_on_both_decks()
    {
        var a = Loaded("A", null);
        var b = Loaded("B", 120);
        Assert.False(b.SyncTo(a));
        Assert.False(a.SyncTo(b));
        Assert.False(b.IsSynced);
    }

    [Fact]
    public void Sync_aligns_the_beat_with_the_leader()
    {
        var a = Loaded("A", 120, anchor: 0);    // beats cada 0,5 s
        var b = Loaded("B", 120, anchor: 0.1);
        MoveTo(a, 1.2); // 0,2 s después de un beat
        MoveTo(b, 3.0); // 0,4 s después de un beat
        b.SyncTo(a);
        b.SyncTick();
        Assert.Equal(2.8, b.PositionSeconds, 6);
        Assert.Equal(a.Grid!.SinceBeat(a.PositionSeconds), b.Grid!.SinceBeat(b.PositionSeconds), 6);
    }

    [Fact]
    public void Alignment_takes_the_shortest_way()
    {
        var a = Loaded("A", 120, anchor: 0);
        var b = Loaded("B", 120, anchor: 0);
        MoveTo(a, 1.04); // 0,04 s tras el beat
        MoveTo(b, 2.46); // 0,04 s antes del beat: lo corto es adelantar 0,08 s, no atrasar 0,42
        b.SyncTo(a);
        b.SyncTick();
        Assert.Equal(2.54, b.PositionSeconds, 6);
    }

    [Fact]
    public void Synced_decks_stay_on_the_beat_while_playing()
    {
        var mixer = new Mixer(TestAudio.Rate);
        mixer.DeckA.Load(TestAudio.Ramp(20_000, "A"));
        mixer.DeckB.Load(TestAudio.Ramp(20_000, "B"));
        mixer.DeckA.SetGrid(new BeatGrid(128, 0.05));
        mixer.DeckB.SetGrid(new BeatGrid(120, 0.3));
        MoveTo(mixer.DeckB, 1.0);
        mixer.DeckA.PlayPause();
        mixer.DeckB.PlayPause();
        mixer.DeckB.SyncTo(mixer.DeckA);

        var buf = new float[2000 * 2];
        for (var i = 0; i < 5; i++) mixer.Render(buf, 1000, 2);

        var a = mixer.DeckA;
        var b = mixer.DeckB;
        var sinceA = a.Grid!.SinceBeat(a.PositionSeconds) / a.Rate;
        var sinceB = b.Grid!.SinceBeat(b.PositionSeconds) / b.Rate;
        Assert.Equal(sinceA, sinceB, 1e-6);
        Assert.Equal(128, b.EffectiveBpm!.Value, 6);
    }

    [Fact]
    public void Moving_the_pitch_releases_sync_without_a_jump()
    {
        var a = Loaded("A", 100);
        var b = Loaded("B", 125);
        b.PitchRange = 0.5;
        b.InvertPitch = true;
        b.SyncTo(a); // 0,8 = -20 %
        b.SetPitchFader(0.5); // el fader se mueve un pelo, pero sigue en 0 %
        Assert.False(b.IsSynced);
        Assert.Equal(0.8, b.Rate, 9);          // retenido, sin salto
        Assert.True(b.Status().PitchHeld);
        b.SetPitchFader(0.35);                 // -15 %: aún no ha llegado
        Assert.Equal(0.8, b.Rate, 9);
        b.SetPitchFader(0.29);                 // -21 %: ha pasado por -20 %, el fader manda
        Assert.Equal(0.79, b.Rate, 9);
        Assert.False(b.Status().PitchHeld);
    }

    [Fact]
    public void Unsync_keeps_the_speed_until_the_fader_reaches_it()
    {
        var a = Loaded("A", 100);
        var b = Loaded("B", 125);
        b.SyncTo(a);
        b.Unsync();
        Assert.False(b.IsSynced);
        Assert.Equal(0.8, b.Rate, 9);
    }

    [Fact]
    public void Loading_a_track_clears_grid_and_sync()
    {
        var a = Loaded("A", 100);
        var b = Loaded("B", 125);
        b.SyncTo(a);
        b.Load(TestAudio.Ramp(100));
        Assert.Null(b.Grid);
        Assert.False(b.IsSynced);
    }

    [Fact]
    public void Grid_edits()
    {
        var d = Loaded("A", 90, anchor: 0.2);
        d.ShiftGrid(0.01);
        Assert.Equal(0.21, d.Grid!.Anchor, 9);
        d.ScaleBpm(2);
        Assert.Equal(180, d.Grid!.Bpm, 9);
        MoveTo(d, 1.0);
        d.SetBeatHere();
        Assert.Equal(1.0, d.Grid!.Anchor, 6);
        Assert.Equal(0, d.Status().Beat!.Value, 6);
    }
}

public class KeylockTests
{
    private const int Rate = 44100;

    private static AudioTrack Sine(double freq, double seconds)
    {
        var frames = (int)(seconds * Rate);
        var s = new float[frames * 2];
        for (var i = 0; i < frames; i++)
        {
            var v = (float)(0.5 * Math.Sin(2 * Math.PI * freq * i / Rate));
            s[i * 2] = v;
            s[i * 2 + 1] = v;
        }
        return new AudioTrack("Seno", "seno.wav", s, Rate);
    }

    /// <summary>Frecuencia por cruces por cero, saltándose el arranque del estirador.</summary>
    private static double Frequency(float[] stereo, int skipFrames)
    {
        var crossings = 0;
        var frames = stereo.Length / 2;
        for (var i = skipFrames + 1; i < frames; i++)
        {
            if (stereo[(i - 1) * 2] < 0 && stereo[i * 2] >= 0) crossings++;
        }
        return crossings / ((double)(frames - skipFrames) / Rate);
    }

    private static float[] Play(Deck d, double seconds)
    {
        d.PlayPause();
        var total = (int)(seconds * Rate);
        var all = new float[total * 2];
        var block = new float[512 * 2];
        for (var f = 0; f < total; f += 512)
        {
            var n = Math.Min(512, total - f);
            d.Render(block, n);
            block.AsSpan(0, n * 2).CopyTo(all.AsSpan(f * 2));
        }
        return all;
    }

    private static Deck Fast(bool keylock)
    {
        var d = new Deck("A", Rate, new SoundTouchStretcher(Rate)) { PitchRange = 0.5, InvertPitch = true, Keylock = keylock };
        d.Load(Sine(440, 4));
        d.SetPitchFader(0.75); // +25 %
        return d;
    }

    [Fact]
    public void Without_keylock_speed_changes_the_pitch()
    {
        var audio = Play(Fast(keylock: false), 1.0);
        Assert.InRange(Frequency(audio, Rate / 10), 540, 560);
    }

    [Fact]
    public void Keylock_keeps_the_pitch_and_the_speed()
    {
        var d = Fast(keylock: true);
        var audio = Play(d, 1.0);
        Assert.InRange(Frequency(audio, Rate / 5), 430, 450);
        Assert.InRange(d.PositionSeconds, 1.24, 1.26); // la pista avanzó un 25 % más rápido
    }

    [Fact]
    public void Keylock_restarts_cleanly_after_a_jump()
    {
        var d = Fast(keylock: true);
        Play(d, 0.5);
        d.CuePressed(); // sonando: vuelve al cue (0) y para
        Assert.Equal(0, d.PositionSeconds, 6);
        var audio = Play(d, 0.5);
        Assert.InRange(Frequency(audio, Rate / 5), 430, 450);
        Assert.InRange(d.PositionSeconds, 0.6, 0.65);
    }

    [Fact]
    public void Keylock_needs_a_stretcher()
    {
        var d = new Deck("A", Rate) { Keylock = true };
        Assert.False(d.Keylock);
    }

    [Fact]
    public void Track_end_stops_a_keylocked_deck()
    {
        var d = new Deck("A", Rate, new SoundTouchStretcher(Rate)) { Keylock = true };
        d.Load(Sine(440, 0.3));
        Play(d, 0.6);
        Assert.False(d.IsPlaying);
    }
}

public class DjEngineSyncTests
{
    private sealed class FakeDecoder : ITrackDecoder
    {
        public Task<AudioTrack> DecodeAsync(string path, int sampleRate, CancellationToken ct = default) =>
            Task.FromResult(TestAudio.Ramp(10_000, Path.GetFileNameWithoutExtension(path)));
    }

    /// <summary>Analizador falso: la cumbia va a 95 y la salsa a 100 (ya plegada).</summary>
    private static BeatGrid? Analyze(AudioTrack track, CancellationToken ct) => track.Title switch
    {
        "Cumbia" => new BeatGrid(95, 0.1),
        "Salsa" => new BeatGrid(100, 0.2),
        _ => null
    };

    private static async Task<DjEngine> Loaded()
    {
        var e = new DjEngine(new Mixer(TestAudio.Rate, rate => new SoundTouchStretcher(rate)),
            new TrackLibrary(["Cumbia.mp3", "Salsa.mp3", "Silencio.mp3"]), new FakeDecoder(), analyzer: Analyze);
        await e.LoadSelectedAsync("a");
        e.Library.Move(1);
        await e.LoadSelectedAsync("b");
        return e;
    }

    private static void Tap(DjEngine e, string id)
    {
        e.Handle(ControlEvent.Button(id, true));
        e.Handle(ControlEvent.Button(id, false));
    }

    [Fact]
    public async Task Loading_detects_the_bpm()
    {
        using var e = await Loaded();
        Assert.Equal(95, e.Mixer.DeckA.Status().Bpm);
        Assert.Equal(100, e.Mixer.DeckB.Status().Bpm);
        Assert.False(e.Mixer.DeckA.IsAnalyzing);
        Assert.Contains("100.00 BPM", e.Notice?.Replace(',', '.'));
    }

    [Fact]
    public async Task Sync_button_toggles_sync_with_the_other_deck()
    {
        using var e = await Loaded();
        Tap(e, "deck.b.sync");
        Assert.True(e.Mixer.DeckB.IsSynced);
        Assert.Equal(95, e.Mixer.DeckB.EffectiveBpm!.Value, 6);
        Tap(e, "deck.b.sync");
        Assert.False(e.Mixer.DeckB.IsSynced);
    }

    [Fact]
    public async Task Syncing_the_leader_swaps_who_follows()
    {
        using var e = await Loaded();
        Tap(e, "deck.b.sync");
        Tap(e, "deck.a.sync");
        Assert.True(e.Mixer.DeckA.IsSynced);
        Assert.False(e.Mixer.DeckB.IsSynced);
    }

    [Fact]
    public async Task Track_without_bpm_cannot_sync()
    {
        using var e = await Loaded();
        e.Library.Move(1);
        await e.LoadSelectedAsync("a"); // Silencio: sin rejilla
        Assert.Null(e.Mixer.DeckA.Grid);
        Tap(e, "deck.b.sync");
        Assert.False(e.Mixer.DeckB.IsSynced);
        Assert.Contains("no tiene BPM", e.Notice);
    }

    [Fact]
    public async Task Holding_sync_and_turning_the_jog_moves_the_grid_instead()
    {
        using var e = await Loaded();
        var before = e.Mixer.DeckA.PositionSeconds;
        e.Handle(ControlEvent.Button("deck.a.sync", true));
        e.Handle(ControlEvent.Encoder("deck.a.jog", 5));
        e.Handle(ControlEvent.Button("deck.a.sync", false));
        Assert.Equal(0.1 + 5 * DjEngine.GridSecondsPerTick, e.Mixer.DeckA.Grid!.Anchor, 9);
        Assert.Equal(before, e.Mixer.DeckA.PositionSeconds);
        Assert.False(e.Mixer.DeckA.IsSynced);
    }

    [Fact]
    public async Task Pads_fix_the_grid_and_toggle_keylock()
    {
        using var e = await Loaded();
        Tap(e, "deck.a.pad2");
        Assert.Equal(47.5, e.Mixer.DeckA.Grid!.Bpm, 9);
        Tap(e, "deck.a.pad3");
        Assert.Equal(95, e.Mixer.DeckA.Grid!.Bpm, 9);
        Tap(e, "deck.a.pad1");
        Assert.True(e.Mixer.DeckA.Keylock);
        Tap(e, "deck.a.pad1");
        Assert.False(e.Mixer.DeckA.Keylock);
        e.Handle(ControlEvent.Encoder("deck.a.jog", 50)); // parado: avanza 1 s
        Tap(e, "deck.a.pad4");
        Assert.Equal(1.0, e.Mixer.DeckA.Grid!.Anchor, 6);
    }

    [Fact]
    public async Task Moving_the_pitch_fader_releases_sync()
    {
        using var e = await Loaded();
        Tap(e, "deck.b.sync");
        e.Handle(ControlEvent.Fader("deck.b.pitch", 0.4));
        Assert.False(e.Mixer.DeckB.IsSynced);
        Assert.Equal(0.95, e.Mixer.DeckB.Rate, 9); // retenido en la velocidad del sync
    }
}
