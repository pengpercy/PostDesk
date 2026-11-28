using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Threading;
using PostDesk.ViewModels;

namespace PostDesk.Views;

/// <summary>
/// 工作区管理弹窗，提供新建、重命名、切换与删除本地工作区的完整交互。
/// </summary>
public partial class WorkspaceManagerWindow : Window
{
    private readonly WorkspaceManagerViewModel? _model;

    public WorkspaceManagerWindow() => InitializeComponent();

    public WorkspaceManagerWindow(WorkspaceManagerViewModel model) : this()
    {
        _model = model;
        DataContext = model;
        model.CloseRequested += Close;
        Opened += (_, _) => Dispatcher.UIThread.Post(() => NewNameBox.Focus(), DispatcherPriority.Input);
    }

    private void OnNewNameKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter && _model is { CanCreate: true })
        {
            _model.CreateCommand.Execute(null);
            e.Handled = true;
        }
    }

    private void OnEditKeyDown(object? sender, KeyEventArgs e)
    {
        if (sender is not TextBox { DataContext: WorkspaceItem item }) return;
        if (e.Key == Key.Enter)
        {
            item.CommitEditCommand.Execute(null);
            e.Handled = true;
        }
        else if (e.Key == Key.Escape)
        {
            item.CancelEditCommand.Execute(null);
            e.Handled = true;
        }
    }

    private void OnEditBoxPropertyChanged(object? sender, AvaloniaPropertyChangedEventArgs e)
    {
        if (e.Property == IsVisibleProperty && sender is TextBox box && box.IsVisible)
            Dispatcher.UIThread.Post(() => { box.Focus(); box.SelectAll(); }, DispatcherPriority.Input);
    }
}
