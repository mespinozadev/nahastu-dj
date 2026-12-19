using DjApp.Core.Audio;
using DjApp.Core.Controls;

namespace DjApp.Core.Engine;

/// <summary>
/// Opciones de arranque comunes a la app de consola y a la de ventana (<c>--music</c>, <c>--db</c>, <c>--audio</c>…).
/// <see cref="View"/> solo la usa la ventana: <c>--view a|b|c</c> elige con qué vista arrancar.
/// </summary>
public sealed record AppOptions(
    IReadOnlyList<string> MusicFolders,
    string? DbPath,
    string AudioDevice,
    string? MidiDevice,
    string? MapPath,
    double PitchRange,
    bool InvertPitch,
    int LatencyMs,
    bool Keylock,
    double MinBpm,
    bool ListDevices,
    bool ShowHelp,
    string? View = null)
{
    public static AppOptions Parse(string[] args)
    {
        string? Value(string name)
        {
            var i = Array.IndexOf(args, name);
            return i >= 0 && i + 1 < args.Length ? args[i + 1] : null;
        }

        var music = args.Select((a, i) => (a, i)).Where(x => x.a == "--music" && x.i + 1 < args.Length).Select(x => args[x.i + 1]).ToList();
        if (music.Count == 0) music.Add(Environment.GetFolderPath(Environment.SpecialFolder.MyMusic));

        return new AppOptions(
            music,
            Value("--db"),
            Value("--audio") ?? PartyMixDefaults.DeviceMatch,
            Value("--midi"),
            Value("--map"),
            double.TryParse(Value("--pitch-range"), out var range) ? range / 100 : 0.08,
            args.Contains("--invert-pitch"),
            int.TryParse(Value("--latency"), out var latency) ? Math.Clamp(latency, 5, 200) : 30,
            args.Contains("--keylock"),
            double.TryParse(Value("--bpm-min"), System.Globalization.CultureInfo.InvariantCulture, out var minBpm) ? Math.Clamp(minBpm, 40, 150) : BeatDetector.DefaultMinBpm,
            args.Contains("--devices"),
            args.Contains("--help") || args.Contains("-h"),
            Value("--view")?.ToLowerInvariant());
    }
}
