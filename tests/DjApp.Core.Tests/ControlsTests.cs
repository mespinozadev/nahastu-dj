using DjApp.Core.Controls;
using DjApp.Core.Midi;

namespace DjApp.Core.Tests;

public class MidiMessageTests
{
    [Fact]
    public void Decodes_note_on_from_bytes_with_one_based_channel()
    {
        var m = MidiMessage.FromBytes(0x91, 11, 127);
        Assert.Equal(new MidiMessage(MidiMessageType.NoteOn, 2, 11, 127), m);
        Assert.True(m.IsPress);
    }

    [Fact]
    public void Note_on_with_zero_velocity_is_a_release()
    {
        var m = MidiMessage.FromBytes(0x90, 11, 0);
        Assert.True(m.IsRelease);
        Assert.False(m.IsPress);
    }

    [Fact]
    public void Packs_and_unpacks_round_trip()
    {
        var m = new MidiMessage(MidiMessageType.ControlChange, 16, 7, 64);
        Assert.Equal(m, MidiMessage.FromPacked(m.ToPacked()));
    }

    [Fact]
    public void Note_on_and_note_off_share_the_same_key()
    {
        var on = MidiMessage.FromBytes(0x90, 11, 127);
        var off = MidiMessage.FromBytes(0x80, 11, 0);
        Assert.Equal(on.Key, off.Key);
    }
}

public class MappingResolverTests
{
    private static ControllerMapping Sample() => new("Test", "Party Mix",
    [
        new ControlBinding("deck.a.play", ControlKind.Button, MidiInputKind.Note, 1, 11,
            new LedBinding(MidiInputKind.Note, 1, 11)),
        new ControlBinding("deck.a.volume", ControlKind.Fader, MidiInputKind.ControlChange, 1, 28),
        new ControlBinding("deck.a.jog", ControlKind.Encoder, MidiInputKind.ControlChange, 1, 6)
    ]);

    [Fact]
    public void Button_press_and_release()
    {
        var r = new MappingResolver(Sample());
        Assert.Equal(ControlEvent.Button("deck.a.play", true), r.Resolve(MidiMessage.FromBytes(0x90, 11, 127)));
        Assert.Equal(ControlEvent.Button("deck.a.play", false), r.Resolve(MidiMessage.FromBytes(0x80, 11, 0)));
    }

    [Fact]
    public void Fader_is_normalised_to_zero_one()
    {
        var r = new MappingResolver(Sample());
        Assert.Equal(1.0, r.Resolve(MidiMessage.FromBytes(0xB0, 28, 127))!.Value.Value);
        Assert.Equal(0.0, r.Resolve(MidiMessage.FromBytes(0xB0, 28, 0))!.Value.Value);
    }

    [Theory]
    [InlineData(1, 1)]
    [InlineData(3, 3)]
    [InlineData(127, -1)]
    [InlineData(125, -3)]
    public void Jog_decodes_relative_twos_complement(int raw, int expected)
    {
        var r = new MappingResolver(Sample());
        Assert.Equal(expected, r.Resolve(MidiMessage.FromBytes(0xB0, 6, (byte)raw))!.Value.Delta);
    }

    [Fact]
    public void Jog_value_64_produces_no_event()
    {
        var r = new MappingResolver(Sample());
        Assert.Null(r.Resolve(MidiMessage.FromBytes(0xB0, 6, 64)));
    }

    [Fact]
    public void Unmapped_message_is_ignored()
    {
        var r = new MappingResolver(Sample());
        Assert.Null(r.Resolve(MidiMessage.FromBytes(0x95, 99, 127)));
    }

    [Fact]
    public void Led_message_uses_led_binding()
    {
        var r = new MappingResolver(Sample());
        Assert.Equal(new MidiMessage(MidiMessageType.NoteOn, 1, 11, 127), r.LedMessage("deck.a.play", true));
        Assert.Equal(new MidiMessage(MidiMessageType.NoteOn, 1, 11, 0), r.LedMessage("deck.a.play", false));
        Assert.Null(r.LedMessage("deck.a.volume", true));
    }

    [Fact]
    public void Duplicate_midi_key_is_rejected()
    {
        var bad = new ControllerMapping("x", "x",
        [
            new ControlBinding("a", ControlKind.Button, MidiInputKind.Note, 1, 1),
            new ControlBinding("b", ControlKind.Button, MidiInputKind.Note, 1, 1)
        ]);
        Assert.Throws<InvalidDataException>(() => new MappingResolver(bad));
    }
}

