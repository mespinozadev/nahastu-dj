using DjApp.Core.Audio;
using DjApp.Core.Controls;
using DjApp.Core.Engine;
using DjApp.Core.Library;
using DjApp.Core.Midi;

namespace DjApp.Core.Tests;

internal static class TestAudio
{
    public const int Rate = 1000;

    /// <summary>Pista donde cada frame vale su índice (L) y su negativo (R): así se ve exactamente qué sonó.</summary>
    public static AudioTrack Ramp(int frames, string title = "Rampa")
    {
        var s = new float[frames * 2];
        for (var i = 0; i < frames; i++)
        {
            s[i * 2] = i;
            s[i * 2 + 1] = -i;
        }
        return new AudioTrack(title, $"{title}.wav", s, Rate);
    }

    public static AudioTrack Constant(int frames, float value)
    {
        var s = new float[frames * 2];
        Array.Fill(s, value);
        return new AudioTrack("Constante", "c.wav", s, Rate);
    }

    public static float[] Render(Deck deck, int frames)
    {
        var buf = new float[frames * 2];
        deck.Render(buf, frames);
        return buf;
    }
}

public class DeckTests
{
    private static Deck Loaded(AudioTrack? track = null)
    {
        var d = new Deck("A", TestAudio.Rate);
        d.Load(track ?? TestAudio.Ramp(1000));
        return d;
    }

    [Fact]
    public void Stopped_deck_is_silent()
    {
        var d = Loaded();
        Assert.True(TestAudio.Render(d, 10).All(x => x == 0));
    }

    [Fact]
    public void Playing_at_centre_pitch_reads_frames_in_order()
    {
        var d = Loaded();
        d.PlayPause();
        var buf = TestAudio.Render(d, 4);
        Assert.Equal(new float[] { 0, 0, 1, -1, 2, -2, 3, -3 }, buf);
    }

    [Fact]
    public void Pitch_fader_changes_speed()
    {
        var d = Loaded();
        d.PitchRange = 0.5;
        d.InvertPitch = true;
        d.SetPitchFader(1.0); // +50 %
        Assert.Equal(1.5, d.Rate, 6);
        d.PlayPause();
        var buf = TestAudio.Render(d, 3);
        Assert.Equal(new float[] { 0, 0, 1.5f, -1.5f, 3, -3 }, buf);
    }

    [Fact]
    public void Default_pitch_direction_slows_down_when_fader_goes_up()
    {
        var d = Loaded();
        d.SetPitchFader(1.0);
        Assert.Equal(0.92, d.Rate, 6);
    }

    [Fact]
    public void Track_end_stops_the_deck()
    {
        var d = Loaded(TestAudio.Ramp(5));
        d.PlayPause();
        TestAudio.Render(d, 10);
        Assert.False(d.IsPlaying);
    }

    [Fact]
    public void Cue_while_paused_sets_point_and_previews_while_held()
    {
        var d = Loaded();
        d.Jog(10); // parado: avanza 10 × 0,02 s = 200 frames
        Assert.Equal(TimeSpan.FromSeconds(0.2), d.Status().Position);

        d.CuePressed();
        Assert.True(d.IsPlaying);
        TestAudio.Render(d, 50);
        d.CueReleased();

        Assert.False(d.IsPlaying);
        Assert.Equal(TimeSpan.FromSeconds(0.2), d.Status().Position);
        Assert.Equal(TimeSpan.FromSeconds(0.2), d.Status().CuePoint);
    }

    [Fact]
    public void Cue_while_playing_returns_to_cue_and_pauses()
    {
        var d = Loaded();
        d.PlayPause();
        TestAudio.Render(d, 300);
        d.CuePressed();
        Assert.False(d.IsPlaying);
        Assert.Equal(TimeSpan.Zero, d.Status().Position);
    }

    [Fact]
    public void Play_during_cue_preview_keeps_playing_after_release()
    {
        var d = Loaded();
        d.CuePressed();
        d.PlayPause();
        d.CueReleased();
        Assert.True(d.IsPlaying);
    }

    [Fact]
    public void Jog_while_playing_bends_speed_then_settles()
    {
        var d = Loaded(TestAudio.Ramp(100_000));
        d.PlayPause();
        d.Jog(10);
        var first = TestAudio.Render(d, 2);
        Assert.True(first[2] > 1.0f);

        for (var i = 0; i < 200; i++) TestAudio.Render(d, 10);
        var later = TestAudio.Render(d, 2);
        Assert.Equal(1.0f, later[2] - later[0], 3);
    }

