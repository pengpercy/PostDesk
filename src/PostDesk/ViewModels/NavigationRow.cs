using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace PostDesk.ViewModels;

public sealed partial class NavigationRow(MainWindowViewModel workspace, string title, int depth,
    RequestTabViewModel? request = null, bool isExpanded = false, params NavigationRow[] children) : ObservableObject
{
    [ObservableProperty] private bool _isExpanded = isExpanded;
    [ObservableProperty] private bool _isActive;

    public string Title => Request?.Name ?? title;
    public int Depth { get; } = depth;
    public double Indent => 7 + Depth * 13;
    public RequestTabViewModel? Request { get; } = request;
    public IReadOnlyList<NavigationRow> Children { get; } = children;
    public bool IsFolder => Request is null;
    public bool IsRoot => Depth == 0;

    [RelayCommand]
    private void Open()
    {
        if (Request is { } tab) workspace.Activate(tab);
        else
        {
            IsExpanded = !IsExpanded;
            workspace.RefreshCollection();
        }
    }
}
