using DjApp.Core.Midi;

namespace DjApp.Core.Controls;

/// <summary>
/// Puerta de entrada de la mesa para el resto de la app: emite eventos de control ya traducidos
/// y permite encender LEDs por nombre de control. Al reconectar, vuelve a pintar los LEDs.
/// </summary>
public sealed class ControllerService : IDisposable
{
    private readonly IMidiTransport _transport;
    private readonly MappingResolver _resolver;
    private readonly Dictionary<string, bool> _ledState = new(StringComparer.Ordinal);
    private readonly object _gate = new();

    public ControllerService(IMidiTransport transport, ControllerMapping mapping)
    {
        _transport = transport;
        _resolver = new MappingResolver(mapping);
        _transport.MessageReceived += OnMessage;
        _transport.Connected += OnConnected;
    }

    public event Action<ControlEvent>? ControlChanged;
    public event Action<MidiMessage>? RawMessage;

    public bool IsConnected => _transport.IsConnected;
    public IEnumerable<string> ControlsWithLed => _resolver.ControlsWithLed;

    public void Start() => _transport.Start();

    public void SetLed(string controlId, bool on)
    {
        lock (_gate) _ledState[controlId] = on;
        if (_resolver.LedMessage(controlId, on) is { } msg) _transport.Send(msg);
    }

    public void AllLedsOff()
    {
        foreach (var id in _resolver.ControlsWithLed) SetLed(id, false);
    }

    private void OnMessage(MidiMessage message)
    {
        RawMessage?.Invoke(message);
        if (_resolver.Resolve(message) is { } evt) ControlChanged?.Invoke(evt);
    }

    private void OnConnected(string _)
    {
        KeyValuePair<string, bool>[] snapshot;
        lock (_gate) snapshot = _ledState.ToArray();
        foreach (var (id, on) in snapshot)
        {
            if (_resolver.LedMessage(id, on) is { } msg) _transport.Send(msg);
        }
    }

    public void Dispose()
    {
        _transport.MessageReceived -= OnMessage;
        _transport.Connected -= OnConnected;
    }
}