    [Fact]
    public void Gain_knob_centre_is_unity_and_zero_is_silence()
    {
        Assert.Equal(1.0, Deck.GainToLinear(0.5), 6);
        Assert.Equal(0.0, Deck.GainToLinear(0), 6);
    }

    [Fact]
    public void Track_at_wrong_sample_rate_is_rejected()
    {
        var d = new Deck("A", 48000);
        Assert.Throws<ArgumentException>(() => d.Load(TestAudio.Ramp(10)));
    }
}

public class ShelfFilterTests
{
    [Fact]
    public void Knob_mapping()
    {
        Assert.Equal(0, ShelfFilter.KnobToDb(0.5), 6);
        Assert.Equal(6, ShelfFilter.KnobToDb(1), 6);
        Assert.Equal(-26, ShelfFilter.KnobToDb(0), 6);
    }

    [Fact]
    public void Low_shelf_cuts_bass_and_leaves_treble()
    {
        var f = ShelfFilter.LowShelf(48000);
        f.SetGainDb(-12);
        Assert.Equal(-12, 20 * Math.Log10(f.MagnitudeAt(20)), 0);
        Assert.Equal(0, 20 * Math.Log10(f.MagnitudeAt(15000)), 0);
    }

    [Fact]
    public void High_shelf_boosts_treble_and_leaves_bass()
    {
        var f = ShelfFilter.HighShelf(48000);
        f.SetGainDb(6);
        Assert.Equal(6, 20 * Math.Log10(f.MagnitudeAt(18000)), 0);
        Assert.Equal(0, 20 * Math.Log10(f.MagnitudeAt(30)), 0);
    }

    [Fact]
    public void Processing_dc_through_low_shelf_settles_at_its_gain()
    {
        var f = ShelfFilter.LowShelf(48000);
        f.SetGainDb(-6);
        var buf = new float[48000 * 2];
        Array.Fill(buf, 1f);
        f.Process(buf);
        Assert.Equal(Math.Pow(10, -6 / 20.0), buf[^1], 3);
    }
}

public class MixerTests
{
    [Theory]
    [InlineData(0.0, 1.0, 0.0)]
    [InlineData(0.5, 1.0, 1.0)]
    [InlineData(1.0, 0.0, 1.0)]
    [InlineData(0.75, 0.5, 1.0)]
    public void Crossfader_curve(double position, double a, double b)
    {
        var (ga, gb) = Mixer.CrossfaderGains(position);
        Assert.Equal(a, ga, 6);
        Assert.Equal(b, gb, 6);
    }

    private static Mixer WithConstantDecks(float a, float b)
    {
        var m = new Mixer(TestAudio.Rate) { MasterGain = 1, HeadGain = 1 };
        m.DeckA.Load(TestAudio.Constant(100, a));
        m.DeckB.Load(TestAudio.Constant(100, b));
        m.DeckA.PlayPause();
        m.DeckB.PlayPause();
        return m;
    }

    [Fact]
    public void Master_sums_decks_through_faders_and_crossfader()
    {
        var m = WithConstantDecks(0.2f, 0.3f);
        m.Crossfader = 0.5;
        var out2 = new float[4];
        m.Render(out2, 2, 2);
        Assert.Equal(0.5f, out2[0], 5);

        m.Crossfader = 0;
        m.Render(out2, 2, 2);
        Assert.Equal(0.2f, out2[0], 5);

        m.DeckA.Volume = 0;
        m.Render(out2, 2, 2);
        Assert.Equal(0f, out2[0], 5);
    }

    [Fact]
    public void Four_channel_card_gets_headphones_on_3_and_4()
    {
        var m = WithConstantDecks(0.2f, 0.3f);
        m.Crossfader = 0; // master: solo A
        m.DeckB.Volume = 0;
        m.DeckA.Pfl = false;
        m.DeckB.Pfl = true; // auriculares: solo B, aunque su fader esté abajo
        m.HeadMix = 0;

        var buf = new float[2 * 4];
        m.Render(buf, 2, 4);

        Assert.Equal(0.2f, buf[0], 5); // master L
        Assert.Equal(0.3f, buf[2], 5); // auriculares L
        Assert.Equal(0.3f, buf[3], 5); // auriculares R
    }

