using DjApp.Core.Audio;
using DjApp.Core.Controls;
using DjApp.UI.ViewModels;

namespace DjApp.UI.Tests;

public class DeckViewModelTests
{
    [Fact]
    public async Task Empty_deck_invites_to_load()
    {
        using var demo = new Demo();
        var vm = new MainViewModel(demo.Engine, demo.Session);
        vm.Tick(DateTime.Now);
        Assert.Equal("Sin pista", vm.DeckA.Title);
        Assert.Equal("Vacío", vm.DeckA.Status);
        Assert.False(vm.DeckA.IsLoaded);
        Assert.Equal("—", vm.DeckA.Bpm);
        Assert.Null(vm.DeckA.Waveform);
        await Task.CompletedTask;
    }

    [Fact]
    public async Task Loaded_track_shows_tags_bpm_key_and_waveform()
    {
        using var demo = new Demo();
        await demo.Engine.LoadAsync("a", Demo.Path("noche.mp3"));
        var vm = new MainViewModel(demo.Engine, demo.Session);
        vm.Tick(DateTime.Now);
        await vm.DeckA.WaveformReady;
        vm.Tick(DateTime.Now);

        var d = vm.DeckA;
        Assert.Equal("Noche en Barranquilla", d.Title);
        Assert.Equal("Los del Puerto · Cumbia", d.Subtitle);
        Assert.Equal("96.0", d.Bpm);
        Assert.Equal("8A", d.Key);
        Assert.Equal("BPM · 8A", d.BpmCaption);
        Assert.Equal("0:00", d.Elapsed);
        Assert.Equal("−4:20", d.Remaining);
        Assert.Equal("Parado", d.Status);
        Assert.NotNull(d.Waveform);
        Assert.Equal(260, d.Waveform!.Duration.TotalSeconds, 1);
        Assert.Equal(3, d.BeatInBar); // la rejilla empieza en 0,05 s: en el 0 aún va por el último beat
    }

    [Fact]
    public async Task Buttons_reach_the_engine_like_the_controller()
    {
        using var demo = new Demo();
        await demo.Engine.LoadAsync("a", Demo.Path("noche.mp3"));
        await demo.Engine.LoadAsync("b", Demo.Path("ausencia.mp3"));
        var vm = new MainViewModel(demo.Engine, demo.Session);

        vm.DeckA.PlayCommand.Execute(null);
        vm.DeckB.SyncCommand.Execute(null);
        vm.DeckB.KeylockCommand.Execute(null);
        vm.DeckA.PflCommand.Execute(null);
        vm.Tick(DateTime.Now);

        Assert.True(vm.DeckA.IsPlaying);
        Assert.Equal("Sonando", vm.DeckA.Status);
        Assert.True(vm.DeckB.IsSynced);
        Assert.True(vm.DeckB.Keylock);
        Assert.True(vm.DeckB.Pads[0].IsOn); // pad 1 = keylock, encendido
        Assert.Equal("SYNC · KEYLOCK", vm.DeckB.Badges);
        Assert.Equal("96.0", vm.DeckB.Bpm); // sigue al A
        Assert.Contains("orig. 94.5", vm.DeckB.BpmCaption);
        Assert.Equal("+1.6 %", vm.DeckB.Pitch);
        Assert.False(vm.DeckA.Pfl); // empezaba encendido: pulsar lo apaga
        Assert.False(demo.Mixer.DeckA.Pfl);

        vm.DeckA.HalfBpmCommand.Execute(null);
        vm.Tick(DateTime.Now);
        Assert.Equal("48.0", vm.DeckA.Bpm);
        Assert.Equal(48, demo.Library.Find(Demo.Path("noche.mp3"))!.Bpm); // se guarda, como desde la mesa
    }

