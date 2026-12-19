using System.Globalization;

namespace DjApp.Core.Library;

/// <summary>
/// Limpia el BPM que viene en las etiquetas del archivo. Muchos programas lo guardan como texto con decimales
/// ("98.040000", "116,1") y TagLib# lo lee con la configuración regional de Windows: en español el punto es
/// separador de miles, así que "98.040000" acababa como 98040000. Aquí se lee siempre con punto o coma decimal y,
/// si aun así sale fuera de un rango de baile razonable, se reescala por potencias de 10 o se descarta.
/// </summary>
public static class TagBpm
{
    /// <summary>Por debajo de esto el BPM de una etiqueta no se cree.</summary>
    public const double Min = 40;

    /// <summary>Por encima de esto el BPM de una etiqueta se reescala (÷10, ÷100…) o se descarta.</summary>
    public const double Max = 250;

    /// <summary>Lee el texto de una etiqueta BPM ("98.04", "98,04", "98.040000", "128 BPM"). Null si no vale.</summary>
    public static double? Parse(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;
        var s = text.Trim();
        var end = 0;
        while (end < s.Length && (char.IsAsciiDigit(s[end]) || s[end] is '.' or ',')) end++;
        s = s[..end].Replace(',', '.');
        if (s.Count(c => c == '.') > 1) return null; // "1.234.567": no sabemos qué es
        return double.TryParse(s, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var bpm) ? Normalize(bpm) : null;
    }

    /// <summary>
    /// Deja el BPM en [<see cref="Min"/>, <see cref="Max"/>]: si es mayor lo divide entre 10 hasta que quepa
    /// (98040000 → 98.04, 1161 → 116.1); si es menor o no es un número, null.
    /// </summary>
    public static double? Normalize(double? bpm)
    {
        if (bpm is not { } b || double.IsNaN(b) || double.IsInfinity(b) || b <= 0) return null;
        for (var i = 0; i < 12 && b > Max; i++) b /= 10;
        if (b is < Min or > Max) return null;
        return Math.Round(b, 2);
    }

    /// <summary>¿Es un BPM de etiqueta que ya está limpio?</summary>
    public static bool IsValid(double bpm) => bpm is >= Min and <= Max;
}
