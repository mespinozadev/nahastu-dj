using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Input.Raw;
using Avalonia.Threading;
using DjApp.Core.Controls;
using DjApp.Core.Library;
using DjApp.UI.Controls;
using DjApp.UI.ViewModels;
using DjApp.UI.Views;

namespace DjApp.UI.Tests;

public class DropOnDeckTests
{
    private sealed class FakeTags : ITagReader
    {
        public TrackTags Read(string path) => new(Title: "Tema de Fuera", Artist: "Grupo Nuevo", Genre: "Salsa", Bpm: 92);
    }

    [Fact]
    public async Task Dropping_a_library_track_loads_it_and_moves_the_cursor()
    {
        using var demo = new Demo();
        var vm = new MainViewModel(demo.Engine, demo.Session);
        Assert.True(await vm.DeckB.DropAsync([Demo.Path("mambo.mp3")]));
        vm.Tick(DateTime.Now);
        Assert.Equal("Mambo de Medianoche", vm.DeckB.Title);
        Assert.Equal(Demo.Path("mambo.mp3"), demo.Library.Selected);
    }

    [Fact]
    public async Task Dropping_a_file_from_outside_adds_it_with_its_tags()
    {
        using var demo = new Demo();
        demo.Engine.TagReader = new FakeTags();
        var vm = new MainViewModel(demo.Engine, demo.Session);
        const string file = "/descargas/tema.mp3";
        Assert.True(await vm.DeckA.DropAsync(["/descargas/portada.jpg", file])); // se queda con el de audio
        vm.Tick(DateTime.Now);
        Assert.Equal("Tema de Fuera", vm.DeckA.Title);
        Assert.Equal("Grupo Nuevo · Salsa", vm.DeckA.Subtitle);
        Assert.Equal("Grupo Nuevo", demo.Library.Find(file)?.Artist);
    }

    [Fact]
    public async Task Non_audio_files_are_refused_with_a_notice()
    {
        using var demo = new Demo();
        var vm = new MainViewModel(demo.Engine, demo.Session);
        Assert.False(await vm.DeckA.DropAsync(["/descargas/portada.jpg"]));
        Assert.False(demo.Mixer.DeckA.IsLoaded);
        Assert.Contains("no es un archivo de audio", demo.Engine.Notice);
        Assert.False(await vm.DeckA.DropAsync([]));
    }

    [Fact]
    public async Task A_playing_deck_is_not_replaced()
    {
        using var demo = new Demo();
        await demo.Engine.LoadAsync("a", Demo.Path("noche.mp3"));
        demo.Engine.Handle(ControlEvent.Button("deck.a.play", true));
        var vm = new MainViewModel(demo.Engine, demo.Session);
        Assert.False(vm.DeckA.AcceptsDrop);
        Assert.False(await vm.DeckA.DropAsync([Demo.Path("mambo.mp3")]));
        Assert.Equal("Noche en Barranquilla", demo.Mixer.DeckA.Track!.Title);
        Assert.Contains("está sonando", demo.Engine.Notice);
    }
}

public class DragDropRenderTests
{
    static DragDropRenderTests() => TrackDragDrop.Log = null;

    private static HeadlessUnitTestSession Session => TestApp.Session;

    private static IDataTransfer Track(string path) => TrackDragDrop.Carrying(path);

    private static IDataTransfer Text(string text)
    {
        var data = new DataTransfer();
        var item = new DataTransferItem();
        item.SetText(text);
        data.Add(item);
        return data;
    }

