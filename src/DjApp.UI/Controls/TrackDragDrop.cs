using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using Avalonia.VisualTree;
using DjApp.Core.Library;
using DjApp.UI.ViewModels;

namespace DjApp.UI.Controls;

/// <summary>
/// Arrastrar y soltar pistas sobre los decks, en las tres vistas.
/// <list type="bullet">
/// <item><c>TrackDragDrop.IsSource="True"</c> en una lista (ListBox o ItemsControl) cuyas filas son
/// <see cref="TrackRowViewModel"/>: se puede arrastrar cualquier fila o tarjeta.</item>
/// <item><c>TrackDragDrop.IsDeckTarget="True"</c> en un deck (con un <see cref="DeckViewModel"/> de contexto):
/// acepta pistas de la biblioteca y archivos del Explorador. Mientras pasa algo por encima lleva la clase
/// <c>dropping</c> (o <c>refusing</c> si el deck está sonando).</item>
/// </list>
/// La pista viaja en un formato propio y además como texto (la ruta), y en Windows pasa por OLE: por eso el formato
/// es de aplicación (texto), no "en proceso", que no sobrevive al viaje. Todo se apunta en <see cref="Log"/>.
/// </summary>
public static class TrackDragDrop
{
    /// <summary>Formato propio: la ruta de una pista de la biblioteca.</summary>
    public static readonly DataFormat<string> TrackFormat = DataFormat.CreateStringApplicationFormat("nahastu-track");

    /// <summary>Píxeles que hay que mover el ratón con el botón pulsado para empezar a arrastrar.</summary>
    public const double Threshold = 6;

    public static readonly AttachedProperty<bool> IsSourceProperty =
        AvaloniaProperty.RegisterAttached<Control, bool>("IsSource", typeof(TrackDragDrop));

    public static readonly AttachedProperty<bool> IsDeckTargetProperty =
        AvaloniaProperty.RegisterAttached<Control, bool>("IsDeckTarget", typeof(TrackDragDrop));

    private sealed record Press(PointerPressedEventArgs Args, Point At, string Path);

    private static readonly AttachedProperty<Press?> PressProperty =
        AvaloniaProperty.RegisterAttached<Control, Press?>("Press", typeof(TrackDragDrop));

    /// <summary>Diario de arrastres para diagnosticar (null = no apuntar). Por defecto %LOCALAPPDATA%\Nahastu\arrastrar.log.</summary>
    public static string? Log { get; set; } = System.IO.Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Nahastu", "arrastrar.log");

    static TrackDragDrop()
    {
        IsSourceProperty.Changed.AddClassHandler<Control>((c, e) =>
        {
            const RoutingStrategies routes = RoutingStrategies.Tunnel | RoutingStrategies.Bubble;
            if (e.NewValue is true)
            {
                // La lista y los botones ya atienden el clic: escuchamos también los eventos que marcaron.
                c.AddHandler(InputElement.PointerPressedEvent, OnPressed, routes, true);
                c.AddHandler(InputElement.PointerMovedEvent, OnMoved, routes, true);
                c.AddHandler(InputElement.PointerReleasedEvent, OnReleased, routes, true);
            }
            else
            {
                c.RemoveHandler(InputElement.PointerPressedEvent, OnPressed);
                c.RemoveHandler(InputElement.PointerMovedEvent, OnMoved);
                c.RemoveHandler(InputElement.PointerReleasedEvent, OnReleased);
            }
        });

        IsDeckTargetProperty.Changed.AddClassHandler<Control>((c, e) =>
        {
            var on = e.NewValue is true;
            DragDrop.SetAllowDrop(c, on);
            if (on)
            {
                c.AddHandler(DragDrop.DragEnterEvent, OnDragEnter);
                c.AddHandler(DragDrop.DragOverEvent, OnDragOver);
                c.AddHandler(DragDrop.DragLeaveEvent, OnDragLeave);
                c.AddHandler(DragDrop.DropEvent, OnDrop);
            }
            else
            {
                c.RemoveHandler(DragDrop.DragEnterEvent, OnDragEnter);
                c.RemoveHandler(DragDrop.DragOverEvent, OnDragOver);
                c.RemoveHandler(DragDrop.DragLeaveEvent, OnDragLeave);
                c.RemoveHandler(DragDrop.DropEvent, OnDrop);
            }
        });
    }

    public static bool GetIsSource(Control c) => c.GetValue(IsSourceProperty);
    public static void SetIsSource(Control c, bool value) => c.SetValue(IsSourceProperty, value);
    public static bool GetIsDeckTarget(Control c) => c.GetValue(IsDeckTargetProperty);
    public static void SetIsDeckTarget(Control c, bool value) => c.SetValue(IsDeckTargetProperty, value);

    // ---------- Origen: filas y tarjetas ----------

    /// <summary>La pista de la fila o tarjeta donde se pulsó (subiendo desde lo que hay bajo el ratón).</summary>
    public static TrackRowViewModel? RowAt(object? source)
    {
        for (var v = source as Visual; v is not null; v = v.GetVisualParent())
        {
            if (v is StyledElement { DataContext: TrackRowViewModel row }) return row;
        }
        return null;
    }

    private static void OnPressed(object? sender, PointerPressedEventArgs e)
    {
        if (sender is not Control c) return;
        if (!e.GetCurrentPoint(c).Properties.IsLeftButtonPressed || RowAt(e.Source) is not { } row)
        {
            c.ClearValue(PressProperty);
            return;
        }
        c.SetValue(PressProperty, new Press(e, e.GetPosition(c), row.Path));
    }

