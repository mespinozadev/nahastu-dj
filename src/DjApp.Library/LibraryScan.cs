using DjApp.Core.Library;

namespace DjApp.Library;

/// <summary>Escanea las carpetas de música en segundo plano mientras ya puedes pinchar con lo que estaba guardado.</summary>
public sealed class LibraryScan(TrackLibrary library, IReadOnlyList<string> folders)
{
    private readonly CancellationTokenSource _cts = new();
    private Task? _task;

    public string Status { get; private set; } = "";
    public bool Running => _task is { IsCompleted: false };

    public void Start() => _task = Task.Run(() =>
    {
        var reader = new TagLibTagReader();
        int files = 0, added = 0, updated = 0, missing = 0;
        foreach (var folder in folders)
        {
            if (!Directory.Exists(folder))
            {
                Status = $"No existe la carpeta {folder}";
                continue;
            }
            try
            {
                var r = LibraryScanner.Scan(library, folder, reader, new SyncProgress(p => Status = $"escaneando {p.Seen}/{p.Total}…"), _cts.Token);
                files += r.Files;
                added += r.Added;
                updated += r.Updated;
                missing += r.Missing;
            }
            catch (OperationCanceledException)
            {
                return;
            }
            catch (Exception ex)
            {
                Status = $"error al escanear {folder}: {ex.Message}";
                return;
            }
        }
        Status = added + updated + missing == 0 ? "al día" :
            $"{added} nuevas · {updated} actualizadas" + (missing > 0 ? $" · {missing} ya no están" : "");
    });

    public void Stop()
    {
        _cts.Cancel();
        try { _task?.Wait(TimeSpan.FromSeconds(2)); } catch (AggregateException) { }
    }

    /// <summary>Progress que avisa en el mismo hilo (Progress&lt;T&gt; usaría el pool sin necesidad).</summary>
    private sealed class SyncProgress(Action<ScanProgress> report) : IProgress<ScanProgress>
    {
        public void Report(ScanProgress value) => report(value);
    }
}
