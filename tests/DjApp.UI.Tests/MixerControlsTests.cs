using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Threading;
using DjApp.Core.Controls;
using DjApp.UI.Controls;
using DjApp.UI.ViewModels;
using DjApp.UI.Views;

namespace DjApp.UI.Tests;

/// <summary>
/// Faders y perillas del mezclador en pantalla: se mueven con el ratón, el cambio llega al audio y la mesa sigue
/// mandando en cuanto mueves el suyo.
/// </summary>
public class MixerControlsTests
{
    private static HeadlessUnitTestSession Session => TestApp.Session;

    [Theory]
    [InlineData("volume")]
    [InlineData("gain")]
    [InlineData("treble")]
    [InlineData("bass")]
    public void Deck_controls_from_the_mouse_reach_the_deck_and_then_follow_the_controller(string control)
    {
        using var demo = new Demo();
        var vm = new MainViewModel(demo.Engine, demo.Session);
        vm.Tick(DateTime.Now);

        Set(vm.DeckB, control, 0.3);
        Assert.Equal(0.3, Read(demo.Mixer.DeckB, control), 6);
        Assert.Equal(control == "volume" ? 1.0 : 0.5, Read(demo.Mixer.DeckA, control), 6); // el otro deck no se toca

        vm.Tick(DateTime.Now); // leer el motor no deshace lo del ratón
        Assert.Equal(0.3, Get(vm.DeckB, control), 6);

        demo.Engine.Handle(ControlEvent.Fader($"deck.b.{control}", 0.75)); // la mesa
        vm.Tick(DateTime.Now);
        Assert.Equal(0.75, Get(vm.DeckB, control), 6);
        Assert.Equal(0.75, Read(demo.Mixer.DeckB, control), 6);
    }

    [Fact]
    public void Master_and_headphones_from_the_mouse_reach_the_mixer_and_then_follow_the_controller()
    {
        using var demo = new Demo();
        var vm = new MainViewModel(demo.Engine, demo.Session);
        vm.Mixer.MasterGain = 0.4;
        vm.Mixer.HeadGain = 0.6;
        vm.Mixer.HeadMix = 0.9;
        Assert.Equal(0.4, demo.Mixer.MasterGain, 6);
        Assert.Equal(0.6, demo.Mixer.HeadGain, 6);
        Assert.Equal(0.9, demo.Mixer.HeadMix, 6);

        demo.Engine.Handle(ControlEvent.Fader("master.gain", 1));
        vm.Tick(DateTime.Now);
        Assert.Equal(1, vm.Mixer.MasterGain, 6);
    }

    [Fact]
    public void Out_of_range_values_are_clamped()
    {
        using var demo = new Demo();
        var vm = new MainViewModel(demo.Engine, demo.Session);
        vm.DeckA.Volume = 1.7;
        vm.Mixer.MasterGain = -0.2;
        Assert.Equal(1, demo.Mixer.DeckA.Volume);
        Assert.Equal(0, demo.Mixer.MasterGain);
    }

    [Fact]
    public async Task Channel_fader_down_from_the_mouse_silences_the_deck()
    {
        using var demo = new Demo();
        await demo.Engine.LoadAsync("a", Demo.Path("noche.mp3"));
        var vm = new MainViewModel(demo.Engine, demo.Session);
        vm.Mixer.Crossfader = 0; // solo A
        vm.DeckA.PlayCommand.Execute(null);
        demo.Advance(0.5);
        demo.Mixer.TakePeaks();
        demo.Advance(0.5);
        Assert.True(demo.Mixer.TakePeaks().Master > 0.1);

        vm.DeckA.Volume = 0;
        demo.Advance(0.5);
        var peaks = demo.Mixer.TakePeaks();
        Assert.Equal(0, peaks.Master);
        Assert.True(peaks.A > 0.1); // el medidor del canal es antes del fader: sigue sonando
    }

