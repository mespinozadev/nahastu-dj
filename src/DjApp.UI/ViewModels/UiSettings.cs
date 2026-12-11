using System.Text.Json;

namespace DjApp.UI.ViewModels;

/// <summary>Las tres vistas de la fase 6, para probarlas con la mesa y quedarse con una.</summary>
public enum UiLayout
{
    /// <summary>A · Cabina clásica: ondas apiladas arriba, decks y mezclador, biblioteca abajo.</summary>
    Cabina,

    /// <summary>B · Ondas verticales: ondas en vertical entre los decks, biblioteca grande a la derecha.</summary>
    Ondas,

    /// <summary>C · Modo escenario: BPM y tiempo enormes, aviso de fin y siguientes compatibles.</summary>
    Escenario
}

/// <summary>Ajustes de la interfaz que se recuerdan entre sesiones (por ahora, la última vista).</summary>
public sealed class UiSettings
{
    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true };

    public UiLayout Layout { get; set; } = UiLayout.Cabina;

    public static string DefaultPath => System.IO.Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Nahastu", "interfaz.json");

    /// <summary>Lee los ajustes; si el archivo no existe o está roto, valen los de por defecto.</summary>
    public static UiSettings Load(string path)
    {
        try
        {
            if (File.Exists(path)) return JsonSerializer.Deserialize<UiSettings>(File.ReadAllText(path), Json) ?? new();
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException)
        {
        }
        return new UiSettings();
    }

    /// <summary>Guarda sin quejarse si no puede (no es grave perder la última vista).</summary>
    public bool Save(string path)
    {
        try
        {
            Directory.CreateDirectory(System.IO.Path.GetDirectoryName(path)!);
            File.WriteAllText(path, JsonSerializer.Serialize(this, Json));
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    /// <summary>"a", "b", "c", "cabina", "ondas", "escenario" → vista.</summary>
    public static UiLayout? ParseLayout(string? text) => text?.Trim().ToLowerInvariant() switch
    {
        "a" or "cabina" or "clasica" or "clásica" => UiLayout.Cabina,
        "b" or "ondas" or "vertical" or "verticales" => UiLayout.Ondas,
        "c" or "escenario" or "stage" => UiLayout.Escenario,
        _ => null
    };
}