    [Fact]
    public void Pfl_button_always_shows_what_the_headphones_get()
    {
        using var demo = new Demo();
        var vm = new MainViewModel(demo.Engine, demo.Session);
        vm.Tick(DateTime.Now);
        Assert.True(vm.DeckA.Pfl); // encendidos al arrancar, como en la mesa
        Assert.True(vm.DeckB.Pfl);

        for (var i = 0; i < 4; i++) // pantalla, mesa, pantalla, mesa: el botón y los cascos nunca se desfasan
        {
            if (i % 2 == 0) vm.DeckB.PflCommand.Execute(null);
            else demo.Engine.Handle(ControlEvent.Button("deck.b.pfl", !demo.Mixer.DeckB.Pfl));
            vm.Tick(DateTime.Now);
            Assert.Equal(demo.Mixer.DeckB.Pfl, vm.DeckB.Pfl);
            Assert.Equal(i % 2 == 0, !vm.DeckB.Pfl);
        }
        Assert.True(vm.DeckA.Pfl); // el otro deck no se toca
    }

    [Fact]
    public async Task Last_seconds_raise_the_end_warning()
    {
        using var demo = new Demo();
        await demo.Engine.LoadAsync("a", Demo.Path("malecon.mp3"));
        var deck = demo.Mixer.DeckA;
        deck.SetCue(211 - 20);
        var vm = new MainViewModel(demo.Engine, demo.Session);
        vm.Tick(DateTime.Now);
        Assert.False(vm.DeckA.IsEnding); // parado: no avisa

        vm.DeckA.PlayCommand.Execute(null);
        demo.Advance(0.5);
        vm.Tick(DateTime.Now);
        Assert.True(vm.DeckA.IsEnding);
        Assert.StartsWith("−0:1", vm.DeckA.Remaining);
    }

    [Fact]
    public async Task Meter_follows_peaks_and_falls_slowly()
    {
        using var demo = new Demo();
        await demo.Engine.LoadAsync("a", Demo.Path("noche.mp3"));
        var vm = new MainViewModel(demo.Engine, demo.Session);
        vm.DeckA.PlayCommand.Execute(null);
        demo.Advance(1);
        vm.Tick(DateTime.Now);
        var level = vm.DeckA.Level;
        Assert.True(level > 0.5, $"nivel {level}");
        Assert.Equal(0, vm.DeckB.Level);
        Assert.True(vm.Mixer.MasterLevel > 0.5);
    }
}

public class MixerViewModelTests
{
    [Fact]
    public void Crossfader_from_the_mouse_moves_the_mixer_and_follows_the_controller()
    {
        using var demo = new Demo();
        var vm = new MainViewModel(demo.Engine, demo.Session);
        vm.Mixer.Crossfader = 0.2;
        Assert.Equal(0.2, demo.Mixer.Crossfader);

        demo.Engine.Handle(ControlEvent.Fader("mixer.crossfader", 0.9));
        vm.Tick(DateTime.Now);
        Assert.Equal(0.9, vm.Mixer.Crossfader);
    }

    private static DeckStatus Playing(double beat, double bpm) =>
        new("A", "x", false, true, false, TimeSpan.Zero, TimeSpan.FromMinutes(3), 0, 1, false, TimeSpan.Zero, bpm, bpm, beat);

    [Theory]
    [InlineData(10.00, 20.00, "en fase", true)]
    [InlineData(10.01, 7.00, "en fase", true)]      // 0,01 beats a 96 BPM = 6 ms
    [InlineData(10.20, 20.00, "A adelantado 125 ms", false)]
    [InlineData(9.80, 20.00, "A atrasado 125 ms", false)]
    [InlineData(10.90, 3.10, "A atrasado 125 ms", false)] // se compara con el beat más cercano
    public void Phase_compares_where_each_deck_is_in_its_beat(double a, double b, string text, bool inPhase)
    {
        var (t, ok) = MixerViewModel.PhaseOf(Playing(a, 96), Playing(b, 96));
        Assert.Equal(text, t);
        Assert.Equal(inPhase, ok);
    }

    [Fact]
    public void Phase_needs_both_decks_playing_at_the_same_tempo()
    {
        Assert.Null(MixerViewModel.PhaseOf(Playing(1, 96), Playing(1, 96) with { IsPlaying = false }).Text);
        Assert.Null(MixerViewModel.PhaseOf(Playing(1, 96), Playing(1, 96) with { Beat = null }).Text);
        Assert.Equal("tempos distintos", MixerViewModel.PhaseOf(Playing(1, 96), Playing(1, 100)).Text);
    }
}

