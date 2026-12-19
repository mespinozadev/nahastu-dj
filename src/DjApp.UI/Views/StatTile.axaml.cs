using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;

namespace DjApp.UI.Views;

public partial class StatTile : UserControl
{
    public static readonly StyledProperty<string> LabelProperty = AvaloniaProperty.Register<StatTile, string>(nameof(Label), "");
    public static readonly StyledProperty<string> ValueProperty = AvaloniaProperty.Register<StatTile, string>(nameof(Value), "");
    public static readonly StyledProperty<double> ValueSizeProperty = AvaloniaProperty.Register<StatTile, double>(nameof(ValueSize), 28);
    public static readonly StyledProperty<IBrush?> ValueBrushProperty = AvaloniaProperty.Register<StatTile, IBrush?>(nameof(ValueBrush), Brushes.White);

    public StatTile() => InitializeComponent();

    public string Label { get => GetValue(LabelProperty); set => SetValue(LabelProperty, value); }
    public string Value { get => GetValue(ValueProperty); set => SetValue(ValueProperty, value); }
    public double ValueSize { get => GetValue(ValueSizeProperty); set => SetValue(ValueSizeProperty, value); }
    public IBrush? ValueBrush { get => GetValue(ValueBrushProperty); set => SetValue(ValueBrushProperty, value); }
}
