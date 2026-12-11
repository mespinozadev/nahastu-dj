using DjApp.Core.Midi;

namespace DjApp.Core.Controls;

/// <summary>
/// Mapa MIDI de fábrica de la Numark Party Mix, tomado del mapeo de código abierto de Mixxx
/// (res/controllers/Numark-Party-Mix.midi.xml). Con esto la mesa funciona sin pasar por el modo aprender.
/// Canales: 1 = deck A, 2 = deck B, 5/6 = pads de A/B, 16 = controles globales.
/// Los LEDs se encienden con 127 y se atenúan con 1, como hace Mixxx.
/// </summary>
public static class PartyMixDefaults
{
    public const string DeviceMatch = "Party Mix";
    private const int LedOn = 0x7F;
    private const int LedDim = 0x01;

    public static ControllerMapping Mapping { get; } = Build();

    private static ControllerMapping Build()
    {
        var controls = new List<ControlBinding>();

        foreach (var (deck, ch, padCh, loadNote) in new[] { ("a", 1, 5, 0x02), ("b", 2, 6, 0x03) })
        {
            controls.Add(ButtonWithLed($"deck.{deck}.play", ch, 0x00));
            controls.Add(ButtonWithLed($"deck.{deck}.cue", ch, 0x01));
            controls.Add(ButtonWithLed($"deck.{deck}.sync", ch, 0x02));
            controls.Add(ButtonWithLed($"deck.{deck}.scratch", ch, 0x07));
            controls.Add(ButtonWithLed($"deck.{deck}.pfl", ch, 0x1B));
            controls.Add(Cc($"deck.{deck}.jog", ControlKind.Encoder, ch, 0x06));
            controls.Add(Cc($"deck.{deck}.pitch", ControlKind.Fader, ch, 0x09));
            controls.Add(Cc($"deck.{deck}.gain", ControlKind.Fader, ch, 0x17));
            controls.Add(Cc($"deck.{deck}.treble", ControlKind.Fader, ch, 0x18));
            controls.Add(Cc($"deck.{deck}.bass", ControlKind.Fader, ch, 0x19));
            controls.Add(Cc($"deck.{deck}.volume", ControlKind.Fader, ch, 0x1C));

            for (var i = 0; i < 4; i++)
            {
                controls.Add(ButtonWithLed($"deck.{deck}.pad{i + 1}", padCh, 0x14 + i));
            }
            controls.Add(ButtonWithLed($"deck.{deck}.mode.cue", padCh, 0x00));
            controls.Add(ButtonWithLed($"deck.{deck}.mode.loop", padCh, 0x0B));
            controls.Add(ButtonWithLed($"deck.{deck}.mode.sampler", padCh, 0x0E));
            controls.Add(ButtonWithLed($"deck.{deck}.mode.effects", padCh, 0x18));

            controls.Add(new ControlBinding($"deck.{deck}.load", ControlKind.Button, MidiInputKind.Note, 16, loadNote));
        }

        controls.Add(Cc("mixer.crossfader", ControlKind.Fader, 16, 0x08));
        controls.Add(Cc("master.gain", ControlKind.Fader, 16, 0x0A));
        controls.Add(Cc("master.head_gain", ControlKind.Fader, 16, 0x0C));
        controls.Add(Cc("master.head_mix", ControlKind.Fader, 16, 0x0D));
        controls.Add(Cc("browse.encoder", ControlKind.Encoder, 16, 0x00));
        controls.Add(new ControlBinding("browse.push", ControlKind.Button, MidiInputKind.Note, 16, 0x00));

        return new ControllerMapping("Numark Party Mix (de fábrica)", DeviceMatch, controls);
    }

    private static ControlBinding ButtonWithLed(string id, int channel, int note) =>
        new(id, ControlKind.Button, MidiInputKind.Note, channel, note,
            new LedBinding(MidiInputKind.Note, channel, note, LedOn, LedDim));

    private static ControlBinding Cc(string id, ControlKind kind, int channel, int number) =>
        new(id, kind, MidiInputKind.ControlChange, channel, number);
}