public class LibraryViewModelTests
{
    [Fact]
    public void Rows_show_the_library_and_follow_the_encoder()
    {
        using var demo = new Demo();
        var vm = new MainViewModel(demo.Engine, demo.Session);
        vm.Tick(DateTime.Now);
        var lib = vm.Library;
        Assert.Equal(Demo.Songs.Length, lib.Rows.Count);
        Assert.Equal("Amanecer en Santo Domingo", lib.Rows[0].Title); // orden por título
        Assert.Equal(0, lib.SelectedIndex);
        Assert.Equal("Biblioteca · 9 pistas · orden: título", lib.Header);

        demo.Engine.Handle(ControlEvent.Encoder("browse.encoder", 1));
        demo.Engine.Handle(ControlEvent.Encoder("browse.encoder", 1));
        var rows = lib.Rows;
        vm.Tick(DateTime.Now);
        Assert.Equal(2, lib.SelectedIndex);
        Assert.Same(rows, lib.Rows); // mover el cursor no rehace la tabla
    }

    [Fact]
    public void Clicking_a_row_moves_the_cursor_so_LOAD_loads_it()
    {
        using var demo = new Demo();
        var vm = new MainViewModel(demo.Engine, demo.Session);
        vm.Tick(DateTime.Now);
        vm.Library.SelectedIndex = 4;
        Assert.Equal(vm.Library.Rows[4].Path, demo.Library.Selected);
    }

    [Fact]
    public void Search_filters_and_tabs_switch_views()
    {
        using var demo = new Demo();
        var vm = new MainViewModel(demo.Engine, demo.Session);
        vm.Tick(DateTime.Now);
        vm.Library.SearchText = "bachata";
        vm.Tick(DateTime.Now);
        Assert.Equal(2, vm.Library.Rows.Count);
        Assert.StartsWith("Biblioteca · 2 de 9 pistas", vm.Library.Header);

        vm.Library.SearchText = "zzz";
        vm.Tick(DateTime.Now);
        Assert.True(vm.Library.IsEmpty);
        Assert.Equal("Nada coincide con la búsqueda.", vm.Library.EmptyText);

        vm.Library.ClearSearchCommand.Execute(null);
        vm.Tick(DateTime.Now);
        Assert.Equal(["Todas", "Siguientes", "Sugeridas"], vm.Library.Views.Select(v => v.Label));
        Assert.True(vm.Library.Views[0].IsCurrent);
        vm.Library.Views[1].Command.Execute(null);
        vm.Tick(DateTime.Now);
        Assert.Equal("Siguientes", vm.Library.ViewLabel);
        Assert.True(vm.Library.IsEmpty);
        Assert.Contains("LOAD", vm.Library.EmptyText);
    }

    [Fact]
    public async Task Playing_a_track_marks_compatible_rows_and_suggests_the_next()
    {
        using var demo = new Demo();
        await demo.Engine.LoadAsync("a", Demo.Path("noche.mp3")); // 96 BPM, 8A
        demo.Engine.Handle(ControlEvent.Button("deck.a.play", true));
        var vm = new MainViewModel(demo.Engine, demo.Session);
        vm.Tick(DateTime.Now);

        var rio = vm.Library.Rows.Single(r => r.Title == "Cumbia del Río Grande"); // 95,8 · 8A
        var mambo = vm.Library.Rows.Single(r => r.Title == "Mambo de Medianoche"); // 91 · 7A
        var malecon = vm.Library.Rows.Single(r => r.Title == "Ritmo del Malecón"); // 150 · 11A
        Assert.True(rio.KeyMatches && rio.BpmMatches);
        Assert.True(mambo.KeyMatches && mambo.BpmMatches);
        Assert.False(malecon.KeyMatches || malecon.BpmMatches);

        Assert.Equal("SIGUIENTE · COMPATIBLE CON A", vm.Library.SuggestionHeader);
        Assert.Equal(3, vm.Library.Suggestions.Count);
        Assert.Equal("Cumbia del Río Grande", vm.Library.Suggestions[0].Title);
        Assert.DoesNotContain(vm.Library.Suggestions, s => s.Title == "Noche en Barranquilla");

        vm.Library.PickCommand.Execute(vm.Library.Suggestions[1]);
        Assert.Equal(vm.Library.Suggestions[1].Path, demo.Library.Selected);
    }

