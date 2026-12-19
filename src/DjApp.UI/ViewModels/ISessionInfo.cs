namespace DjApp.UI.ViewModels;

/// <summary>Estado de la mesa, la tarjeta de audio y el escaneo de la biblioteca, para la cabecera.</summary>
public interface ISessionInfo
{
    /// <summary>Nombre de la mesa conectada, o null si no está.</summary>
    string? ControllerName { get; }

    /// <summary>Por qué no se encuentra la mesa (si se sabe).</summary>
    string? ControllerError { get; }

    /// <summary>"Party Mix · 4 canales · 44100 Hz".</summary>
    string AudioDescription { get; }

    /// <summary>"escaneando 120/800…", "al día"…</summary>
    string LibraryStatus { get; }
}

/// <summary>Datos fijos (para pruebas y para ver la interfaz sin la mesa).</summary>
public sealed class StaticSessionInfo : ISessionInfo
{
    public string? ControllerName { get; init; }
    public string? ControllerError { get; init; }
    public string AudioDescription { get; init; } = "";
    public string LibraryStatus { get; init; } = "";
}