public class MappingLearnerTests
{
    private static readonly ControlDefinition[] Controls =
    [
        new("deck.a.play", "Play", ControlKind.Button, HasLed: true),
        new("deck.a.volume", "Volumen", ControlKind.Fader),
        new("deck.a.jog", "Jog", ControlKind.Encoder)
    ];

    [Fact]
    public void Captures_each_control_in_order_and_ignores_the_tail_of_a_movement()
    {
        var l = new MappingLearner(Controls);

        Assert.Equal(LearnOutcome.Captured, l.Offer(MidiMessage.FromBytes(0x90, 11, 127)).Outcome);
        Assert.Equal(LearnOutcome.Ignored, l.Offer(MidiMessage.FromBytes(0x80, 11, 0)).Outcome);

        Assert.Equal(LearnOutcome.Captured, l.Offer(MidiMessage.FromBytes(0xB0, 28, 40)).Outcome);
        Assert.Equal(LearnOutcome.Ignored, l.Offer(MidiMessage.FromBytes(0xB0, 28, 41)).Outcome);

        Assert.Equal(LearnOutcome.Captured, l.Offer(MidiMessage.FromBytes(0xB0, 6, 1)).Outcome);
        Assert.True(l.IsComplete);

        var play = l.Bindings[0];
        Assert.Equal(new LedBinding(MidiInputKind.Note, 1, 11), play.Led);
        Assert.Null(l.Bindings[1].Led);
    }

    [Fact]
    public void Fader_does_not_accept_a_note()
    {
        var l = new MappingLearner(Controls);
        l.Skip();
        Assert.Equal(LearnOutcome.Ignored, l.Offer(MidiMessage.FromBytes(0x90, 50, 127)).Outcome);
        Assert.Equal("deck.a.volume", l.Current!.Id);
    }

    [Fact]
    public void Skip_moves_on_without_a_binding()
    {
        var l = new MappingLearner(Controls);
        l.Skip();
        Assert.Equal("deck.a.volume", l.Current!.Id);
        Assert.Empty(l.Bindings);
    }

    [Fact]
    public void Built_mapping_survives_json_round_trip()
    {
        var l = new MappingLearner(Controls);
        l.Offer(MidiMessage.FromBytes(0x90, 11, 127));
        l.Offer(MidiMessage.FromBytes(0xB0, 28, 40));
        var mapping = l.BuildMapping("Numark Party Mix", "Party Mix");

        var back = ControllerMapping.FromJson(mapping.ToJson());
        Assert.Equal(mapping.Name, back.Name);
        Assert.Equal(mapping.Controls, back.Controls);
    }
}

public class ControllerServiceTests
{
    private sealed class FakeTransport : IMidiTransport
    {
        public List<MidiMessage> Sent { get; } = new();
        public string? ConnectedDeviceName { get; private set; }
        public event Action<MidiMessage>? MessageReceived;
        public event Action<string>? Connected;
        public event Action? Disconnected;
        public void Start() { }
        public void Send(MidiMessage message) => Sent.Add(message);
        public void Receive(MidiMessage m) => MessageReceived?.Invoke(m);
        public void Plug() { ConnectedDeviceName = "Party Mix"; Connected?.Invoke("Party Mix"); }
        public void Unplug() { ConnectedDeviceName = null; Disconnected?.Invoke(); }
        public void Dispose() { }
    }

    private static ControllerMapping Mapping() => new("Test", "Party Mix",
    [
        new ControlBinding("deck.a.play", ControlKind.Button, MidiInputKind.Note, 1, 11,
            new LedBinding(MidiInputKind.Note, 1, 11))
    ]);

    [Fact]
    public void Emits_translated_events()
    {
        var t = new FakeTransport();
        using var s = new ControllerService(t, Mapping());
        var events = new List<ControlEvent>();
        s.ControlChanged += events.Add;

        t.Receive(MidiMessage.FromBytes(0x90, 11, 127));

        Assert.Equal([ControlEvent.Button("deck.a.play", true)], events);
    }

    [Fact]
    public void Repaints_leds_after_reconnecting()
    {
        var t = new FakeTransport();
        using var s = new ControllerService(t, Mapping());
        s.SetLed("deck.a.play", true);
        t.Sent.Clear();

        t.Unplug();
        t.Plug();

        Assert.Equal([new MidiMessage(MidiMessageType.NoteOn, 1, 11, 127)], t.Sent);
    }
}
