using Avalonia;
using Avalonia.Controls;

namespace DjApp.UI.Views;

public partial class OndasView : UserControl
{
    /// <summary>Altura de la línea de reproducción, igual que en las ondas.</summary>
    private const double PlayheadRatio = 0.36;

    public OndasView()
    {
        InitializeComponent();
        PlayheadLayer.SizeChanged += (_, e) => PlaceOverlay(e.NewSize);
    }

    private void PlaceOverlay(Size size)
    {
        var y = size.Height * PlayheadRatio;
        Playhead.Width = size.Width;
        Canvas.SetTop(Playhead, y - 1);
        PhaseChip.Margin = new Thickness(0, Math.Max(0, y - 30), 0, 0);
    }
}