    [Fact]
    public void Both_decks_start_in_the_headphones_like_the_party_mix()
    {
        var m = WithConstantDecks(0.2f, 0.3f);
        m.HeadMix = 0;
        Assert.True(m.DeckA.Pfl);
        Assert.True(m.DeckB.Pfl);

        var buf = new float[2 * 4];
        m.Render(buf, 2, 4);
        Assert.Equal(0.5f, buf[2], 5); // los dos en los cascos desde el principio

        m.DeckA.Pfl = false;
        m.Render(buf, 2, 4);
        Assert.Equal(0.3f, buf[2], 5); // apagar A en el PFL lo quita de verdad de los cascos
    }

    [Fact]
    public void Two_channel_card_has_no_headphone_output()
    {
        var m = WithConstantDecks(0.2f, 0.3f);
        var buf = new float[2 * 2];
        m.Render(buf, 2, 2);
        Assert.Equal(0.5f, buf[0], 5);
    }

    [Fact]
    public void Output_is_clipped_to_full_scale()
    {
        var m = WithConstantDecks(0.9f, 0.9f);
        var buf = new float[4];
        m.Render(buf, 2, 2);
        Assert.Equal(1f, buf[0], 5);
    }
}

public class TrackLibraryTests
{
    [Fact]
    public void Keeps_audio_files_sorted_and_clamps_cursor()
    {
        var lib = new TrackLibrary(["z/Salsa.mp3", "a/cover.jpg", "b/Bachata.flac", "Cumbia.WAV"]);
        Assert.Equal(["b/Bachata.flac", "Cumbia.WAV", "z/Salsa.mp3"], lib.Items);
        lib.Move(-5);
        Assert.Equal("b/Bachata.flac", lib.Selected);
        lib.Move(10);
        Assert.Equal("z/Salsa.mp3", lib.Selected);
    }

    [Fact]
    public void Empty_library_has_no_selection()
    {
        var lib = new TrackLibrary([]);
        lib.Move(1);
        Assert.Null(lib.Selected);
    }
}

public class PartyMixDefaultsTests
{
    private static readonly MappingResolver Resolver = new(PartyMixDefaults.Mapping);

    [Theory]
    [InlineData(0x90, 0x00, 127, "deck.a.play")]
    [InlineData(0x91, 0x00, 127, "deck.b.play")]
    [InlineData(0x90, 0x01, 127, "deck.a.cue")]
    [InlineData(0x91, 0x1B, 127, "deck.b.pfl")]
    [InlineData(0x94, 0x14, 127, "deck.a.pad1")]
    [InlineData(0x95, 0x17, 127, "deck.b.pad4")]
    [InlineData(0x9F, 0x02, 127, "deck.a.load")]
    [InlineData(0x9F, 0x03, 127, "deck.b.load")]
    [InlineData(0xBF, 0x08, 64, "mixer.crossfader")]
    [InlineData(0xB0, 0x1C, 64, "deck.a.volume")]
    [InlineData(0xB1, 0x09, 64, "deck.b.pitch")]
    [InlineData(0xBF, 0x0A, 64, "master.gain")]
    public void Real_party_mix_messages_resolve(int status, int number, int value, string expected)
    {
        var e = Resolver.Resolve(MidiMessage.FromBytes((byte)status, (byte)number, (byte)value));
        Assert.Equal(expected, e!.Value.ControlId);
    }

    [Theory]
    [InlineData(0x81, 0x1B, 0x00, false)] // note off: el PFL de B se apaga
    [InlineData(0x91, 0x1B, 0x00, false)] // note on con velocidad 0: también apagado
    [InlineData(0x91, 0x1B, 0x7F, true)]
    public void Pfl_switch_message_carries_its_state(int status, int number, int value, bool on)
    {
        var e = Resolver.Resolve(MidiMessage.FromBytes((byte)status, (byte)number, (byte)value));
        Assert.Equal("deck.b.pfl", e!.Value.ControlId);
        Assert.Equal(on, e.Value.Pressed);
    }

    [Fact]
    public void Jog_wheel_turns_are_relative()
    {
        var e = Resolver.Resolve(MidiMessage.FromBytes(0xB0, 0x06, 0x7F));
        Assert.Equal(-1, e!.Value.Delta);
    }

    [Fact]
    public void Leds_light_at_127_and_dim_at_1()
    {
        Assert.Equal(new MidiMessage(MidiMessageType.NoteOn, 1, 0x00, 127), Resolver.LedMessage("deck.a.play", true));
        Assert.Equal(new MidiMessage(MidiMessageType.NoteOn, 1, 0x00, 1), Resolver.LedMessage("deck.a.play", false));
    }

