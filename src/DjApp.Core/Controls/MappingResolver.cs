using DjApp.Core.Midi;

namespace DjApp.Core.Controls;

/// <summary>Traduce mensajes MIDI crudos a eventos de control usando un mapeo.</summary>
public sealed class MappingResolver
{
    private readonly Dictionary<MidiKey, ControlBinding> _byKey;
    private readonly Dictionary<string, ControlBinding> _byId;

    public MappingResolver(ControllerMapping mapping)
    {
        _byKey = new Dictionary<MidiKey, ControlBinding>();
        _byId = new Dictionary<string, ControlBinding>(StringComparer.Ordinal);
        foreach (var binding in mapping.Controls)
        {
            if (!_byKey.TryAdd(binding.Key, binding))
            {
                throw new InvalidDataException(
                    $"'{binding.Id}' y '{_byKey[binding.Key].Id}' usan el mismo mensaje MIDI ({binding.Key}).");
            }
            if (!_byId.TryAdd(binding.Id, binding))
            {
                throw new InvalidDataException($"El control '{binding.Id}' aparece dos veces en el mapeo.");
            }
        }
    }

    public ControlEvent? Resolve(MidiMessage message)
    {
        if (message.Type == MidiMessageType.Other) return null;
        if (!_byKey.TryGetValue(message.Key, out var binding)) return null;

        return binding.Control switch
        {
            ControlKind.Button => ControlEvent.Button(binding.Id, message.IsPress),
            ControlKind.Fader => ControlEvent.Fader(binding.Id, message.Value / 127.0),
            ControlKind.Encoder => DecodeRelative(message.Value) is var d && d != 0
                ? ControlEvent.Encoder(binding.Id, d)
                : null,
            _ => null
        };
    }

    /// <summary>
    /// Encoders relativos en complemento a dos de 7 bits, como los jog wheels de Numark:
    /// 1..63 = giro horario, 65..127 = antihorario (127 = -1). 0 y 64 no mueven.
    /// </summary>
    public static int DecodeRelative(int value) => value switch
    {
        0 or 64 => 0,
        < 64 => value,
        _ => value - 128
    };

    public MidiMessage? LedMessage(string controlId, bool on) =>
        _byId.TryGetValue(controlId, out var b) && b.Led is { } led ? led.ToMessage(on) : null;

    public IEnumerable<string> ControlsWithLed => _byId.Values.Where(b => b.Led is not null).Select(b => b.Id);
}
