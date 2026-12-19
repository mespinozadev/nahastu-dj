namespace DjApp.Core.Library;

public sealed record ScanProgress(string Folder, int Seen, int Total, int Updated);

public sealed record ScanResult(int Files, int Added, int Updated, int Missing, int TagErrors);

/// <summary>
/// Recorre las carpetas de música y pone la biblioteca al día: lee las etiquetas de los archivos nuevos o
/// cambiados (por tamaño y fecha) y marca los que ya no están. Lo que la app calculó (BPM, rejilla,
/// tonalidad, cue) se conserva aunque cambien las etiquetas. Los demás archivos ni se abren, así que
/// volver a escanear una biblioteca grande tarda poco.
/// </summary>
public static class LibraryScanner
{
    private const int Batch = 200;

    public static IEnumerable<string> AudioFiles(string folder) =>
        Directory.Exists(folder)
            ? Directory.EnumerateFiles(folder, "*", new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true })
                .Where(TrackLibrary.IsAudioFile)
            : [];

    public static ScanResult Scan(TrackLibrary library, string folder, ITagReader? tags,
        IProgress<ScanProgress>? progress = null, CancellationToken ct = default)
    {
        var root = Path.GetFullPath(folder);
        var files = AudioFiles(root).ToList();
        var found = new HashSet<string>(files, StringComparer.OrdinalIgnoreCase);
        var pending = new List<TrackInfo>();
        int added = 0, updated = 0, tagErrors = 0, seen = 0;

        foreach (var path in files)
        {
            ct.ThrowIfCancellationRequested();
            seen++;
            FileInfo file;
            try
            {
                file = new FileInfo(path);
                if (!file.Exists) continue;
            }
            catch (IOException)
            {
                continue;
            }

            var existing = library.Find(path);
            var modified = file.LastWriteTimeUtc;
            if (existing is not null && !existing.Missing && existing.FileSize == file.Length && existing.Modified == modified) continue;

            var info = (existing ?? new TrackInfo(path) { Added = DateTime.UtcNow }) with
            {
                FileSize = file.Length,
                Modified = modified,
                Missing = false,
            };

            // Si solo volvió (estaba marcada como desaparecida) y no cambió, no hace falta releer etiquetas.
            var unchanged = existing is not null && existing.FileSize == file.Length && existing.Modified == modified;
            if (tags is not null && !unchanged)
            {
                try
                {
                    info = info.WithTags(tags.Read(path));
                }
                catch (Exception)
                {
                    tagErrors++; // etiquetas rotas: la pista se queda con el nombre del archivo
                }
            }

            if (existing is null) added++;
            else updated++;
            pending.Add(info);

            if (pending.Count >= Batch)
            {
                library.Upsert(pending);
                pending.Clear();
                progress?.Report(new ScanProgress(root, seen, files.Count, added + updated));
            }
        }

        library.Upsert(pending);
        var missing = library.MarkMissing(root, found);
        progress?.Report(new ScanProgress(root, seen, files.Count, added + updated));
        return new ScanResult(files.Count, added, updated, missing, tagErrors);
    }
}
