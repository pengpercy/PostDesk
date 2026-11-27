using Avalonia;
using Avalonia.Controls;
using Avalonia.Data;
using Avalonia.Input;
using Avalonia.Interactivity;

namespace PostDesk.Controls;

public partial class RequestUrlEditor : UserControl
{
    public static readonly StyledProperty<string?> UrlProperty = AvaloniaProperty.Register<RequestUrlEditor, string?>(nameof(Url), defaultBindingMode: BindingMode.TwoWay);
    public string? Url { get => GetValue(UrlProperty); set => SetValue(UrlProperty, value); }

    public RequestUrlEditor() => InitializeComponent();

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == UrlProperty && Display is not null) UpdateDisplay();
    }

    private void UpdateDisplay() => Display.IsVisible = !Input.IsFocused && !string.IsNullOrEmpty(Url);
    private void InputGotFocus(object? sender, RoutedEventArgs e) => UpdateDisplay();
    private void InputLostFocus(object? sender, RoutedEventArgs e) => UpdateDisplay();
    private void DisplayPressed(object? sender, PointerPressedEventArgs e)
    {
        if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) return;
        Input.Focus();
        Input.CaretIndex = Url?.Length ?? 0;
        e.Handled = true;
    }
}
