using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;

namespace DjApp.UI;

/// <summary>La aplicación de Avalonia: tema oscuro, fuentes y estilos comunes a las tres vistas.</summary>
public class NahastuApp : Application
{
    /// <summary>Crea la ventana principal al arrancar (lo pone quien lanza la app).</summary>
    public static Func<Window>? CreateMainWindow { get; set; }

    public override void Initialize() => AvaloniaXamlLoader.Load(this);

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop && CreateMainWindow is { } create)
        {
            desktop.MainWindow = create();
        }
        base.OnFrameworkInitializationCompleted();
    }
}
