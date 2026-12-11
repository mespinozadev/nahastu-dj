namespace DjApp.Core.Midi;

/// <summary>
/// Puerto MIDI de entrada y salida hacia la mesa. La implementación concreta (winmm, CoreMIDI…)
/// vive fuera del núcleo para poder probarlo sin hardware.
/// </summary>
public interface IMidiTransport : IDisposable
{
    /// <summary>Nombre del dispositivo conectado, o null si la mesa no está enchufada.</summary>
    string? ConnectedDeviceName { get; }

    bool IsConnected => ConnectedDeviceName is not null;

    /// <summary>Se dispara por cada mensaje recibido. Llega en un hilo de fondo: los manejadores deben ser rápidos.</summary>
    event Action<MidiMessage>? MessageReceived;

    event Action<string>? Connected;

    event Action? Disconnected;

    /// <summary>Empieza a buscar la mesa y a escuchar. Si se desenchufa, reconecta sola.</summary>
    void Start();

    /// <summary>Envía un mensaje a la mesa (por ejemplo, encender un LED). Se ignora si no hay conexión.</summary>
    void Send(MidiMessage message);
}
