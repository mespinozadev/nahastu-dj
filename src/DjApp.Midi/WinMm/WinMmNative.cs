using System.Runtime.InteropServices;

namespace DjApp.Midi.WinMm;

/// <summary>Llamadas a la API MIDI de Windows (winmm.dll). Sin dependencias externas.</summary>
internal static class WinMmNative
{
    public const int MaxPnameLen = 32;
    public const uint CallbackFunction = 0x00030000;
    public const uint MimData = 0x3C3;
    public const uint MmSysErrNoError = 0;

    public delegate void MidiInProc(IntPtr hMidiIn, uint wMsg, IntPtr dwInstance, IntPtr dwParam1, IntPtr dwParam2);

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    public struct MidiInCaps
    {
        public ushort wMid;
        public ushort wPid;
        public uint vDriverVersion;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = MaxPnameLen)]
        public string szPname;
        public uint dwSupport;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    public struct MidiOutCaps
    {
        public ushort wMid;
        public ushort wPid;
        public uint vDriverVersion;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = MaxPnameLen)]
        public string szPname;
        public ushort wTechnology;
        public ushort wVoices;
        public ushort wNotes;
        public ushort wChannelMask;
        public uint dwSupport;
    }

    [DllImport("winmm.dll")]
    public static extern uint midiInGetNumDevs();

    [DllImport("winmm.dll", CharSet = CharSet.Unicode, EntryPoint = "midiInGetDevCapsW")]
    public static extern uint midiInGetDevCaps(UIntPtr uDeviceId, ref MidiInCaps caps, uint cbMidiInCaps);

    [DllImport("winmm.dll")]
    public static extern uint midiInOpen(out IntPtr lphMidiIn, uint uDeviceId, MidiInProc dwCallback, IntPtr dwInstance, uint dwFlags);

    [DllImport("winmm.dll")]
    public static extern uint midiInStart(IntPtr hMidiIn);

    [DllImport("winmm.dll")]
    public static extern uint midiInStop(IntPtr hMidiIn);

    [DllImport("winmm.dll")]
    public static extern uint midiInReset(IntPtr hMidiIn);

    [DllImport("winmm.dll")]
    public static extern uint midiInClose(IntPtr hMidiIn);

    [DllImport("winmm.dll")]
    public static extern uint midiOutGetNumDevs();

    [DllImport("winmm.dll", CharSet = CharSet.Unicode, EntryPoint = "midiOutGetDevCapsW")]
    public static extern uint midiOutGetDevCaps(UIntPtr uDeviceId, ref MidiOutCaps caps, uint cbMidiOutCaps);

    [DllImport("winmm.dll")]
    public static extern uint midiOutOpen(out IntPtr lphMidiOut, uint uDeviceId, IntPtr dwCallback, IntPtr dwInstance, uint dwFlags);

    [DllImport("winmm.dll")]
    public static extern uint midiOutShortMsg(IntPtr hMidiOut, uint dwMsg);

    [DllImport("winmm.dll")]
    public static extern uint midiOutReset(IntPtr hMidiOut);

    [DllImport("winmm.dll")]
    public static extern uint midiOutClose(IntPtr hMidiOut);
}