    [Fact]
    public async Task Load_on_a_playing_deck_fills_the_queue()
    {
        using var demo = new Demo();
        await demo.Engine.LoadAsync("a", Demo.Path("noche.mp3"));
        var vm = new MainViewModel(demo.Engine, demo.Session);
        vm.DeckA.PlayCommand.Execute(null);
        vm.Tick(DateTime.Now);
        vm.Library.SelectedIndex = 1;
        vm.DeckA.LoadCommand.Execute(null);
        await Task.Delay(20);
        vm.Tick(DateTime.Now);
        Assert.Equal("SIGUIENTES (1)", vm.Library.QueueHeader);
        Assert.StartsWith("1 · ", vm.Library.Queue[0]);
    }
}

public class LayoutTests
{
    [Fact]
    public void Layout_switches_and_is_remembered()
    {
        var path = Path.Combine(Path.GetTempPath(), $"nahastu-ui-{Guid.NewGuid():N}", "interfaz.json");
        try
        {
            using var demo = new Demo();
            var vm = new MainViewModel(demo.Engine, demo.Session, UiSettings.Load(path), path);
            Assert.Equal(UiLayout.Cabina, vm.Layout);
            Assert.True(vm.Layouts[0].IsCurrent);

            vm.SetLayoutCommand.Execute(UiLayout.Escenario);
            Assert.Equal(UiLayout.Escenario, vm.Layout);
            Assert.True(vm.Layouts[2].IsCurrent);
            Assert.False(vm.Layouts[0].IsCurrent);
            Assert.Equal(UiLayout.Escenario, UiSettings.Load(path).Layout);

            vm.NextLayout();
            Assert.Equal(UiLayout.Cabina, vm.Layout);
            vm.SetLayoutCommand.Execute("b");
            Assert.Equal(UiLayout.Ondas, UiSettings.Load(path).Layout);
        }
        finally
        {
            Directory.Delete(Path.GetDirectoryName(path)!, true);
        }
    }

    [Theory]
    [InlineData("a", UiLayout.Cabina)]
    [InlineData("B", UiLayout.Ondas)]
    [InlineData("escenario", UiLayout.Escenario)]
    [InlineData("x", null)]
    [InlineData(null, null)]
    public void Layout_names_from_the_command_line(string? text, UiLayout? expected) =>
        Assert.Equal(expected, UiSettings.ParseLayout(text));

    [Fact]
    public void Broken_settings_file_falls_back_to_defaults()
    {
        var path = Path.GetTempFileName();
        try
        {
            File.WriteAllText(path, "{ esto no es json");
            Assert.Equal(UiLayout.Cabina, UiSettings.Load(path).Layout);
        }
        finally
        {
            File.Delete(path);
        }
    }
}

public class FormatTests
{
    [Theory]
    [InlineData(108, "1:48")]
    [InlineData(5, "0:05")]
    [InlineData(3665, "61:05")]
    [InlineData(-3, "0:00")]
    public void Time(int seconds, string expected) => Assert.Equal(expected, Format.Time(TimeSpan.FromSeconds(seconds)));

    [Theory]
    [InlineData(1.6, "+1.6 %")]
    [InlineData(-0.44, "−0.4 %")]
    [InlineData(0.01, "0.0 %")]
    public void Pitch(double percent, string expected) => Assert.Equal(expected, Format.Pitch(percent));

    [Fact]
    public void Meter_scale_in_decibels()
    {
        Assert.Equal(0, MeterMath.ToMeter(0));
        Assert.Equal(MeterMath.ZeroDb, MeterMath.ToMeter(1), 6);
        Assert.Equal(1, MeterMath.ToMeter(4));
        Assert.True(MeterMath.ToMeter(0.5) < MeterMath.WarnDb + 0.01);
        Assert.Equal(0.8, MeterMath.Smooth(0.9, 0, 0.2), 6); // cae 0,5 por segundo
        Assert.Equal(MeterMath.ZeroDb, MeterMath.Smooth(0.1, 1, 0.2), 6); // sube al instante
    }
}
