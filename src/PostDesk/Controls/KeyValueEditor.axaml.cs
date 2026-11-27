using Avalonia;
using Avalonia.Controls;

namespace PostDesk.Controls;

public partial class KeyValueEditor : UserControl
{
    public static readonly StyledProperty<double> RowHeightProperty = AvaloniaProperty.Register<KeyValueEditor, double>(nameof(RowHeight), 27);
    public double RowHeight { get => GetValue(RowHeightProperty); set => SetValue(RowHeightProperty, value); }

    public KeyValueEditor() => InitializeComponent();
}
