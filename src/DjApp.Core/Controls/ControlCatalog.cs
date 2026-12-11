namespace DjApp.Core.Controls;

public enum ControlKind
{
    /// <summary>Se pulsa y se suelta (play, cue, pads…).</summary>
    Button,

    /// <summary>Posición absoluta de 0 a 1 (faders, crossfader, perillas).</summary>
    Fader,

    /// <summary>Giro relativo sin tope (jog wheels, encoder de navegación).</summary>
    Encoder
}

public sealed record ControlDefinition(string Id, string Label, ControlKind Kind, bool HasLed = false);

/// <summary>
/// Controles de la Numark Party Mix que la app conoce. El modo aprender los recorre en este orden;
/// los que tu mesa no tenga se saltan con Enter.
/// </summary>
public static class ControlCatalog
{
    public static IReadOnlyList<ControlDefinition> PartyMix { get; } = Build();

    private static List<ControlDefinition> Build()
    {
        var list = new List<ControlDefinition>();
        foreach (var (deck, name) in new[] { ("a", "Deck A (izquierdo)"), ("b", "Deck B (derecho)") })
        {
            list.Add(new($"deck.{deck}.play", $"{name} · Play/Pausa", ControlKind.Button, HasLed: true));
            list.Add(new($"deck.{deck}.cue", $"{name} · Cue", ControlKind.Button, HasLed: true));
            list.Add(new($"deck.{deck}.sync", $"{name} · Sync", ControlKind.Button, HasLed: true));
            list.Add(new($"deck.{deck}.pfl", $"{name} · Auriculares (PFL)", ControlKind.Button, HasLed: true));
            list.Add(new($"deck.{deck}.scratch", $"{name} · Scratch", ControlKind.Button, HasLed: true));
            for (var pad = 1; pad <= 4; pad++)
            {
                list.Add(new($"deck.{deck}.pad{pad}", $"{name} · Pad {pad}", ControlKind.Button, HasLed: true));
            }
            list.Add(new($"deck.{deck}.mode.cue", $"{name} · Modo pads Cue", ControlKind.Button, HasLed: true));
            list.Add(new($"deck.{deck}.mode.loop", $"{name} · Modo pads Loop", ControlKind.Button, HasLed: true));
            list.Add(new($"deck.{deck}.mode.sampler", $"{name} · Modo pads Sampler", ControlKind.Button, HasLed: true));
            list.Add(new($"deck.{deck}.mode.effects", $"{name} · Modo pads Efectos", ControlKind.Button, HasLed: true));
            list.Add(new($"deck.{deck}.load", $"{name} · Cargar pista", ControlKind.Button));
            list.Add(new($"deck.{deck}.jog", $"{name} · Jog wheel (gírala)", ControlKind.Encoder));
            list.Add(new($"deck.{deck}.pitch", $"{name} · Fader de pitch", ControlKind.Fader));
            list.Add(new($"deck.{deck}.volume", $"{name} · Fader de volumen", ControlKind.Fader));
            list.Add(new($"deck.{deck}.gain", $"{name} · Ganancia", ControlKind.Fader));
            list.Add(new($"deck.{deck}.treble", $"{name} · EQ agudos", ControlKind.Fader));
            list.Add(new($"deck.{deck}.bass", $"{name} · EQ graves", ControlKind.Fader));
        }

        list.Add(new("mixer.crossfader", "Crossfader", ControlKind.Fader));
        list.Add(new("master.gain", "Volumen master", ControlKind.Fader));
        list.Add(new("master.head_gain", "Volumen auriculares", ControlKind.Fader));
        list.Add(new("master.head_mix", "Mezcla cue/master en auriculares", ControlKind.Fader));
        list.Add(new("browse.encoder", "Navegador · Girar encoder", ControlKind.Encoder));
        list.Add(new("browse.push", "Navegador · Pulsar encoder", ControlKind.Button));
        return list;
    }

    public static ControlDefinition? Find(string id) => PartyMix.FirstOrDefault(c => c.Id == id);
}
