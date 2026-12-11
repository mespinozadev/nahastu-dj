namespace DjApp.Core.Midi;

public enum MidiMessageType
{
    NoteOff,
    NoteOn,
    ControlChange,
    Other
}

/// <summary>
/// Un mensaje MIDI corto (3 bytes). El canal va de 1 a 16, como lo muestran las mesas y los manuales.
/// </summary>
public readonly record struct MidiMessage(MidiMessageType Type, int Channel, int Number, int Value)
{
    public static MidiMessage FromBytes(byte status, byte data1, byte data2)
    {
        var channel = (status & 0x0F) + 1;
        var type = (status & 0xF0) switch
        {
            0x80 => MidiMessageType.NoteOff,
            0x90 => MidiMessageType.NoteOn,
            0xB0 => MidiMessageType.ControlChange,
            _ => MidiMessageType.Other
        };
        return new MidiMessage(type, channel, data1 & 0x7F, data2 & 0x7F);
    }

    /// <summary>Empaqueta el mensaje en el formato de winmm: status | data1 &lt;&lt; 8 | data2 &lt;&lt; 16.</summary>
    public uint ToPacked()
    {
        var statusHigh = Type switch
        {
            MidiMessageType.NoteOff => 0x80,
            MidiMessageType.NoteOn => 0x90,
            MidiMessageType.ControlChange => 0xB0,
            _ => throw new InvalidOperationException($"No se puede enviar un mensaje de tipo {Type}.")
        };
        var status = (uint)(statusHigh | ((Channel - 1) & 0x0F));
        return status | ((uint)(Number & 0x7F) << 8) | ((uint)(Value & 0x7F) << 16);
    }

    public static MidiMessage FromPacked(uint packed) =>
        FromBytes((byte)(packed & 0xFF), (byte)((packed >> 8) & 0xFF), (byte)((packed >> 16) & 0xFF));

    /// <summary>Botón pulsado: Note On con velocidad &gt; 0, o CC con valor &gt; 0.</summary>
    public bool IsPress => Type is MidiMessageType.NoteOn or MidiMessageType.ControlChange && Value > 0;

    /// <summary>Botón soltado: Note Off, o Note On / CC con valor 0.</summary>
    public bool IsRelease => Type == MidiMessageType.NoteOff || (Type is MidiMessageType.NoteOn or MidiMessageType.ControlChange && Value == 0);

    public MidiKey Key => new(Type == MidiMessageType.ControlChange ? MidiInputKind.ControlChange : MidiInputKind.Note, Channel, Number);

    public override string ToString() => Type switch
    {
        MidiMessageType.NoteOn => $"Note On   canal {Channel,2}  nota {Number,3}  vel {Value,3}",
        MidiMessageType.NoteOff => $"Note Off  canal {Channel,2}  nota {Number,3}  vel {Value,3}",
        MidiMessageType.ControlChange => $"CC        canal {Channel,2}  cc   {Number,3}  val {Value,3}",
        _ => $"Otro      canal {Channel,2}  {Number,3} {Value,3}"
    };
}

public enum MidiInputKind
{
    Note,
    ControlChange
}

/// <summary>Identifica un control físico: tipo de mensaje, canal y número. Note On y Note Off comparten clave.</summary>
public readonly record struct MidiKey(MidiInputKind Kind, int Channel, int Number)
{
    public override string ToString() => $"{(Kind == MidiInputKind.Note ? "nota" : "cc")} {Number} (canal {Channel})";
}
