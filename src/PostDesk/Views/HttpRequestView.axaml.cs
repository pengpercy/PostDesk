using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using PostDesk.ViewModels;

namespace PostDesk.Views;

public partial class HttpRequestView : UserControl
{
    private bool _editingName;

    public HttpRequestView()
    {
        InitializeComponent();
        DataContextChanged += (_, _) => CancelNameEdit();
    }

    private void LayoutTabUnderline(object? sender, EventArgs e) => SelectedTabUnderline.MoveUnder(RequestTabButtons);

    private void OnNameDisplayPressed(object? sender, PointerPressedEventArgs e)
    {
        if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) return;
        if (DataContext is not RequestTabViewModel vm) return;

        _editingName = true;
        NameEditor.Text = vm.Name;
        NameDisplay.IsVisible = false;
        NameEditor.IsVisible = true;
        NameEditor.Focus();
        NameEditor.SelectAll();
        e.Handled = true;
    }

    private void OnNameEditorKeyDown(object? sender, KeyEventArgs e)
    {
        if (!_editingName) return;
        if (e.Key == Key.Enter)
        {
            CommitNameEdit();
            e.Handled = true;
        }
        else if (e.Key == Key.Escape)
        {
            CancelNameEdit();
            e.Handled = true;
        }
    }

    private void OnNameEditorLostFocus(object? sender, RoutedEventArgs e)
    {
        if (_editingName)
            CommitNameEdit();
    }

    private void CommitNameEdit()
    {
        if (!_editingName) return;
        _editingName = false;
        NameEditor.IsVisible = false;
        NameDisplay.IsVisible = true;

        if (DataContext is RequestTabViewModel vm)
        {
            var next = (NameEditor.Text ?? string.Empty).Trim();
            if (!string.IsNullOrEmpty(next) && !string.Equals(next, vm.Name, StringComparison.Ordinal))
                vm.Rename(next);
        }
    }

    private void CancelNameEdit()
    {
        _editingName = false;
        if (NameEditor is not null) NameEditor.IsVisible = false;
        if (NameDisplay is not null) NameDisplay.IsVisible = true;
    }
}
