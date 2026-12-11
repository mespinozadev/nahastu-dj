using System.Text.Json;
using System.Text.Json.Serialization;
using DjApp.Core.Midi;

namespace DjApp.Core.Controls;

/// <summary>Un mensaje MIDI de salida para encender o apagar un LED.</summary>
public sealed record LedBinding(MidiInputKind Kind, int Channel, int Number, int OnValue = 127, int OffValue = 0)
{
    public MidiMessage ToMessage(bool on) => new(
        Kind == MidiInputKind.Note ? MidiMessageType.NoteOn : MidiMessageType.ControlChange,
        Channel, Number, on ? OnValue : OffValue);
}

/// <summary>Une un control de la app con el mensaje MIDI que manda la mesa.</summary>
public sealed record ControlBinding(
    string Id,
    ControlKind Control,
    MidiInputKind Kind,
    int Channel,
    int Number,
    LedBinding? Led = null)
{
    [JsonIgnore]
    public MidiKey Key => new(Kind, Channel, Number);
}

/// <summary>Mapa completo de una mesa. Se guarda en JSON y se puede editar a mano.</summary>
public sealed record ControllerMapping(string Name, string DeviceMatch, IReadOnlyList<ControlBinding> Controls)
{
    public int Version { get; init; } = 1;

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase) }
    };

    public string ToJson() => JsonSerializer.Serialize(this, JsonOptions);

    public static ControllerMapping FromJson(string json) =>
        JsonSerializer.Deserialize<ControllerMapping>(json, JsonOptions)
        ?? throw new InvalidDataException("El archivo de mapeo está vacío.");

    public static ControllerMapping Load(string path) => FromJson(File.ReadAllText(path));

    public void Save(string path)
    {
        var dir = Path.GetDirectoryName(Path.GetFullPath(path));
        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
        File.WriteAllText(path, ToJson());
    }
}
