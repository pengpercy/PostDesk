using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Threading;
using PostDesk.ViewModels;

namespace PostDesk.Views;

public partial class SaveRequestWindow : Window
{
    private readonly SaveRequestViewModel? _model;

    public SaveRequestWindow() => InitializeComponent();

    public SaveRequestWindow(SaveRequestViewModel model) : this()
    {
        _model = model;
        DataContext = model;
        model.CloseRequested += Close;
        Opened += (_, _) => Dispatcher.UIThread.Post(() =>
        {
            RequestNameBox.Focus();
            RequestNameBox.SelectAll();
        }, DispatcherPriority.Input);
    }

    private void OnRequestNameKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter && _model is { CanSave: true })
        {
            _model.SaveCommand.Execute(null);
            e.Handled = true;
        }
    }

    private void OnNewContainerKeyDown(object? sender, KeyEventArgs e)
    {
        if (_model is null) return;
        if (e.Key == Key.Enter)
        {
            _model.ConfirmNewContainerCommand.Execute(null);
            e.Handled = true;
        }
        else if (e.Key == Key.Escape)
        {
            _model.CancelNewContainerCommand.Execute(null);
            e.Handled = true;
        }
    }

    private void OnNewContainerPropertyChanged(object? sender, AvaloniaPropertyChangedEventArgs e)
    {
        if (e.Property == IsVisibleProperty && sender is TextBox box && box.IsVisible)
            Dispatcher.UIThread.Post(() => box.Focus(), DispatcherPriority.Input);
    }
}
