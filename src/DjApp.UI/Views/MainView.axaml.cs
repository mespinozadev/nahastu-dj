using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.LogicalTree;
using Avalonia.Threading;
using DjApp.Core.Controls;
using DjApp.UI.ViewModels;

namespace DjApp.UI.Views;

/// <summary>
/// Contenido de la ventana. Cambia de vista al vuelo (las tres se crean una vez y se reutilizan), refresca la
/// pantalla en cada fotograma y atiende el teclado, por si pinchas sin la mesa.
/// </summary>
public partial class MainView : UserControl
{
    private readonly Dictionary<UiLayout, Control> _views = [];
    private DispatcherTimer? _timer;
    private MainViewModel? _vm;

    public MainView()
    {
        InitializeComponent();
        Focusable = true;
    }

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        if (_vm is not null) _vm.PropertyChanged -= OnVmChanged;
        _vm = DataContext as MainViewModel;
        if (_vm is null) return;
        _vm.PropertyChanged += OnVmChanged;
        ShowLayout(_vm.Layout);
    }

    private void OnVmChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(MainViewModel.Layout) && _vm is not null) ShowLayout(_vm.Layout);
    }

    /// <summary>Pone la vista pedida en pantalla.</summary>
    public void ShowLayout(UiLayout layout)
    {
        if (!_views.TryGetValue(layout, out var view))
        {
            view = layout switch
            {
                UiLayout.Ondas => new OndasView(),
                UiLayout.Escenario => new EscenarioView(),
                _ => new CabinaView()
            };
            _views[layout] = view;
        }
        Host.Content = view;
    }

    /// <summary>Control de la vista que se ve ahora (para pruebas).</summary>
    public Control? CurrentView => Host.Content as Control;

    /// <summary>Empieza a refrescar la pantalla (unas 60 veces por segundo).</summary>
    public void StartTicking()
    {
        _timer ??= new DispatcherTimer(TimeSpan.FromMilliseconds(16), DispatcherPriority.Render, (_, _) => _vm?.Tick(DateTime.Now));
        _timer.Start();
    }

    public void StopTicking() => _timer?.Stop();

    /// <summary>
    /// Teclado. Mientras escribes en la búsqueda solo valen Esc (quitarla), Enter (dejarla) y ↑↓ (elegir).
    /// </summary>
    public bool HandleKey(Key key, KeyModifiers modifiers, string? text)
    {
        if (_vm is null) return false;
        var engine = _vm.Engine;
        var library = engine.Library;
        var typing = TopLevel.GetTopLevel(this)?.FocusManager?.GetFocusedElement() is TextBox;

        switch (key)
        {
            case Key.F1: _vm.Layout = UiLayout.Cabina; return true;
            case Key.F2: _vm.Layout = UiLayout.Ondas; return true;
            case Key.F3: _vm.Layout = UiLayout.Escenario; return true;
            case Key.Up: library.Move(-1); return true;
            case Key.Down: library.Move(1); return true;
            case Key.PageUp when !typing: library.Move(-10); return true;
            case Key.PageDown when !typing: library.Move(10); return true;
            case Key.Escape when typing:
                _vm.Library.SearchText = "";
                Focus();
                return true;
            case Key.Enter when typing:
                Focus();
                return true;
        }
        if (typing) return false;

        switch (key)
        {
            case Key.Left: _ = engine.LoadSelectedAsync("a"); return true;
            case Key.Right: _ = engine.LoadSelectedAsync("b"); return true;
            case Key.D1 or Key.NumPad1: engine.Handle(ControlEvent.Button("deck.a.play", true)); return true;
            case Key.D2 or Key.NumPad2: engine.Handle(ControlEvent.Button("deck.b.play", true)); return true;
            case Key.Q: engine.ToggleSync("a"); return true;
            case Key.W: engine.ToggleSync("b"); return true;
            case Key.K: engine.ToggleKeylock("a"); return true;
            case Key.L: engine.ToggleKeylock("b"); return true;
            case Key.Tab: library.NextView(); return true;
            case Key.S: library.CycleSort(); return true;
            case Key.Delete: library.RemoveSelectedFromView(); return true;
            case Key.V: _vm.NextLayout(); return true;
        }
        switch (text)
        {
            case "/":
                FocusSearch();
                return true;
            case "+":
                if (library.Selected is { } path) library.Enqueue(path);
                return true;
        }
        if (key == Key.F && modifiers.HasFlag(KeyModifiers.Control))
        {
            FocusSearch();
            return true;
        }
        return false;
    }

    private void FocusSearch()
    {
        if (_vm?.Layout == UiLayout.Escenario) _vm.Layout = UiLayout.Cabina; // C no tiene buscador
        var box = CurrentView?.GetLogicalDescendants().OfType<TextBox>().FirstOrDefault();
        box?.Focus();
    }
}
