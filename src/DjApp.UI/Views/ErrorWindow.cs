using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;

namespace DjApp.UI.Views;

/// <summary>Ventana sencilla para contar por qué no se pudo arrancar (no hay consola donde escribirlo).</summary>
public sealed class ErrorWindow : Window
{
    public ErrorWindow(string message)
    {
        Title = "Nahastu: no se pudo arrancar";
        Icon = new WindowIcon(Avalonia.Platform.AssetLoader.Open(new Uri("avares://DjApp.UI/Assets/nahastu.ico")));
        Width = 640;
        Height = 280;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        Background = new SolidColorBrush(Color.Parse("#0E1013"));
        var close = new Button { Content = "Cerrar", HorizontalAlignment = HorizontalAlignment.Right };
        close.Click += (_, _) => Close();
        Content = new DockPanel
        {
            Margin = new Avalonia.Thickness(24),
            Children =
            {
                new TextBlock { Text = "No se pudo arrancar Nahastu", FontSize = 20, FontWeight = FontWeight.Bold, Foreground = Brushes.White, [DockPanel.DockProperty] = Dock.Top },
                new StackPanel { [DockPanel.DockProperty] = Dock.Bottom, Children = { close } },
                new TextBlock { Text = message, TextWrapping = TextWrapping.Wrap, Foreground = new SolidColorBrush(Color.Parse("#C9D1DB")), Margin = new Avalonia.Thickness(0, 16) },
            }
        };
    }
}
