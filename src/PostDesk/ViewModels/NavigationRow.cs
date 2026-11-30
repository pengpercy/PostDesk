using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using PostDesk.Core.Models;

namespace PostDesk.ViewModels;

/// <summary>
/// 侧边栏集合树节点（集合根节点、文件夹或请求项），支持折叠动画、行内重命名及右键菜单操作。
/// </summary>
public sealed partial class NavigationRow : ObservableObject
{
    private readonly MainWindowViewModel _workspace;
    private string _title;

    [ObservableProperty] private bool _isExpanded;
    [ObservableProperty] private bool _isActive;
    [ObservableProperty] private bool _isRowVisible = true;
    [ObservableProperty] private bool _forceExpanded;
    [ObservableProperty] private bool _isRenaming;
    [ObservableProperty] private string _editTitle = string.Empty;

    public NavigationRow(MainWindowViewModel workspace, string title, int depth,
        RequestTabViewModel? request = null, bool isExpanded = false, params NavigationRow[] children)
    {
        _workspace = workspace;
        _title = title;
        Depth = depth;
        Request = request;
        _isExpanded = isExpanded;
        Children = new ObservableCollection<NavigationRow>();
        foreach (var child in children)
        {
            child.Parent = this;
            Children.Add(child);
        }
        if (request is not null)
        {
            request.PropertyChanged += (_, e) =>
            {
                if (e.PropertyName == nameof(RequestTabViewModel.Name))
                    OnPropertyChanged(nameof(Title));
            };
        }
    }

    public NavigationRow? Parent { get; internal set; }
    public ApiCollection? OwnerCollection { get; internal set; }
    public string Title
    {
        get => Request?.Name ?? _title;
        internal set
        {
            if (Request is not null)
            {
                Request.Name = value;
            }
            else
            {
                _title = value;
                if (OwnerCollection is not null)
                    OwnerCollection.Name = value;
            }
            OnPropertyChanged();
        }
    }

    public int Depth { get; private set; }
    public double Indent => Depth * 13;
    public RequestTabViewModel? Request { get; internal set; }
    public ObservableCollection<NavigationRow> Children { get; }
    public bool IsFolder => Request is null;
    public bool IsRoot => Depth == 0 && IsFolder;
    public bool EffectiveExpanded => IsExpanded || ForceExpanded;

    internal void UpdateDepth(int depth)
    {
        Depth = depth;
        OnPropertyChanged(nameof(Depth));
        OnPropertyChanged(nameof(Indent));
        OnPropertyChanged(nameof(IsRoot));
        foreach (var child in Children)
            child.UpdateDepth(depth + 1);
    }

    partial void OnIsExpandedChanged(bool value) => OnPropertyChanged(nameof(EffectiveExpanded));
    partial void OnForceExpandedChanged(bool value) => OnPropertyChanged(nameof(EffectiveExpanded));

    [RelayCommand]
    private void Open()
    {
        if (IsRenaming) return;
        if (Request is { } tab) _workspace.OpenCollectionRequest(tab);
        else IsExpanded = !IsExpanded;
    }

    [RelayCommand]
    private void AddRequest() => _workspace.AddRequestToRow(this);

    [RelayCommand]
    private void AddFolder() => _workspace.AddFolderToRow(this);

    [RelayCommand]
    private Task RunCollectionAsync() => _workspace.RunCollectionRowAsync(this);

    [RelayCommand]
    private void BeginRename()
    {
        EditTitle = Title;
        IsRenaming = true;
    }

    [RelayCommand]
    private void CommitRename()
    {
        if (!IsRenaming) return;
        IsRenaming = false;
        var next = EditTitle.Trim();
        if (!string.IsNullOrEmpty(next) && !string.Equals(next, Title, StringComparison.Ordinal))
            _workspace.RenameRow(this, next);
    }

    [RelayCommand]
    private void CancelRename()
    {
        IsRenaming = false;
        EditTitle = Title;
    }

    [RelayCommand]
    private void Duplicate() => _workspace.DuplicateRow(this);

    [RelayCommand]
    private Task CopyAsCurlAsync() => _workspace.CopyRowAsCurlAsync(this);

    [RelayCommand]
    private Task ExportCollectionAsync() => _workspace.ExportCollectionRowAsync(this);

    [RelayCommand]
    private void Delete() => _workspace.DeleteRow(this);

    [RelayCommand]
    private void SortAscending() => SortChildren(descending: false);

    [RelayCommand]
    private void SortDescending() => SortChildren(descending: true);

    private void SortChildren(bool descending)
    {
        if (Children.Count < 2) return;
        var ordered = (descending
            ? Children.OrderByDescending(c => c.IsFolder).ThenByDescending(c => c.Title, StringComparer.OrdinalIgnoreCase)
            : Children.OrderByDescending(c => c.IsFolder).ThenBy(c => c.Title, StringComparer.OrdinalIgnoreCase)).ToList();
        Children.Clear();
        foreach (var item in ordered)
            Children.Add(item);
    }
}
