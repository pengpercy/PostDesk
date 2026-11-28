using Avalonia;
using Avalonia.Controls;
using PostDesk.ViewModels;

namespace PostDesk.Controls;

public partial class RequestSplit : UserControl
{
    public static readonly StyledProperty<bool> AlongsideProperty = AvaloniaProperty.Register<RequestSplit, bool>(nameof(Alongside));
    public static readonly StyledProperty<RequestTabViewModel?> RequestProperty = AvaloniaProperty.Register<RequestSplit, RequestTabViewModel?>(nameof(Request));

    // 只保存比例数值而非 RowDefinitions/ColumnDefinitions 实例：
    // Avalonia 12 中替换 Grid.RowDefinitions 后再把旧集合赋回去会导致行定义失效、所有子项叠在 (0,0) 处（ResponsePane 盖住 RequestPane）。
    private double _stackedTopRatio = 0.42;
    private double _sideLeftRatio = 0.51;

    public RequestSplit() => InitializeComponent();
    public bool Alongside { get => GetValue(AlongsideProperty); set => SetValue(AlongsideProperty, value); }
    public RequestTabViewModel? Request { get => GetValue(RequestProperty); set => SetValue(RequestProperty, value); }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (Layout is null || change.Property != AlongsideProperty) return;

        if (Alongside)
        {
            _stackedTopRatio = CaptureRatio(Layout.RowDefinitions, _stackedTopRatio);
            Layout.RowDefinitions.Clear();
            Layout.RowDefinitions.Add(new RowDefinition(GridLength.Star));

            Layout.ColumnDefinitions.Clear();
            Layout.ColumnDefinitions.Add(new ColumnDefinition(_sideLeftRatio, GridUnitType.Star));
            Layout.ColumnDefinitions.Add(new ColumnDefinition(5, GridUnitType.Pixel));
            Layout.ColumnDefinitions.Add(new ColumnDefinition(1.0 - _sideLeftRatio, GridUnitType.Star));
        }
        else
        {
            _sideLeftRatio = CaptureRatio(Layout.ColumnDefinitions, _sideLeftRatio);
            Layout.ColumnDefinitions.Clear();
            Layout.ColumnDefinitions.Add(new ColumnDefinition(GridLength.Star));

            Layout.RowDefinitions.Clear();
            Layout.RowDefinitions.Add(new RowDefinition(_stackedTopRatio, GridUnitType.Star));
            Layout.RowDefinitions.Add(new RowDefinition(5, GridUnitType.Pixel));
            Layout.RowDefinitions.Add(new RowDefinition(1.0 - _stackedTopRatio, GridUnitType.Star));
        }

        Grid.SetRow(RequestPane, 0);
        Grid.SetColumn(RequestPane, 0);
        SetPosition(Divider, 1);
        SetPosition(ResponsePane, 2);
        Divider.ResizeDirection = Alongside ? GridResizeDirection.Columns : GridResizeDirection.Rows;
        Divider.Classes.Set("vertical", Alongside);
        Layout.InvalidateMeasure();
    }

    private static double CaptureRatio(RowDefinitions rows, double fallback)
    {
        if (rows.Count != 3) return fallback;
        var a = rows[0].ActualHeight;
        var b = rows[2].ActualHeight;
        if (a + b <= 1) return fallback;
        return Math.Clamp(a / (a + b), 0.15, 0.85);
    }

    private static double CaptureRatio(ColumnDefinitions cols, double fallback)
    {
        if (cols.Count != 3) return fallback;
        var a = cols[0].ActualWidth;
        var b = cols[2].ActualWidth;
        if (a + b <= 1) return fallback;
        return Math.Clamp(a / (a + b), 0.15, 0.85);
    }

    private void SetPosition(Control pane, int index)
    {
        Grid.SetRow(pane, Alongside ? 0 : index);
        Grid.SetColumn(pane, Alongside ? index : 0);
    }
}