    [Fact]
    public void Every_mapped_control_is_in_the_catalog()
    {
        foreach (var c in PartyMixDefaults.Mapping.Controls)
        {
            Assert.Equal(c.Control, ControlCatalog.Find(c.Id)!.Kind);
        }
    }
}

public class DjEngineTests
{
    private sealed class FakeDecoder : ITrackDecoder
    {
        public Task<AudioTrack> DecodeAsync(string path, int sampleRate, CancellationToken ct = default) =>
            Task.FromResult(new AudioTrack(Path.GetFileNameWithoutExtension(path), path, new float[sampleRate * 2 * 3], sampleRate));
    }

    private sealed class FailingDecoder : ITrackDecoder
    {
        public Task<AudioTrack> DecodeAsync(string path, int sampleRate, CancellationToken ct = default) =>
            Task.FromException<AudioTrack>(new InvalidDataException("archivo dañado"));
    }

    private static DjEngine Engine(ITrackDecoder? decoder = null) =>
        new(new Mixer(TestAudio.Rate), new TrackLibrary(["Cumbia.mp3", "Salsa.mp3"]), decoder ?? new FakeDecoder());

    private static readonly MappingResolver PartyMix = new(PartyMixDefaults.Mapping);

    private static void Midi(DjEngine e, int status, int number, int value) =>
        e.Handle(PartyMix.Resolve(MidiMessage.FromBytes((byte)status, (byte)number, (byte)value))!.Value);

    [Fact]
    public void Pfl_follows_the_party_mix_switch_without_toggling_twice()
    {
        using var e = Engine();
        Assert.True(e.Mixer.DeckA.Pfl); // la mesa arranca con los dos PFL encendidos
        Assert.True(e.Mixer.DeckB.Pfl);

        Midi(e, 0x80, 0x1B, 0x00); // apagar A en la mesa (note off)
        Assert.False(e.Mixer.DeckA.Pfl);
        Assert.True(e.Mixer.DeckB.Pfl);

        Midi(e, 0x90, 0x1B, 0x7F); // encenderlo otra vez (note on)
        Assert.True(e.Mixer.DeckA.Pfl);
        Midi(e, 0x90, 0x1B, 0x7F); // un note on repetido no lo vuelve a apagar
        Assert.True(e.Mixer.DeckA.Pfl);

        Midi(e, 0x80, 0x1B, 0x00);
        Midi(e, 0x80, 0x1B, 0x00); // ni un note off repetido lo enciende
        Assert.False(e.Mixer.DeckA.Pfl);
    }

    [Fact]
    public void Pfl_screen_button_toggles_the_real_state_and_the_switch_wins_afterwards()
    {
        using var e = Engine();
        e.TogglePfl("b");
        Assert.False(e.Mixer.DeckB.Pfl);
        e.TogglePfl("b");
        Assert.True(e.Mixer.DeckB.Pfl);

        e.TogglePfl("b"); // apagado desde la pantalla…
        Midi(e, 0x91, 0x1B, 0x7F); // …y la mesa lo enciende: manda lo que dice la mesa
        Assert.True(e.Mixer.DeckB.Pfl);
    }

    [Fact]
    public async Task Browse_and_load_puts_selected_track_on_the_deck()
    {
        using var e = Engine();
        e.Handle(ControlEvent.Encoder("browse.encoder", 1));
        e.Handle(ControlEvent.Button("deck.b.load", true));
        await Task.Delay(50);
        Assert.Equal("Salsa", e.Mixer.DeckB.Status().Title);
    }

    [Fact]
    public async Task Play_button_starts_the_deck()
    {
        using var e = Engine();
        await e.LoadSelectedAsync("a");
        e.Handle(ControlEvent.Button("deck.a.play", true));
        e.Handle(ControlEvent.Button("deck.a.play", false));
        Assert.True(e.Mixer.DeckA.IsPlaying);
    }

    [Fact]
    public async Task Cannot_load_over_a_playing_deck()
    {
        using var e = Engine();
        await e.LoadSelectedAsync("a");
        e.Handle(ControlEvent.Button("deck.a.play", true));
        e.Library.Move(1);
        await e.LoadSelectedAsync("a");
        Assert.Equal("Cumbia", e.Mixer.DeckA.Status().Title);
        Assert.Contains("sonando", e.Notice);
    }

