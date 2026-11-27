using Avalonia;
using Avalonia.Controls;
using PostDesk.ViewModels;

namespace PostDesk.Controls;

public partial class RequestSplit : UserControl
{
    public static readonly StyledProperty<bool> AlongsideProperty = AvaloniaProperty.Register<RequestSplit, bool>(nameof(Alongside));
    public static readonly StyledProperty<RequestTabViewModel?> RequestProperty = AvaloniaProperty.Register<RequestSplit, RequestTabViewModel?>(nameof(Request));
    private RowDefinitions? _stackedRows;
    private ColumnDefinitions? _sideColumns;

    public RequestSplit() => InitializeComponent();
    public bool Alongside { get => GetValue(AlongsideProperty); set => SetValue(AlongsideProperty, value); }
    public RequestTabViewModel? Request { get => GetValue(RequestProperty); set => SetValue(RequestProperty, value); }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (Layout is null || change.Property != AlongsideProperty) return;
        if (Alongside)
        {
            _stackedRows = Layout.RowDefinitions;
            Layout.RowDefinitions = new RowDefinitions("*");
            Layout.ColumnDefinitions = _sideColumns ?? new ColumnDefinitions("0.51*,5,0.49*");
        }
        else
        {
            _sideColumns = Layout.ColumnDefinitions;
            Layout.ColumnDefinitions = new ColumnDefinitions("*");
            Layout.RowDefinitions = _stackedRows ?? new RowDefinitions("0.42*,5,0.58*");
        }
        SetPosition(Divider, 1);
        SetPosition(ResponsePane, 2);
        Divider.ResizeDirection = Alongside ? GridResizeDirection.Columns : GridResizeDirection.Rows;
        Divider.Classes.Set("vertical", Alongside);
    }

    private void SetPosition(Control pane, int index)
    {
        Grid.SetRow(pane, Alongside ? 0 : index);
        Grid.SetColumn(pane, Alongside ? index : 0);
    }
}
