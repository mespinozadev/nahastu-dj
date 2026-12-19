using Avalonia.Controls;
using Avalonia.Input;
using DjApp.UI.ViewModels;

namespace DjApp.UI.Views;

public partial class MainWindow : Window
{
    public MainWindow() => InitializeComponent();

    public MainWindow(MainViewModel vm) : this()
    {
        DataContext = vm;
        View.DataContext = vm;
        Opened += (_, _) =>
        {
            View.StartTicking();
            View.Focus();
        };
        Closed += (_, _) => View.StopTicking();
        // Las teclas llegan antes que a los controles (si no, ↑↓ moverían la lista dos veces).
        AddHandler(KeyDownEvent, OnKey, Avalonia.Interactivity.RoutingStrategies.Tunnel);
        AddHandler(TextInputEvent, OnText, Avalonia.Interactivity.RoutingStrategies.Tunnel);
    }

    private void OnKey(object? sender, KeyEventArgs e)
    {
        // "/" y "+" llegan como texto (dependen del teclado), el resto como tecla.
        if (View.HandleKey(e.Key, e.KeyModifiers, null)) e.Handled = true;
    }

    private void OnText(object? sender, TextInputEventArgs e)
    {
        if (e.Text is "/" or "+" && View.HandleKey(Key.None, KeyModifiers.None, e.Text)) e.Handled = true;
    }
}
