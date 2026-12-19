using System.Text.RegularExpressions;

namespace DjApp.Core.Library;

/// <summary>
/// Tonalidad de una pista: la nota base (0 = Do, 1 = Do#… 11 = Si) y si es menor.
/// Se muestra en notación Camelot (8A = La menor, 8B = Do mayor), la de la rueda de mezcla armónica:
/// dos pistas casan si tienen el mismo número, o la misma letra y números vecinos.
/// </summary>
public readonly partial record struct MusicalKey
{
    private static readonly string[] MajorNames = ["C", "Db", "D", "Eb", "E", "F", "F#", "G", "Ab", "A", "Bb", "B"];
    private static readonly string[] MinorNames = ["Cm", "C#m", "Dm", "Ebm", "Em", "Fm", "F#m", "Gm", "G#m", "Am", "Bbm", "Bm"];

    public MusicalKey(int tonic, bool minor)
    {
        Tonic = ((tonic % 12) + 12) % 12;
        Minor = minor;
    }

    /// <summary>0 = Do … 11 = Si.</summary>
    public int Tonic { get; }

    public bool Minor { get; }

    /// <summary>Número de la rueda Camelot (1-12).</summary>
    public int CamelotNumber
    {
        get
        {
            var major = Minor ? Tonic + 3 : Tonic; // una menor comparte número con su relativa mayor
            return (major * 7 % 12 + 7) % 12 + 1;
        }
    }

    /// <summary>"8A", "11B"…</summary>
    public string Camelot => $"{CamelotNumber}{(Minor ? 'A' : 'B')}";

    /// <summary>"Am", "C", "F#m"…</summary>
    public string Name => Minor ? MinorNames[Tonic] : MajorNames[Tonic];

    public override string ToString() => Camelot;

    /// <summary>
    /// Pasos en la rueda Camelot hasta la otra tonalidad: 0 = la misma, 1 = vecina o relativa (casan bien),
    /// 2 o más = choca. Cambiar de letra cuenta un paso.
    /// </summary>
    public int DistanceTo(MusicalKey other)
    {
        var diff = Math.Abs(CamelotNumber - other.CamelotNumber);
        diff = Math.Min(diff, 12 - diff);
        return diff + (Minor == other.Minor ? 0 : 1);
    }

    /// <summary>Misma tonalidad, la relativa (8A↔8B) o una vecina con la misma letra (8A↔7A, 9A).</summary>
    public bool IsCompatibleWith(MusicalKey other) => DistanceTo(other) <= 1;

    public static MusicalKey FromCamelot(int number, bool minor)
    {
        if (number is < 1 or > 12) throw new ArgumentOutOfRangeException(nameof(number));
        // Inverso de CamelotNumber: 8B = Do, y cada paso sube una quinta (7 semitonos).
        var major = (number - 8) * 7 % 12;
        return new MusicalKey(minor ? major - 3 : major, minor);
    }

    /// <summary>
    /// Lee la tonalidad como la escriben Serato, Rekordbox, Mixed In Key o un humano:
    /// "8A", "Am", "A minor", "Amin", "C#m", "Dbm", "C", "Cmaj", "Do menor", Open Key ("1m", "6d")…
    /// Devuelve null si no la entiende.
    /// </summary>
    public static MusicalKey? Parse(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;
        var t = text.Trim();

        var camelot = CamelotPattern().Match(t);
        if (camelot.Success)
        {
            var n = int.Parse(camelot.Groups[1].Value);
            if (n is >= 1 and <= 12) return FromCamelot(n, char.ToUpperInvariant(camelot.Groups[2].Value[0]) == 'A');
        }

        var open = OpenKeyPattern().Match(t);
        if (open.Success)
        {
            var n = int.Parse(open.Groups[1].Value);
            if (n is >= 1 and <= 12) return FromCamelot((n + 6) % 12 + 1, char.ToLowerInvariant(open.Groups[2].Value[0]) == 'm');
        }

        var note = NotePattern().Match(t);
        if (note.Success)
        {
            var tonic = Letter(note.Groups[1].Value);
            if (tonic is null) return null;
            var accidental = note.Groups[2].Value;
            var value = tonic.Value + (accidental is "#" or "♯" ? 1 : accidental is "b" or "♭" ? -1 : 0);
            var mode = note.Groups[3].Value.Trim().ToLowerInvariant();
            var minor = mode is "m" or "min" or "minor" or "menor" or "moll" or "-";
            var major = mode is "" or "maj" or "major" or "mayor" or "dur" or "M";
            if (!minor && !major) return null;
            return new MusicalKey(value, minor);
        }
        return null;
    }

    private static int? Letter(string s) => s.ToLowerInvariant() switch
    {
        "c" or "do" => 0,
        "d" or "re" => 2,
        "e" or "mi" => 4,
        "f" or "fa" => 5,
        "g" or "sol" => 7,
        "a" or "la" => 9,
        "b" or "si" => 11,
        _ => null
    };

    [GeneratedRegex(@"^0?(\d{1,2})\s*([AaBb])$")]
    private static partial Regex CamelotPattern();

    [GeneratedRegex(@"^0?(\d{1,2})\s*([mMdD])$")]
    private static partial Regex OpenKeyPattern();

    [GeneratedRegex(@"^(do|re|mi|fa|sol|la|si|[A-Ga-g])\s*([#♯b♭]?)\s*(m|min|minor|menor|moll|-|maj|major|mayor|dur|M)?$", RegexOptions.IgnoreCase)]
    private static partial Regex NotePattern();
}
