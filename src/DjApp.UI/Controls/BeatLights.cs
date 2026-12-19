using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.Immutable;

namespace DjApp.UI.Controls;

/// <summary>Cuatro luces con el beat del compás en que va la pista: sirven para ver si los decks cuadran.</summary>
public sealed class BeatLights : Control
{
    public static readonly StyledProperty<int> BeatProperty =
        AvaloniaProperty.Register<BeatLights, int>(nameof(Beat), -1);
    public static readonly StyledProperty<Color> AccentProperty =
        AvaloniaProperty.Register<BeatLights, Color>(nameof(Accent), Colors.DeepSkyBlue);
    public static readonly StyledProperty<double> GapProperty =
        AvaloniaProperty.Register<BeatLights, double>(nameof(Gap), 8);

    static BeatLights()
    {
        AffectsRender<BeatLights>(BeatProperty, AccentProperty, GapProperty);
    }

    /// <summary>0-3, o −1 si no hay rejilla.</summary>
    public int Beat { get => GetValue(BeatProperty); set => SetValue(BeatProperty, value); }
    public Color Accent { get => GetValue(AccentProperty); set => SetValue(AccentProperty, value); }
    public double Gap { get => GetValue(GapProperty); set => SetValue(GapProperty, value); }

    private static readonly IBrush Off = new ImmutableSolidColorBrush(Color.Parse("#262626"));

    public override void Render(DrawingContext context)
    {
        var w = (Bounds.Width - 3 * Gap) / 4;
        if (w <= 0) return;
        var on = new ImmutableSolidColorBrush(Accent);
        for (var i = 0; i < 4; i++)
        {
            context.DrawRectangle(i == Beat ? on : Off, null, new Rect(i * (w + Gap), 0, w, Bounds.Height), 4, 4);
        }
    }
}
