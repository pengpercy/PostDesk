using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace PostDesk.ViewModels;

/// <summary>
/// 本地工作区实体，每个工作区独立维护自己的集合树，支持切换、重命名与删除。
/// </summary>
public sealed partial class WorkspaceItem : ObservableObject
{
    private readonly MainWindowViewModel _owner;

    [ObservableProperty] private string _name;
    [ObservableProperty] private string _description;
    [ObservableProperty] private bool _isActive;
    [ObservableProperty] private bool _isEditing;
    [ObservableProperty] private string _editName = string.Empty;
    [ObservableProperty] private string _editDescription = string.Empty;

    internal WorkspaceItem(MainWindowViewModel owner, string id, string name, string description = "")
    {
        _owner = owner;
        Id = id;
        _name = name;
        _description = description;
    }

    public string Id { get; }
    public List<NavigationRow> Collections { get; } = [];
    public string SummaryText => _owner.Language.IsChinese
        ? $"{Collections.Count} 个集合"
        : $"{Collections.Count} {(Collections.Count == 1 ? "collection" : "collections")}";
    public bool CanDelete => _owner.Workspaces.Count > 1;

    internal void NotifyMetadata()
    {
        OnPropertyChanged(nameof(SummaryText));
        OnPropertyChanged(nameof(CanDelete));
    }

    [RelayCommand]
    private void Switch() => _owner.SwitchWorkspace(this);

    [RelayCommand]
    private void BeginEdit()
    {
        EditName = Name;
        EditDescription = Description;
        IsEditing = true;
    }

    [RelayCommand]
    private void CommitEdit()
    {
        if (!IsEditing) return;
        IsEditing = false;
        var nextName = EditName.Trim();
        if (!string.IsNullOrEmpty(nextName))
            _owner.RenameWorkspace(this, nextName, EditDescription.Trim());
    }

    [RelayCommand]
    private void CancelEdit() => IsEditing = false;

    [RelayCommand]
    private void Delete() => _owner.DeleteWorkspace(this);
}

/// <summary>
/// 「管理工作区」弹窗视图模型：支持新建、重命名、编辑描述、切换及删除工作区。
/// </summary>
public sealed partial class WorkspaceManagerViewModel : ObservableObject
{
    private readonly MainWindowViewModel _workspace;

    [ObservableProperty] private string _newName = string.Empty;
    [ObservableProperty] private string _newDescription = string.Empty;

    internal WorkspaceManagerViewModel(MainWindowViewModel workspace)
    {
        _workspace = workspace;
        RefreshWorkspaceMetadata();
    }

    public ObservableCollection<WorkspaceItem> Workspaces => _workspace.Workspaces;
    public bool CanCreate => !string.IsNullOrWhiteSpace(NewName);
    public event Action? CloseRequested;

    partial void OnNewNameChanged(string value) => OnPropertyChanged(nameof(CanCreate));

    private void RefreshWorkspaceMetadata()
    {
        foreach (var item in Workspaces)
            item.NotifyMetadata();
    }

    [RelayCommand]
    private void Create()
    {
        var name = NewName.Trim();
        if (string.IsNullOrEmpty(name)) return;
        _workspace.CreateWorkspace(name, NewDescription.Trim(), switchToNew: true);
        NewName = string.Empty;
        NewDescription = string.Empty;
        RefreshWorkspaceMetadata();
    }

    [RelayCommand]
    private void Close() => CloseRequested?.Invoke();
}
