using System.Runtime.Versioning;
using System.Threading.Channels;
using DjApp.Core.Midi;

namespace DjApp.Midi.WinMm;

/// <summary>
/// Conexión MIDI con la mesa en Windows. Busca el dispositivo por nombre, abre entrada y salida,
/// y cada <see cref="PollInterval"/> comprueba si se desenchufó o volvió para reconectar sola.
/// Los mensajes de entrada se pasan por una cola, porque el callback de winmm no debe bloquearse.
/// </summary>
[SupportedOSPlatform("windows")]
public sealed class WinMmMidiTransport : IMidiTransport
{
    public static readonly TimeSpan PollInterval = TimeSpan.FromSeconds(2);

    private readonly string _deviceMatch;
    private readonly object _gate = new();
    private readonly Channel<uint> _inbox = Channel.CreateUnbounded<uint>(new UnboundedChannelOptions { SingleReader = true });
    private readonly WinMmNative.MidiInProc _callback; // referencia viva para que el GC no la recoja
    private readonly CancellationTokenSource _cts = new();

    private IntPtr _in = IntPtr.Zero;
    private IntPtr _out = IntPtr.Zero;
    private string? _connectedName;
    private Timer? _watchdog;
    private Task? _dispatcher;
    private bool _disposed;

    public WinMmMidiTransport(string deviceMatch)
    {
        _deviceMatch = deviceMatch;
        _callback = OnMidiIn;
    }

    public string? ConnectedDeviceName
    {
        get { lock (_gate) return _connectedName; }
    }

    public event Action<MidiMessage>? MessageReceived;
    public event Action<string>? Connected;
    public event Action? Disconnected;

    /// <summary>Último error al intentar abrir la mesa (por ejemplo, si Serato la tiene ocupada).</summary>
    public string? LastError { get; private set; }

    public void Start()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        _dispatcher ??= Task.Run(DispatchLoop);
        _watchdog ??= new Timer(_ => Check(), null, TimeSpan.Zero, PollInterval);
    }

    public void Send(MidiMessage message)
    {
        lock (_gate)
        {
            if (_out != IntPtr.Zero) WinMmNative.midiOutShortMsg(_out, message.ToPacked());
        }
    }

    private void Check()
    {
        string? connected = null;
        string? lost = null;
        lock (_gate)
        {
            if (_disposed) return;

            var input = WinMmDevices.FindInput(_deviceMatch);
            if (_connectedName is not null)
            {
                if (input is null || input.Name != _connectedName)
                {
                    lost = _connectedName;
                    CloseHandles();
                }
            }

            if (_connectedName is null && input is not null && TryOpen(input))
            {
                connected = input.Name;
            }
        }

        if (lost is not null) Disconnected?.Invoke();
        if (connected is not null) Connected?.Invoke(connected);
    }

    private bool TryOpen(MidiDeviceInfo input)
    {
        var rc = WinMmNative.midiInOpen(out var hIn, input.Id, _callback, IntPtr.Zero, WinMmNative.CallbackFunction);
        if (rc != WinMmNative.MmSysErrNoError)
        {
            LastError = $"No se pudo abrir '{input.Name}' (código {rc}). ¿La tiene abierta Serato u otro programa?";
            return false;
        }

        rc = WinMmNative.midiInStart(hIn);
        if (rc != WinMmNative.MmSysErrNoError)
        {
            WinMmNative.midiInClose(hIn);
            LastError = $"No se pudo empezar a escuchar '{input.Name}' (código {rc}).";
            return false;
        }

        _in = hIn;
        var output = WinMmDevices.FindOutput(_deviceMatch);
        if (output is not null && WinMmNative.midiOutOpen(out var hOut, output.Id, IntPtr.Zero, IntPtr.Zero, 0) == WinMmNative.MmSysErrNoError)
        {
            _out = hOut;
        }

        _connectedName = input.Name;
        LastError = output is null ? "La mesa no expone salida MIDI: los LEDs no se podrán controlar." : null;
        return true;
    }

    private void CloseHandles()
    {
        if (_in != IntPtr.Zero)
        {
            WinMmNative.midiInStop(_in);
            WinMmNative.midiInReset(_in);
            WinMmNative.midiInClose(_in);
            _in = IntPtr.Zero;
        }
        if (_out != IntPtr.Zero)
        {
            WinMmNative.midiOutReset(_out);
            WinMmNative.midiOutClose(_out);
            _out = IntPtr.Zero;
        }
        _connectedName = null;
    }

    private void OnMidiIn(IntPtr hMidiIn, uint wMsg, IntPtr dwInstance, IntPtr dwParam1, IntPtr dwParam2)
    {
        if (wMsg == WinMmNative.MimData)
        {
            _inbox.Writer.TryWrite(unchecked((uint)dwParam1.ToInt64()));
        }
    }

    private async Task DispatchLoop()
    {
        try
        {
            await foreach (var packed in _inbox.Reader.ReadAllAsync(_cts.Token))
            {
                var message = MidiMessage.FromPacked(packed);
                if (message.Type == MidiMessageType.Other) continue;
                try
                {
                    MessageReceived?.Invoke(message);
                }
                catch (Exception ex)
                {
                    LastError = $"Error en un manejador MIDI: {ex.Message}";
                }
            }
        }
        catch (OperationCanceledException)
        {
        }
    }

    public void Dispose()
    {
        lock (_gate)
        {
            if (_disposed) return;
            _disposed = true;
            _watchdog?.Dispose();
            CloseHandles();
        }
        _inbox.Writer.TryComplete();
        _cts.Cancel();
        _cts.Dispose();
    }
}
