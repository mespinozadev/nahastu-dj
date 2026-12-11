namespace DjApp.Core.Library;

/// <summary>
/// Biblioteca mínima: los archivos de audio de una carpeta (y subcarpetas), ordenados por nombre,
/// con un cursor que mueve el encoder de la mesa.
/// </summary>
public sealed class TrackLibrary
{
    public static readonly IReadOnlySet<string> Extensions =
        new HashSet<string>(StringComparer.OrdinalIgnoreCase) { ".mp3", ".wav", ".flac", ".m4a", ".aac", ".aiff", ".aif", ".wma" };

    private readonly object _gate = new();
    private int _selected;

    public TrackLibrary(IEnumerable<string> files)
    {
        Items = files
            .Where(f => Extensions.Contains(Path.GetExtension(f)))
            .OrderBy(Path.GetFileNameWithoutExtension, StringComparer.CurrentCultureIgnoreCase)
            .ToList();
    }

    public static TrackLibrary Scan(string folder) =>
        new(Directory.Exists(folder)
            ? Directory.EnumerateFiles(folder, "*", new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true })
            : Enumerable.Empty<string>());

    public IReadOnlyList<string> Items { get; }

    public int SelectedIndex { get { lock (_gate) return _selected; } }

    public string? Selected { get { lock (_gate) return Items.Count == 0 ? null : Items[_selected]; } }

    public void Move(int delta)
    {
        lock (_gate)
        {
            if (Items.Count == 0) return;
            _selected = Math.Clamp(_selected + delta, 0, Items.Count - 1);
        }
    }

    public static string TitleOf(string path) => Path.GetFileNameWithoutExtension(path);
}
