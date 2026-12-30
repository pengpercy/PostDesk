using System.ComponentModel;
using Avalonia;
using Avalonia.Controls;
using PostDesk.ViewModels;

namespace PostDesk.Views;

public partial class UpdateWindow : Window
{
    private const double ProgressWidth = 448;
    private const double ProgressHeight = 176;
    private const double ProgressEditorHeight = 300;
    private const double PromptWidth = 624;
    private const double PromptHeight = 456;
    private const double PromptEditorHeight = 576;

    private SettingsWindowViewModel? _viewModel;
    private bool _lastRounded;

    public UpdateWindow()
    {
        InitializeComponent();
        PromptDownloadSource.EditingChanged += OnMirrorEditingChanged;
        ProgressDownloadSource.EditingChanged += OnMirrorEditingChanged;
        DataContextChanged += OnDataContextChanged;
        PropertyChanged += OnWindowPropertyChanged;
        Closed += (_, _) =>
        {
            if (_viewModel is not null)
                _viewModel.PropertyChanged -= OnViewModelPropertyChanged;
            DataContextChanged -= OnDataContextChanged;
            PropertyChanged -= OnWindowPropertyChanged;
            PromptDownloadSource.EditingChanged -= OnMirrorEditingChanged;
            ProgressDownloadSource.EditingChanged -= OnMirrorEditingChanged;
        };
    }

    private void OnDataContextChanged(object? sender, EventArgs e)
    {
        if (_viewModel is not null)
            _viewModel.PropertyChanged -= OnViewModelPropertyChanged;
        _viewModel = DataContext as SettingsWindowViewModel;
        if (_viewModel is not null)
            _viewModel.PropertyChanged += OnViewModelPropertyChanged;
        ApplyWindowSize(recenter: false);
    }

    private void OnViewModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(SettingsWindowViewModel.IsUpdatePrompt))
            ApplyWindowSize(recenter: true);
    }

    private void OnMirrorEditingChanged(object? sender, bool isEditing)
    {
        ApplyWindowSize(recenter: false);
    }

    private void OnWindowPropertyChanged(object? sender, AvaloniaPropertyChangedEventArgs e)
    {
        if (e.Property != ActualTransparencyLevelProperty && e.Property != WindowStateProperty)
            return;

        bool rounded = Classes.Contains("linuxRounded");
        if (rounded != _lastRounded)
            ApplyWindowSize(recenter: true);
    }

    private void ApplyWindowSize(bool recenter)
    {
        bool isPrompt = _viewModel?.IsUpdatePrompt == true;
        bool isEditing = isPrompt ? PromptDownloadSource.IsEditing : ProgressDownloadSource.IsEditing;
        bool rounded = Classes.Contains("linuxRounded");
        _lastRounded = rounded;

        double inset = rounded ? 24 : 0;
        double targetWidth = (isPrompt ? PromptWidth : ProgressWidth) + inset;
        double targetHeight = (isPrompt
            ? (isEditing ? PromptEditorHeight : PromptHeight)
            : (isEditing ? ProgressEditorHeight : ProgressHeight)) + inset;

        if (recenter && IsVisible && Width > 0 && Height > 0)
        {
            var scale = RenderScaling > 0 ? RenderScaling : 1.0;
            var dx = (int)Math.Round((targetWidth - Width) * scale / 2.0);
            var dy = (int)Math.Round((targetHeight - Height) * scale / 2.0);
            Position = new PixelPoint(Position.X - dx, Position.Y - dy);
        }

        if (Math.Abs(Width - targetWidth) > 0.5) Width = targetWidth;
        if (Math.Abs(Height - targetHeight) > 0.5) Height = targetHeight;
    }
}
