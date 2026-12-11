using System.Runtime.InteropServices;
using System.Runtime.Versioning;

namespace DjApp.Midi.WinMm;

public sealed record MidiDeviceInfo(uint Id, string Name);

/// <summary>Lista los puertos MIDI que ve Windows. Los índices cambian al enchufar o desenchufar.</summary>
[SupportedOSPlatform("windows")]
public static class WinMmDevices
{
    public static IReadOnlyList<MidiDeviceInfo> Inputs()
    {
        var count = WinMmNative.midiInGetNumDevs();
        var list = new List<MidiDeviceInfo>((int)count);
        for (uint i = 0; i < count; i++)
        {
            var caps = new WinMmNative.MidiInCaps();
            if (WinMmNative.midiInGetDevCaps((UIntPtr)i, ref caps, (uint)Marshal.SizeOf<WinMmNative.MidiInCaps>()) == WinMmNative.MmSysErrNoError)
            {
                list.Add(new MidiDeviceInfo(i, caps.szPname));
            }
        }
        return list;
    }

    public static IReadOnlyList<MidiDeviceInfo> Outputs()
    {
        var count = WinMmNative.midiOutGetNumDevs();
        var list = new List<MidiDeviceInfo>((int)count);
        for (uint i = 0; i < count; i++)
        {
            var caps = new WinMmNative.MidiOutCaps();
            if (WinMmNative.midiOutGetDevCaps((UIntPtr)i, ref caps, (uint)Marshal.SizeOf<WinMmNative.MidiOutCaps>()) == WinMmNative.MmSysErrNoError)
            {
                list.Add(new MidiDeviceInfo(i, caps.szPname));
            }
        }
        return list;
    }

    public static MidiDeviceInfo? FindInput(string match) =>
        Inputs().FirstOrDefault(d => d.Name.Contains(match, StringComparison.OrdinalIgnoreCase));

    public static MidiDeviceInfo? FindOutput(string match) =>
        Outputs().FirstOrDefault(d => d.Name.Contains(match, StringComparison.OrdinalIgnoreCase));
}
