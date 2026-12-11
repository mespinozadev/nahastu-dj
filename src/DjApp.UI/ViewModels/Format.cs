using System.Globalization;

namespace DjApp.UI.ViewModels;

/// <summary>Cómo se escriben los números en pantalla (tiempos, BPM, pitch).</summary>
public static class Format
{
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    /// <summary>1:48 (o 61:05 en pistas largas).</summary>
    public static string Time(TimeSpan t)
    {
        if (t < TimeSpan.Zero) t = TimeSpan.Zero;
        return $"{(int)t.TotalMinutes}:{t.Seconds:00}";
    }

    /// <summary>−2:31: tiempo que queda.</summary>
    public static string Remaining(TimeSpan t) => "−" + Time(t);

    public static string Bpm(double? bpm) => bpm is { } b ? b.ToString("0.0", Inv) : "—";

    /// <summary>+1.6 % · −0.4 % · 0.0 %.</summary>
    public static string Pitch(double percent)
    {
        var r = Math.Round(percent, 1);
        return r switch
        {
            > 0 => "+" + r.ToString("0.0", Inv) + " %",
            < 0 => "−" + (-r).ToString("0.0", Inv) + " %",
            _ => "0.0 %"
        };
    }
}