    [Theory]
    [InlineData(UiLayout.Cabina)]
    [InlineData(UiLayout.Ondas)]
    [InlineData(UiLayout.Escenario)]
    public async Task Every_layout_accepts_a_track_dropped_on_each_deck(UiLayout layout)
    {
        using var demo = new Demo();
        var vm = new MainViewModel(demo.Engine, demo.Session) { Layout = layout };
        await Session.Dispatch(async () =>
        {
            var window = new Window { Width = 1440, Height = 900, Content = new MainView { DataContext = vm } };
            window.Show();
            Dispatcher.UIThread.RunJobs();
            window.CaptureRenderedFrame();

            var decks = ((MainView)window.Content!).CurrentView!.GetVisualDescendantsOf<UserControl>()
                .Where(TrackDragDrop.GetIsDeckTarget).ToList();
            Assert.Equal(2, decks.Count);

            foreach (var (deck, song) in decks.Zip(new[] { "mambo.mp3", "rio.mp3" }))
            {
                var center = deck.TranslatePoint(new Point(deck.Bounds.Width / 2, deck.Bounds.Height / 2), window)!.Value;
                var data = Track(Demo.Path(song));
                window.DragDrop(center, RawDragEventType.DragEnter, data, DragDropEffects.Copy, RawInputModifiers.None);
                Assert.Contains("dropping", deck.Classes);
                window.DragDrop(center, RawDragEventType.Drop, data, DragDropEffects.Copy, RawInputModifiers.None);
                Assert.DoesNotContain("dropping", deck.Classes);
            }
            await Task.Delay(50);

            // Y lo que se puede arrastrar: filas de la biblioteca (A y B) o tarjetas de sugerencias (C).
            vm.Tick(DateTime.Now);
            Dispatcher.UIThread.RunJobs();
            window.CaptureRenderedFrame();
            var view = ((MainView)window.Content!).CurrentView!;
            var source = Assert.Single(view.GetVisualDescendantsOf<Control>(), TrackDragDrop.GetIsSource);
            var rows = source.GetVisualDescendantsOf<TextBlock>().Select(TrackDragDrop.RowAt).OfType<TrackRowViewModel>().Distinct().Count();
            Assert.True(rows >= 3, $"{layout}: {rows} filas o tarjetas arrastrables");
            window.Close();
        }, CancellationToken.None);

        Assert.Equal(Demo.Path("mambo.mp3"), demo.Mixer.DeckA.Track?.Path);
        Assert.Equal(Demo.Path("rio.mp3"), demo.Mixer.DeckB.Track?.Path);
    }

    [Theory]
    [InlineData(UiLayout.Cabina)]
    [InlineData(UiLayout.Ondas)]
    public async Task Dragging_a_row_with_the_mouse_onto_a_deck_loads_it(UiLayout layout)
    {
        using var demo = new Demo();
        var vm = new MainViewModel(demo.Engine, demo.Session) { Layout = layout };
        var log = Path.GetTempFileName();
        await Session.Dispatch(async () =>
        {
            TrackDragDrop.Log = log;
            try
            {
                var window = new Window { Width = 1440, Height = 900, Content = new MainView { DataContext = vm } };
                window.Show();
                vm.Tick(DateTime.Now);
                Dispatcher.UIThread.RunJobs();
                window.CaptureRenderedFrame();
                var view = ((MainView)window.Content!).CurrentView!;
                var title = view.GetVisualDescendantsOf<TextBlock>().First(t => t.Text == "Mambo de Medianoche");
                var deckB = view.GetVisualDescendantsOf<UserControl>().Where(TrackDragDrop.GetIsDeckTarget).Last();

                var from = title.TranslatePoint(new Point(5, 5), window)!.Value;
                var to = deckB.TranslatePoint(new Point(deckB.Bounds.Width / 2, deckB.Bounds.Height / 2), window)!.Value;
                window.MouseDown(from, MouseButton.Left);
                window.MouseMove(from + new Point(20, 0), RawInputModifiers.LeftMouseButton);
                Dispatcher.UIThread.RunJobs();
                window.MouseMove(to, RawInputModifiers.LeftMouseButton);
                Dispatcher.UIThread.RunJobs();
                window.MouseUp(to, MouseButton.Left);
                Dispatcher.UIThread.RunJobs();
                await Task.Delay(100);
                Dispatcher.UIThread.RunJobs();
                window.Close();
            }
            finally
            {
                TrackDragDrop.Log = null;
            }
        }, CancellationToken.None);

        var text = File.ReadAllText(log);
        File.Delete(log);
        Assert.Contains("arrastrar: /musica/mambo.mp3", text);
        Assert.Equal(Demo.Path("mambo.mp3"), demo.Mixer.DeckB.Track?.Path);
    }

    [Fact]
    public void Dragged_data_carries_the_track_path()
    {
        Assert.Equal(["/m/a.mp3"], TrackDragDrop.PathsIn(Track("/m/a.mp3")));
        Assert.Equal(["/m/b.mp3"], TrackDragDrop.PathsIn(Text("\"/m/b.mp3\"")));  // texto con una ruta de audio
        Assert.Empty(TrackDragDrop.PathsIn(Text("hola")));
        Assert.Empty(TrackDragDrop.PathsIn(null));
    }
}
