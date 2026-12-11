using DjApp.Core.Midi;

namespace DjApp.Core.Controls;

public enum LearnOutcome
{
    /// <summary>Se guardó el control actual y se pasó al siguiente.</summary>
    Captured,

    /// <summary>El mensaje no sirve para este control (soltar un botón, tipo equivocado, ya usado…).</summary>
    Ignored
}

public readonly record struct LearnResult(LearnOutcome Outcome, ControlBinding? Binding, string? Reason)
{
    public static LearnResult Ignore(string reason) => new(LearnOutcome.Ignored, null, reason);
}

/// <summary>
/// Modo aprender: recorre los controles uno a uno y apunta qué mensaje MIDI manda la mesa para cada uno.
/// Sin temporizadores: tras capturar un control, su mensaje queda "usado" y el resto de ese movimiento se ignora.
/// </summary>
public sealed class MappingLearner
{
    private readonly IReadOnlyList<ControlDefinition> _controls;
    private readonly List<ControlBinding> _bindings = new();
    private readonly HashSet<MidiKey> _usedKeys = new();
    private int _index;

    public MappingLearner(IReadOnlyList<ControlDefinition> controls) => _controls = controls;

    public ControlDefinition? Current => _index < _controls.Count ? _controls[_index] : null;
    public int Position => _index;
    public int Total => _controls.Count;
    public bool IsComplete => _index >= _controls.Count;
    public IReadOnlyList<ControlBinding> Bindings => _bindings;

    public void Skip()
    {
        if (!IsComplete) _index++;
    }

    public LearnResult Offer(MidiMessage message)
    {
        if (Current is not { } control) return LearnResult.Ignore("ya terminó");
        if (message.Type == MidiMessageType.Other) return LearnResult.Ignore("tipo de mensaje no soportado");
        if (_usedKeys.Contains(message.Key)) return LearnResult.Ignore($"{message.Key} ya está asignado");

        switch (control.Kind)
        {
            case ControlKind.Button when !message.IsPress:
                return LearnResult.Ignore("botón soltado");
            case ControlKind.Fader or ControlKind.Encoder when message.Type != MidiMessageType.ControlChange:
                return LearnResult.Ignore("se esperaba un fader o rueda (CC), llegó una nota");
        }

        var key = message.Key;
        LedBinding? led = control.HasLed ? new LedBinding(key.Kind, key.Channel, key.Number) : null;
        var binding = new ControlBinding(control.Id, control.Kind, key.Kind, key.Channel, key.Number, led);

        _bindings.Add(binding);
        _usedKeys.Add(key);
        _index++;
        return new LearnResult(LearnOutcome.Captured, binding, null);
    }

    public ControllerMapping BuildMapping(string name, string deviceMatch) => new(name, deviceMatch, _bindings.ToList());
}