    [Theory]
    [InlineData(UiLayout.Cabina)]
    [InlineData(UiLayout.Ondas)]
    [InlineData(UiLayout.Escenario)]
    public async Task Volume_faders_move_with_the_mouse_in_every_view(UiLayout layout)
    {
        using var demo = new Demo();
        var vm = new MainViewModel(demo.Engine, demo.Session) { Layout = layout };
        await Session.Dispatch(() =>
        {
            var window = new Window { Width = 1440, Height = 900, Content = new MainView { DataContext = vm } };
            window.Show();
            vm.Tick(DateTime.Now);
            Dispatcher.UIThread.RunJobs();
            window.CaptureRenderedFrame();
            var faders = ((MainView)window.Content!).CurrentView!.GetVisualDescendantsOf<ChannelFader>().ToList();
            Assert.Equal(2, faders.Count);

            // Fader A: pulsar en el mínimo y arrastrar a la mitad.
            var a = faders[0];
            var vertical = a.Orientation == Avalonia.Layout.Orientation.Vertical;
            Point At(ChannelFader f, double v) => f.TranslatePoint(vertical
                ? new Point(f.Bounds.Width / 2, 6 + (1 - v) * (f.Bounds.Height - 12))
                : new Point(6 + v * (f.Bounds.Width - 12), f.Bounds.Height / 2), window)!.Value;
            window.MouseDown(At(a, 0), MouseButton.Left);
            Dispatcher.UIThread.RunJobs();
            Assert.Equal(0, demo.Mixer.DeckA.Volume, 2);
            window.MouseMove(At(a, 0.5), RawInputModifiers.LeftMouseButton);
            window.MouseUp(At(a, 0.5), MouseButton.Left);
            Dispatcher.UIThread.RunJobs();
            Assert.Equal(0.5, demo.Mixer.DeckA.Volume, 2);

            // Fader B: la rueda lo baja un paso.
            window.MouseWheel(At(faders[1], 1), new Vector(0, -1));
            Dispatcher.UIThread.RunJobs();
            Assert.Equal(1 - ChannelFader.WheelStep, demo.Mixer.DeckB.Volume, 6);

            // La mesa mueve el suyo y el de pantalla lo sigue.
            demo.Engine.Handle(ControlEvent.Fader("deck.a.volume", 0.9));
            vm.Tick(DateTime.Now);
            Dispatcher.UIThread.RunJobs();
            Assert.Equal(0.9, a.Value, 6);
            window.Close();
        }, CancellationToken.None);
    }

    [Fact]
    public async Task Knobs_turn_with_the_mouse_in_the_mixer()
    {
        using var demo = new Demo();
        var vm = new MainViewModel(demo.Engine, demo.Session) { Layout = UiLayout.Cabina };
        await Session.Dispatch(() =>
        {
            var window = new Window { Width = 1440, Height = 900, Content = new MainView { DataContext = vm } };
            window.Show();
            vm.Tick(DateTime.Now);
            Dispatcher.UIThread.RunJobs();
            window.CaptureRenderedFrame();
            var panel = ((MainView)window.Content!).CurrentView!.GetVisualDescendantsOf<MixerPanel>().Single();
            var knobs = panel.GetVisualDescendantsOf<Knob>().ToList();
            Assert.Equal(7, knobs.Count); // agudos/graves A, cue-master, cascos, master, agudos/graves B

            Point Center(Knob k) => k.TranslatePoint(new Point(k.Bounds.Width / 2, k.Bounds.Height / 2), window)!.Value;

            // Graves de A: arrastrar hacia abajo los baja.
            var bassA = knobs[1];
            window.MouseDown(Center(bassA), MouseButton.Left);
            window.MouseMove(Center(bassA) + new Point(0, Knob.DragRange / 2), RawInputModifiers.LeftMouseButton);
            window.MouseUp(Center(bassA) + new Point(0, Knob.DragRange / 2), MouseButton.Left);
            Dispatcher.UIThread.RunJobs();
            Assert.Equal(0, demo.Mixer.DeckA.BassKnob, 2);

            // Master: la rueda lo sube.
            var master = knobs[4];
            var before = demo.Mixer.MasterGain;
            window.MouseWheel(Center(master), new Vector(0, 1));
            Dispatcher.UIThread.RunJobs();
            Assert.Equal(before + Knob.WheelStep, demo.Mixer.MasterGain, 6);
            window.Close();
        }, CancellationToken.None);
    }

    [Theory]
    [InlineData(0.5, 0, 0.5)]
    [InlineData(0.5, -75, 1)]
    [InlineData(0.5, 75, 0)]
    [InlineData(0.2, -300, 1)]
    public void Knob_drag_up_turns_it_up(double start, double dy, double expected) =>
        Assert.Equal(expected, Knob.DraggedValue(start, dy), 6);

    private static void Set(DeckViewModel d, string control, double v)
    {
        switch (control)
        {
            case "volume": d.Volume = v; break;
            case "gain": d.Gain = v; break;
            case "treble": d.Treble = v; break;
            case "bass": d.Bass = v; break;
        }
    }

    private static double Get(DeckViewModel d, string control) => control switch
    {
        "volume" => d.Volume,
        "gain" => d.Gain,
        "treble" => d.Treble,
        _ => d.Bass,
    };

    private static double Read(DjApp.Core.Audio.Deck d, string control) => control switch
    {
        "volume" => d.Volume,
        "gain" => d.Gain,
        "treble" => d.TrebleKnob,
        _ => d.BassKnob,
    };
}
