using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using DjApp.UI.ViewModels;

namespace DjApp.UI.Controls;

/// <summary>
/// Arrastrar y soltar pistas sobre los decks, en las tres vistas.
/// <list type="bullet">
/// <item><c>TrackDragDrop.Path="{Binding Path}"</c> en una fila o tarjeta: se puede arrastrar esa pista.</item>
/// <item><c>TrackDragDrop.IsDeckTarget="True"</c> en un deck (con un <see cref="DeckViewModel"/> de contexto):
/// acepta pistas de la biblioteca y archivos del Explorador. Mientras pasa algo por encima lleva la clase
/// <c>dropping</c> (o <c>refusing</c> si el deck está sonando).</item>
/// </list>
/// </summary>
public static class TrackDragDrop
{
    /// <summary>Formato interno: la ruta de una pista de la biblioteca.</summary>
    public static readonly DataFormat<string> TrackFormat = DataFormat.CreateInProcessFormat<string>("nahastu-track");

    /// <summary>Píxeles que hay que mover el ratón con el botón pulsado para empezar a arrastrar.</summary>
    public const double Threshold = 6;

    public static readonly AttachedProperty<string?> PathProperty =
        AvaloniaProperty.RegisterAttached<Control, string?>("Path", typeof(TrackDragDrop));

    public static readonly AttachedProperty<bool> IsDeckTargetProperty =
        AvaloniaProperty.RegisterAttached<Control, bool>("IsDeckTarget", typeof(TrackDragDrop));

    private static readonly AttachedProperty<PointerPressedEventArgs?> PressProperty =
        AvaloniaProperty.RegisterAttached<Control, PointerPressedEventArgs?>("Press", typeof(TrackDragDrop));

    static TrackDragDrop()
    {
        PathProperty.Changed.AddClassHandler<Control>((c, e) =>
        {
            var had = e.OldValue is not null;
            var has = e.NewValue is not null;
            if (had == has) return;
            if (has)
            {
                // Los botones y la lista ya atienden el clic: escuchamos también los eventos que marcaron.
                c.AddHandler(InputElement.PointerPressedEvent, OnPressed, RoutingStrategies.Tunnel | RoutingStrategies.Bubble, true);
                c.AddHandler(InputElement.PointerMovedEvent, OnMoved, RoutingStrategies.Tunnel | RoutingStrategies.Bubble, true);
                c.AddHandler(InputElement.PointerReleasedEvent, OnReleased, RoutingStrategies.Tunnel | RoutingStrategies.Bubble, true);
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
                c.AddHandler(DragDrop.DragEnterEvent, OnDragOver);
                c.AddHandler(DragDrop.DragOverEvent, OnDragOver);
                c.AddHandler(DragDrop.DragLeaveEvent, OnDragLeave);
                c.AddHandler(DragDrop.DropEvent, OnDrop);
            }
            else
            {
                c.RemoveHandler(DragDrop.DragEnterEvent, OnDragOver);
                c.RemoveHandler(DragDrop.DragOverEvent, OnDragOver);
                c.RemoveHandler(DragDrop.DragLeaveEvent, OnDragLeave);
                c.RemoveHandler(DragDrop.DropEvent, OnDrop);
            }
        });
    }

    public static string? GetPath(Control c) => c.GetValue(PathProperty);
    public static void SetPath(Control c, string? value) => c.SetValue(PathProperty, value);
    public static bool GetIsDeckTarget(Control c) => c.GetValue(IsDeckTargetProperty);
    public static void SetIsDeckTarget(Control c, bool value) => c.SetValue(IsDeckTargetProperty, value);

    // ---------- Origen: filas y tarjetas ----------

    private static void OnPressed(object? sender, PointerPressedEventArgs e)
    {
        if (sender is Control c && e.GetCurrentPoint(c).Properties.IsLeftButtonPressed) c.SetValue(PressProperty, e);
    }

    private static void OnReleased(object? sender, PointerReleasedEventArgs e)
    {
        if (sender is Control c) c.ClearValue(PressProperty);
    }

    private static async void OnMoved(object? sender, PointerEventArgs e)
    {
        if (sender is not Control c || c.GetValue(PressProperty) is not { } press || GetPath(c) is not { } path) return;
        var start = press.GetPosition(c);
        var now = e.GetPosition(c);
        if (Math.Abs(now.X - start.X) < Threshold && Math.Abs(now.Y - start.Y) < Threshold) return;
        c.ClearValue(PressProperty);

        var data = new DataTransfer();
        var item = new DataTransferItem();
        item.Set(TrackFormat, path);
        item.SetText(path);
        data.Add(item);
        try
        {
            await DragDrop.DoDragDropAsync(press, data, DragDropEffects.Copy);
        }
        catch (Exception)
        {
            // Si el sistema no deja arrastrar, no pasa nada: queda LOAD.
        }
    }

    // ---------- Destino: los decks ----------

    /// <summary>Rutas que trae lo que se arrastra: una pista de la biblioteca o archivos del Explorador.</summary>
    public static IReadOnlyList<string> PathsIn(IDataTransfer? data)
    {
        if (data is null) return [];
        if (data.TryGetValue(TrackFormat) is { Length: > 0 } track) return [track];
        if (data.TryGetFiles() is { } files)
        {
            return files.Select(f => f.TryGetLocalPath()).OfType<string>().ToList();
        }
        return [];
    }

    private static bool Carries(IDataTransfer? data) =>
        data is not null && (data.Contains(TrackFormat) || data.Contains(DataFormat.File));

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

    private static void OnDrop(object? sender, DragEventArgs e)
    {
        if (sender is not Control c) return;
        c.Classes.Set("dropping", false);
        c.Classes.Set("refusing", false);
        if (c.DataContext is not DeckViewModel deck) return;
        var paths = PathsIn(e.DataTransfer);
        if (paths.Count == 0) return;
        e.DragEffects = DragDropEffects.Copy;
        e.Handled = true;
        _ = deck.DropAsync(paths);
    }
}