    private static void OnReleased(object? sender, PointerReleasedEventArgs e)
    {
        if (sender is Control c) c.ClearValue(PressProperty);
    }

    private static async void OnMoved(object? sender, PointerEventArgs e)
    {
        if (sender is not Control c || c.GetValue(PressProperty) is not { } press) return;
        if (!e.GetCurrentPoint(c).Properties.IsLeftButtonPressed)
        {
            c.ClearValue(PressProperty);
            return;
        }
        var now = e.GetPosition(c);
        if (Math.Abs(now.X - press.At.X) < Threshold && Math.Abs(now.Y - press.At.Y) < Threshold) return;
        c.ClearValue(PressProperty);

        Write($"arrastrar: {press.Path}");
        try
        {
            var result = await DragDrop.DoDragDropAsync(press.Args, Carrying(press.Path), DragDropEffects.Copy);
            Write($"arrastre terminado: {result}");
        }
        catch (Exception ex)
        {
            Write($"arrastre falló: {ex.GetType().Name}: {ex.Message}");
        }
    }

    /// <summary>Lo que viaja al arrastrar una pista: el formato propio y la ruta como texto.</summary>
    public static IDataTransfer Carrying(string path)
    {
        var data = new DataTransfer();
        var item = new DataTransferItem();
        item.Set(TrackFormat, path);
        item.SetText(path);
        data.Add(item);
        return data;
    }

    // ---------- Destino: los decks ----------

    /// <summary>Rutas que trae lo que se arrastra: una pista de la biblioteca, archivos del Explorador o texto con una ruta.</summary>
    public static IReadOnlyList<string> PathsIn(IDataTransfer? data)
    {
        if (data is null) return [];
        if (Safe(() => data.TryGetValue(TrackFormat)) is { Length: > 0 } track) return [track];
        if (Safe(() => data.TryGetFiles()) is { } files)
        {
            var local = files.Select(f => f.TryGetLocalPath()).OfType<string>().ToList();
            if (local.Count > 0) return local;
        }
        if (Safe(() => data.TryGetText())?.Trim().Trim('"') is { Length: > 0 } text && TrackLibrary.IsAudioFile(text)) return [text];
        return [];
    }

    private static T? Safe<T>(Func<T?> read)
    {
        try { return read(); }
        catch (Exception) { return default; }
    }

    private static bool Carries(IDataTransfer? data) =>
        data is not null && (Safe(() => data.Contains(TrackFormat)) || Safe(() => data.Contains(DataFormat.File)) || Safe(() => data.Contains(DataFormat.Text)));

    private static string Describe(IDataTransfer? data) =>
        data is null ? "(nada)" : string.Join(", ", Safe(() => data.Formats)?.Select(f => f.ToString()) ?? []);

    private static void OnDragEnter(object? sender, DragEventArgs e)
    {
        Write($"entra en {Name(sender)}: formatos [{Describe(e.DataTransfer)}]");
        OnDragOver(sender, e);
    }

    private static void OnDragOver(object? sender, DragEventArgs e)
    {
        if (sender is not Control c) return;
        var deck = c.DataContext as DeckViewModel;
        var ok = deck is not null && Carries(e.DataTransfer);
        var accepts = ok && deck!.AcceptsDrop;
        e.DragEffects = accepts ? DragDropEffects.Copy : DragDropEffects.None;
        c.Classes.Set("dropping", accepts);
        c.Classes.Set("refusing", ok && !accepts);
        e.Handled = true;
    }

    private static void OnDragLeave(object? sender, DragEventArgs e)
    {
        if (sender is not Control c) return;
        c.Classes.Set("dropping", false);
        c.Classes.Set("refusing", false);
    }

    private static async void OnDrop(object? sender, DragEventArgs e)
    {
        if (sender is not Control c) return;
        c.Classes.Set("dropping", false);
        c.Classes.Set("refusing", false);
        if (c.DataContext is not DeckViewModel deck) return;
        var paths = PathsIn(e.DataTransfer);
        Write($"suelta en {Name(sender)}: formatos [{Describe(e.DataTransfer)}] → {(paths.Count == 0 ? "sin rutas" : string.Join(" | ", paths))}");
        e.Handled = true;
        if (paths.Count == 0)
        {
            deck.Report("No reconozco lo que has soltado: arrastra una pista de la biblioteca o un archivo de audio.");
            return;
        }
        e.DragEffects = DragDropEffects.Copy;
        try
        {
            var loaded = await deck.DropAsync(paths);
            Write($"deck {deck.Name}: {(loaded ? "cargada" : "no cargada")}");
        }
        catch (Exception ex)
        {
            Write($"deck {deck.Name}: error {ex.Message}");
        }
    }

    private static string Name(object? sender) => (sender as Control)?.DataContext is DeckViewModel d ? $"deck {d.Name}" : "?";

    private static void Write(string line)
    {
        if (Log is not { } path) return;
        try
        {
            Directory.CreateDirectory(System.IO.Path.GetDirectoryName(path)!);
            File.AppendAllText(path, $"{DateTime.Now:HH:mm:ss.fff} {line}{Environment.NewLine}");
        }
        catch (Exception)
        {
            // el diario es solo ayuda; si no se puede escribir, se sigue igual
        }
    }
}
