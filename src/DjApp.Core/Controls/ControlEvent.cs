namespace DjApp.Core.Controls;

/// <summary>
/// Lo que hizo el DJ con un control, ya traducido. Según el tipo:
/// botón → <see cref="Pressed"/>; fader → <see cref="Value"/> de 0 a 1; encoder → <see cref="Delta"/> con signo.
/// </summary>
public readonly record struct ControlEvent(string ControlId, ControlKind Kind, bool Pressed, double Value, int Delta)
{
    public static ControlEvent Button(string id, bool pressed) => new(id, ControlKind.Button, pressed, pressed ? 1 : 0, 0);
    public static ControlEvent Fader(string id, double value) => new(id, ControlKind.Fader, false, value, 0);
    public static ControlEvent Encoder(string id, int delta) => new(id, ControlKind.Encoder, false, 0, delta);

    public override string ToString() => Kind switch
    {
        ControlKind.Button => $"{ControlId} {(Pressed ? "pulsado" : "soltado")}",
        ControlKind.Fader => $"{ControlId} = {Value:P0}",
        ControlKind.Encoder => $"{ControlId} {(Delta > 0 ? "+" : "")}{Delta}",
        _ => ControlId
    };
}