    [Fact]
    public async Task Decoder_error_is_reported_not_thrown()
    {
        using var e = Engine(new FailingDecoder());
        await e.LoadSelectedAsync("a");
        Assert.Contains("archivo dañado", e.Notice);
        Assert.False(e.Mixer.DeckA.IsLoading);
    }

    [Fact]
    public async Task Failed_replacement_keeps_the_previous_track_on_deck_b()
    {
        using var e = Engine(new PickyDecoder());
        await e.LoadAsync("b", "Salsa.mp3");
        await e.LoadAsync("b", "Roto.m4a");
        Assert.Equal("Salsa", e.Mixer.DeckB.Status().Title);
        Assert.False(e.Mixer.DeckB.IsLoading);
        Assert.Contains("no se pudo cargar", e.Notice);
        Assert.Contains("Sigue cargada «Salsa»", e.Notice);
    }

    /// <summary>Falla con los .m4a, como Media Foundation con un archivo que no reconoce.</summary>
    private sealed class PickyDecoder : ITrackDecoder
    {
        public Task<AudioTrack> DecodeAsync(string path, int sampleRate, CancellationToken ct = default) =>
            path.EndsWith(".m4a")
                ? Task.FromException<AudioTrack>(new NotSupportedException("Windows no reconoce el contenido."))
                : new FakeDecoder().DecodeAsync(path, sampleRate, ct);
    }

    [Fact]
    public void Faders_reach_the_mixer()
    {
        using var e = Engine();
        e.Handle(ControlEvent.Fader("mixer.crossfader", 0.25));
        e.Handle(ControlEvent.Fader("deck.a.volume", 0.6));
        e.Handle(ControlEvent.Button("deck.b.pfl", true));
        Assert.Equal(0.25, e.Mixer.Crossfader);
        Assert.Equal(0.6, e.Mixer.DeckA.Volume);
        Assert.True(e.Mixer.DeckB.Pfl);
    }
}

public class WaveformTests
{
    [Fact]
    public void Peaks_and_lows_per_bin()
    {
        // 1 s de silencio, 1 s de agudo (2 kHz) y 1 s de grave (50 Hz), a 8 kHz.
        const int rate = 8000;
        var s = new float[rate * 3 * 2];
        for (var i = 0; i < rate; i++)
        {
            var hi = (float)(0.8 * Math.Sin(2 * Math.PI * 2000 * i / rate));
            var lo = (float)(0.8 * Math.Sin(2 * Math.PI * 50 * i / rate));
            s[(rate + i) * 2] = s[(rate + i) * 2 + 1] = hi;
            s[(2 * rate + i) * 2] = s[(2 * rate + i) * 2 + 1] = lo;
        }
        var w = Waveform.From(new AudioTrack("t", "t.wav", s, rate), binsPerSecond: 100);

        Assert.Equal(300, w.Count);
        Assert.Equal(100, w.BinsPerSecond);
        Assert.Equal(0, w.Peaks[50]);
        Assert.Equal(0.8, w.Peaks[150], 2);
        Assert.True(w.Lows[150] < 0.05, $"agudo en graves: {w.Lows[150]}");
        Assert.True(w.Lows[250] > 0.6, $"grave en graves: {w.Lows[250]}");
        Assert.Equal(150, w.BinAt(1.5));

        var (peaks, lows) = w.Overview(3);
        Assert.Equal([0f, 0.8f, 0.8f], peaks.Select(p => (float)Math.Round(p, 2)));
        Assert.True(lows[2] > lows[1]);
    }

    [Fact]
    public void Empty_track_gives_empty_overview()
    {
        Assert.Empty(Waveform.Empty.Overview(10).Peaks);
    }
}

public class MixerMeterTests
{
    [Fact]
    public void Peaks_are_taken_pre_fader_per_channel_and_post_mix_on_master()
    {
        var mixer = new Mixer(TestAudio.Rate);
        mixer.DeckA.Load(TestAudio.Constant(1000, 0.5f));
        mixer.DeckA.PlayPause();
        mixer.DeckA.Volume = 0.5; // el fader baja el master, no el medidor del canal
        var buf = new float[100 * 2];
        mixer.Render(buf, 100, 2);

        var p = mixer.TakePeaks();
        Assert.Equal(0.5f, p.A, 3);
        Assert.Equal(0f, p.B);
        Assert.Equal(0.5f * 0.25f * 0.64f, p.Master, 3); // vol 0,5² · master 0,8²
        Assert.Equal(default, mixer.TakePeaks()); // leer los pone a cero
    }
}
