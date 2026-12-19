namespace DjApp.UI.ViewModels;

/// <summary>
/// Convierte picos lineales en lo que muestra un medidor: escala en dB de <see cref="FloorDb"/> a
/// <see cref="CeilingDb"/>, con caída suave (como una aguja) para que se pueda leer.
/// </summary>
public static class MeterMath
{
    public const double FloorDb = -36;
    public const double CeilingDb = 6;

    /// <summary>Cuánto baja el medidor por segundo, en fracción de la escala (≈ 21 dB/s).</summary>
    public const double FallPerSecond = 0.5;

    /// <summary>Pico lineal (1 = 0 dBFS) a posición 0..1 en el medidor.</summary>
    public static double ToMeter(double peak)
    {
        if (peak <= 0) return 0;
        var db = 20 * Math.Log10(peak);
        return Math.Clamp((db - FloorDb) / (CeilingDb - FloorDb), 0, 1);
    }

    /// <summary>Posición de 0 dBFS en el medidor (a partir de aquí, rojo).</summary>
    public static double ZeroDb => (0 - FloorDb) / (CeilingDb - FloorDb);

    /// <summary>Posición de −6 dBFS (a partir de aquí, amarillo).</summary>
    public static double WarnDb => (-6 - FloorDb) / (CeilingDb - FloorDb);

    /// <summary>Sube al instante con un pico nuevo y cae poco a poco.</summary>
    public static double Smooth(double shown, double peak, double seconds)
    {
        var target = ToMeter(peak);
        var fallen = shown - FallPerSecond * seconds;
        return Math.Max(target, Math.Max(0, fallen));
    }
}
