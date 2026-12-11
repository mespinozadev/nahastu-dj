using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Threading;
using DjApp.Core.Controls;
using DjApp.UI.Controls;
using DjApp.UI.ViewModels;
using DjApp.UI.Views;

[assembly: AvaloniaTestApplication(typeof(DjApp.UI.Tests.TestApp))]

namespace DjApp.UI.Tests;

public static class TestApp
{
    /// <summary>Una sola sesión de Avalonia para todo el proceso de pruebas.</summary>
    public static HeadlessUnitTestSession Session { get; } = HeadlessUnitTestSession.StartNew(typeof(TestApp));

    public static AppBuilder BuildAvaloniaApp() => AppBuilder.Configure<NahastuApp>()
        .UseSkia()
        .UseHarfBuzz()
        .WithInterFont()
        .UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false });
}

/// <summary>
/// Dibuja las tres vistas sin pantalla con una sesión de mentira (dos decks sonando en sync, uno a punto de acabar).
/// Si existe la variable NAHASTU_CAPTURAS, guarda ahí un PNG de cada vista.
/// </summary>
public class ViewRenderTests
{
    private static HeadlessUnitTestSession Session => TestApp.Session;

    private static async Task<(Demo Demo, MainViewModel Vm)> Live()
    {
        var demo = new Demo();
        await demo.Engine.LoadAsync("a", Demo.Path("noche.mp3"));
        await demo.Engine.LoadAsync("b", Demo.Path("ausencia.mp3"));
        demo.Mixer.DeckA.SetCue(260 - 28.5);
        demo.Mixer.DeckB.SetCue(12);
        demo.Engine.Handle(ControlEvent.Fader("mixer.crossfader", 0.38));
        demo.Engine.Handle(ControlEvent.Fader("deck.a.treble", 0.42));
        demo.Engine.Handle(ControlEvent.Fader("deck.b.bass", 0.3));
        demo.Engine.Handle(ControlEvent.Fader("deck.b.volume", 0.85));
        demo.Engine.ToggleSync("b");
        demo.Engine.Handle(ControlEvent.Button("deck.a.play", true));
        demo.Engine.Handle(ControlEvent.Button("deck.b.play", true));
        demo.Engine.Handle(ControlEvent.Button("deck.b.pfl", true));
        demo.Advance(1.2);
        var vm = new MainViewModel(demo.Engine, demo.Session);
        vm.Tick(new DateTime(2026, 12, 11, 23, 42, 0));
        await vm.DeckA.WaveformReady;
        await vm.DeckB.WaveformReady;
        demo.Advance(0.05);
        vm.Tick(new DateTime(2026, 12, 11, 23, 42, 0));
        return (demo, vm);
    }

    [Theory]
    [InlineData(UiLayout.Cabina, "A-cabina")]
    [InlineData(UiLayout.Ondas, "B-ondas")]
    [InlineData(UiLayout.Escenario, "C-escenario")]
    public async Task Every_layout_renders(UiLayout layout, string name)
    {
        var (demo, vm) = await Live();
        using var _ = demo;
        vm.Layout = layout;

        await Session.Dispatch(async () =>
        {
            var view = new MainView { DataContext = vm };
            var window = new Window { Width = 1440, Height = 900, Content = view };
            window.Show();
            vm.Tick(new DateTime(2026, 12, 11, 23, 42, 0));
            Dispatcher.UIThread.RunJobs();
            await Task.Yield();

            Assert.IsType(layout switch
            {
                UiLayout.Ondas => typeof(OndasView),
                UiLayout.Escenario => typeof(EscenarioView),
                _ => typeof(CabinaView)
            }, view.CurrentView);
            var waves = view.CurrentView!.GetVisualDescendantsOf<ScrollingWaveform>().ToList();
            Assert.Equal(2, waves.Count);
            Assert.All(waves, w => Assert.NotNull(w.Waveform));
            Assert.All(waves, w => Assert.True(w.Bounds.Width > 50 && w.Bounds.Height > 50, $"{w.Bounds}"));

            var frame = window.CaptureRenderedFrame();
            Assert.NotNull(frame);
            if (Environment.GetEnvironmentVariable("NAHASTU_CAPTURAS") is { Length: > 0 } dir)
            {
                Directory.CreateDirectory(dir);
                frame!.Save(Path.Combine(dir, $"{name}.png"), new Avalonia.Media.Imaging.PngBitmapEncoderOptions());
            }
            window.Close();
        }, CancellationToken.None);
    }

    [Fact]
    public async Task Small_laptop_screen_still_fits_the_decks()
    {
        var (demo, vm) = await Live();
        using var _ = demo;
        await Session.Dispatch(() =>
        {
            foreach (var layout in Enum.GetValues<UiLayout>())
            {
                vm.Layout = layout;
                var view = new MainView { DataContext = vm };
                var window = new Window { Width = 1366, Height = 728, Content = view };
                window.Show();
                Dispatcher.UIThread.RunJobs();
                window.CaptureRenderedFrame();
                foreach (var w in view.CurrentView!.GetVisualDescendantsOf<ScrollingWaveform>())
                {
                    Assert.True(w.Bounds.Height >= 50, $"{layout}: onda de {w.Bounds.Height} px");
                }
                if (Environment.GetEnvironmentVariable("NAHASTU_CAPTURAS") is { Length: > 0 } dir)
                {
                    Directory.CreateDirectory(dir);
                    window.CaptureRenderedFrame()!.Save(Path.Combine(dir, $"{layout}-1366x728.png"), new Avalonia.Media.Imaging.PngBitmapEncoderOptions());
                }
                window.Close();
            }
        }, CancellationToken.None);
    }

    [Fact]
    public async Task Keys_switch_layouts_and_drive_the_decks()
    {
        var (demo, vm) = await Live();
        using var _ = demo;
        await Session.Dispatch(() =>
        {
            var window = new MainWindow(vm) { Width = 1440, Height = 900 };
            window.Show();
            Dispatcher.UIThread.RunJobs();

            window.KeyPress(Key.F3, RawInputModifiers.None, PhysicalKey.F3, null);
            Assert.Equal(UiLayout.Escenario, vm.Layout);
            window.KeyPress(Key.F2, RawInputModifiers.None, PhysicalKey.F2, null);
            Assert.Equal(UiLayout.Ondas, vm.Layout);

            window.KeyPress(Key.D1, RawInputModifiers.None, PhysicalKey.Digit1, "1");
            Assert.False(demo.Mixer.DeckA.IsPlaying);

            var before = demo.Library.SelectedIndex;
            window.KeyPress(Key.Down, RawInputModifiers.None, PhysicalKey.ArrowDown, null);
            Assert.Equal(before + 1, demo.Library.SelectedIndex);
            window.Close();
        }, CancellationToken.None);
    }
}

internal static class VisualExtensions
{
    public static IEnumerable<T> GetVisualDescendantsOf<T>(this Visual root) where T : Visual =>
        Avalonia.VisualTree.VisualExtensions.GetVisualDescendants(root).OfType<T>();
}
